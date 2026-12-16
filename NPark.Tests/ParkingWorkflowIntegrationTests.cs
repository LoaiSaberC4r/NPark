using System.Buffers.Binary;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Threading.Channels;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;
using NPark.Api.Contracts;
using NPark.Api.Controllers;
using NPark.Application.Abstraction;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.MqttNetworkManagement;
using NPark.Application.Feature.MqttNetworkManagement.ProcessMqttExitPacket;
using NPark.Application.Feature.Reports.Query.GetSupervisorCollectionReport;
using NPark.Application.Feature.Reports.Query.GetSupervisorCollectionsReport;
using NPark.Application.Feature.TicketExceedTransactionsManagement.Command.CollectTicketExceedTransaction;
using NPark.Application.Feature.TicketExceedTransactionsManagement.Command.Create;
using NPark.Application.Feature.TicketsManagement.Command.CollectEnterTickets;
using NPark.Application.Feature.TicketsManagement.Command.CollectDailyTicket;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.CalculateSalary;
using NPark.Application.Feature.TicketsManagement.Command.ColletByCachier;
using NPark.Application.Feature.GateManagement.Command.OpenGate;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Feature.TicketsManagement.Command.ValidateExitByText;
using NPark.Application.Feature.TicketsManagement.Query.ValidateExitByVehicleNumber;
using NPark.Application.Services;
using NPark.Application.Options;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using NPark.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace NPark.Tests;

public sealed class SqlBrokerFactAttribute : FactAttribute
{
    public SqlBrokerFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("NPARK_TEST_SQL") is null ||
            Environment.GetEnvironmentVariable("NPARK_TEST_MQTT_PORT") is null)
            Skip = "Requires an isolated SQL Server test instance and loopback MQTT test listener.";
    }
}

public sealed partial class ParkingWorkflowIntegrationTests(ITestOutputHelper output)
{
    [SqlBrokerFact]
    public async Task OvernightFinancialStateSurvivesTimeoutAndCompletionRecoveryWhileOtherTicketsUseTheController()
    {
        var time = new ManualParkingTime(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        await using var fixture = await Fixture.StartAsync(time);
        using var simulator = new MqttFactory().CreateMqttClient();
        var frames = Channel.CreateUnbounded<byte[]>();
        var publishCount = 0;
        simulator.ApplicationMessageReceivedAsync += message =>
        {
            Interlocked.Increment(ref publishCount);
            frames.Writer.TryWrite(message.ApplicationMessage.PayloadSegment.ToArray());
            return Task.CompletedTask;
        };
        await simulator.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", fixture.Port)
            .WithClientId("test-device-" + Guid.NewGuid().ToString("N")).Build());
        await simulator.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter("sub/network/54321",
            MqttQualityOfServiceLevel.AtLeastOnce).Build());

        var data = await fixture.SeedAsync();
        var originalDate = new DateOnly(2026, 11, 23);
        var firstDay = new DateOnly(2026, 11, 24);
        var secondDay = new DateOnly(2026, 11, 25);
        Assert.Equal(originalDate, DateOnly.FromDateTime(data.StartDate));

        var qrText = await fixture.GetTicketQrAsync(data.TicketId);
        var scan = new ValidateExitByTextCommand { Text = qrText };
        var exitRequest = new ExitTicketCommand { TicketId = data.TicketId };
        var qrRequest = new ProcessMqttExitPacketCommand
        {
            DeviceId = "54321",
            PayloadBytes = System.Text.Encoding.ASCII.GetBytes(qrText)
        };
        var initial = await fixture.SendAsync(scan, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Equal("OvernightPenaltyRequired", initial.Value.ReasonCode);
        Assert.False(initial.Value.RequiresBasePayment);
        Assert.True(initial.Value.RequiresOvernightPenalty);
        Assert.Equal(0, initial.Value.Eligibility!.RequiredOvernightAmount);
        var blockedHttp = await fixture.ExecuteProblemAsync(
            await fixture.ExitHttpAsync(exitRequest, data.ExitGate, data.ExitCashier));
        Assert.Equal(409, blockedHttp.Status);
        Assert.Contains("OvernightPenaltyRequired", blockedHttp.Body);
        var blockedMqtt = await fixture.SendAsync(qrRequest, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Equal("OvernightPenaltyRequired", blockedMqtt.Value.ErrorCode);
        Assert.Null(blockedMqtt.Value.OperationId);

        var payment = new CreateTicketExceedTransactionCommand
        {
            TicketId = data.TicketId,
            SanctionIds = [data.CatalogSanctionId],
            IdempotencyKey = "november-24-payment",
            ExpectedAmount = 50,
            ExpectedValidExitDate = originalDate
        };
        var first = await fixture.PayAsync(payment, data);
        first.ThrowIfFailed();
        Assert.Equal(50, first.Value.ExceedAmount);
        Assert.Equal(50, first.Value.ExceedPrice);
        Assert.Equal(20, first.Value.TicketPrice);
        Assert.Equal(70, first.Value.TotalPriceAfterExceed);
        Assert.Equal(70, first.Value.PaidAmount);
        Assert.Equal(0, first.Value.OutstandingAmount);
        Assert.Equal("Confirmed", first.Value.PaymentStatus);
        Assert.Equal(firstDay, first.Value.ValidExitDate);
        Assert.Equal(data.TicketId, first.Value.TicketId);
        Assert.Equal(qrText, first.Value.TicketInfo);

        var midnight = fixture.Clock.ToUtc(secondDay.ToDateTime(TimeOnly.MinValue));
        time.SetUtc(new DateTimeOffset(midnight.AddSeconds(-1)));
        var beforeMidnight = await fixture.SendAsync(scan, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Equal("Eligible", beforeMidnight.Value.ReasonCode);
        Assert.False(beforeMidnight.Value.RequiresOvernightPenalty);
        Assert.Equal(firstDay, beforeMidnight.Value.ValidExitDate);
        Assert.Equal(data.StartDate, beforeMidnight.Value.StartDate);

        time.SetUtc(new DateTimeOffset(midnight));
        var afterMidnight = await fixture.SendAsync(scan, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Equal("OvernightPenaltyRequired", afterMidnight.Value.ReasonCode);
        var replay = await fixture.PayAsync(payment, data);
        replay.ThrowIfFailed();
        Assert.Equal(first.Value.TicketExceedTransactionId, replay.Value.TicketExceedTransactionId);
        Assert.Equal(50, replay.Value.ExceedPrice);
        Assert.Equal(firstDay, replay.Value.ValidExitDate);
        var stillOverdue = await fixture.SendAsync(scan, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Equal("OvernightPenaltyRequired", stillOverdue.Value.ReasonCode);

        var second = await fixture.PayAsync(payment with
        {
            IdempotencyKey = "november-25-payment",
            ExpectedValidExitDate = firstDay
        }, data);
        second.ThrowIfFailed();
        Assert.NotEqual(first.Value.TicketExceedTransactionId, second.Value.TicketExceedTransactionId);
        Assert.Equal(100, second.Value.ExceedPrice);
        Assert.Equal(120, second.Value.TotalPriceAfterExceed);
        Assert.Equal(secondDay, second.Value.ValidExitDate);
        Assert.Equal(qrText, second.Value.TicketInfo);

        var eligible = await fixture.SendAsync(scan, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Equal("Eligible", eligible.Value.ReasonCode);
        await using (var beforeExit = fixture.OpenDb())
        {
            Assert.False(await beforeExit.Set<GateOperation>().AnyAsync());
            Assert.False(await beforeExit.Set<TicketCollectionTransaction>().AnyAsync());
            var coverage = await beforeExit.Set<OvernightPenaltyCoverage>().OrderBy(x => x.BusinessDate).ToListAsync();
            Assert.Equal(new[] { firstDay, secondDay }, coverage.Select(x => x.BusinessDate));
            Assert.Equal(first.Value.TicketExceedTransactionId, coverage[0].PaymentId);
            Assert.Equal(second.Value.TicketExceedTransactionId, coverage[1].PaymentId);
        }

        var httpTask = fixture.ExitHttpAsync(exitRequest, data.ExitGate, data.ExitCashier);
        var qrTask = fixture.SendAsync(qrRequest, data.ExitGate, data.ExitCashier, "ExitCashier");
        await Task.WhenAll(httpTask, qrTask);
        var http = await httpTask;
        var accepted = Assert.IsType<AcceptedResult>(http);
        var pending = Assert.IsType<GateOperationResponse>(accepted.Value);
        Assert.False(pending.TicketExited);
        var qr = await qrTask;
        qr.ThrowIfFailed();
        Assert.Equal(pending.OperationId, qr.Value.OperationId);
        Assert.Equal($"/api/Gate/operations/{pending.OperationId}", accepted.Location);

        var frame = await frames.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(16, frame.Length);
        Assert.Equal(ushort.Parse("54321"), BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(1, 2)));
        var command = BinaryPrimitives.ReadUInt64BigEndian(frame.AsSpan(3, 8));
        Assert.Equal(command.ToString(), pending.CommandId);
        await fixture.WaitForStatusAsync(pending.OperationId, GateOperationStatus.Published);
        time.Advance(TimeSpan.FromSeconds(3));
        await fixture.WaitForStatusAsync(pending.OperationId, GateOperationStatus.TimedOut);
        await using (var beforeAck = fixture.OpenDb())
        {
            Assert.False(await beforeAck.Set<TicketArchive>().AnyAsync(x => x.Id == data.TicketId));
            Assert.Null((await beforeAck.Set<Ticket>().SingleAsync(x => x.Id == data.TicketId)).EndDate);
        }

        async Task CompleteOtherTicketAsync()
        {
            var otherTicket = await fixture.CreateTicketAsync(data, price: 0, confirmEntry: true);
            var other = await fixture.SendAsync(new ExitTicketCommand { TicketId = otherTicket.Id },
                data.ExitGate, data.ExitCashier, "ExitCashier");
            other.ThrowIfFailed();
            var frame = await frames.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(other.Value.CommandId, BinaryPrimitives.ReadUInt64BigEndian(frame.AsSpan(3, 8)).ToString());
            await PublishAckAsync(simulator, "ack/network/54321", MakeAck(frame));
            await fixture.WaitForStatusAsync(other.Value.OperationId, GateOperationStatus.Completed);
        }

        await CompleteOtherTicketAsync();
        var stillEligible = await fixture.SendAsync(scan, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.True(stillEligible.Value.IsValidForExit);
        Assert.Equal((120m, 0m, secondDay), (stillEligible.Value.Eligibility!.PaidAmount,
            stillEligible.Value.OutstandingAmount, stillEligible.Value.ValidExitDate));

        var fresh = await fixture.SendAsync(exitRequest, data.ExitGate, data.ExitCashier, "ExitCashier");
        fresh.ThrowIfFailed();
        Assert.NotEqual(pending.OperationId, fresh.Value.OperationId);
        Assert.NotEqual(pending.CommandId, fresh.Value.CommandId);
        var freshFrame = await frames.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        await fixture.WaitForStatusAsync(fresh.Value.OperationId, GateOperationStatus.Published);
        var reply = MakeAck(freshFrame);
        await using (var failureDb = fixture.OpenDb())
        {
            await failureDb.Database.ExecuteSqlRawAsync(
                "ALTER TABLE [TicketArchive] ADD CONSTRAINT [TestRejectArchive] CHECK ([ExceedPrice] <> 100);");
        }
        await PublishAckAsync(simulator, "ack/network/54321", reply);
        await PublishAckAsync(simulator, "ack/network/54321", reply);
        await fixture.WaitForStatusAsync(fresh.Value.OperationId, GateOperationStatus.Acknowledged);
        await fixture.Logs.WaitForAsync(log => log.Contains($"Gate transition Complete failed for {fresh.Value.OperationId}"));
        var protectedTicket = await fixture.SendAsync(scan, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Equal("GateOperationPending", protectedTicket.Value.ReasonCode);
        await CompleteOtherTicketAsync();
        DateTime? firstAck;
        await using (var failedArchive = fixture.OpenDb())
        {
            Assert.False(await failedArchive.Set<TicketArchive>().AnyAsync(x => x.Id == data.TicketId));
            Assert.Null((await failedArchive.Set<Ticket>().SingleAsync(x => x.Id == data.TicketId)).EndDate);
            var acknowledged = await failedArchive.Set<GateOperation>().SingleAsync(x => x.Id == fresh.Value.OperationId);
            Assert.Equal(data.TicketId, acknowledged.ReservedTicketId);
            Assert.Null(acknowledged.ReservedControllerId);
            firstAck = acknowledged.AcknowledgedAtUtc;
            output.WriteLine($"SQL after injected archive failure: command {acknowledged.CommandId}, status {acknowledged.Status}, " +
                $"reserved controller NULL, reserved ticket {acknowledged.ReservedTicketId}.");
            await failedArchive.Database.ExecuteSqlRawAsync("ALTER TABLE [TicketArchive] DROP CONSTRAINT [TestRejectArchive];");
        }

        await fixture.WaitForStatusAsync(fresh.Value.OperationId, GateOperationStatus.Completed);
        await using var afterAck = fixture.OpenDb();
        var archive = await afterAck.Set<TicketArchive>().Include(x => x.TicketArchiveAttachments)
            .SingleAsync(x => x.Id == data.TicketId);
        Assert.Equal(data.StartDate, archive.StartDate);
        Assert.Equal(data.UniqueCode, archive.UniqueCode);
        Assert.Equal(fresh.Value.OperationId, archive.ExitOperationId);
        Assert.Equal(firstAck, (await afterAck.Set<GateOperation>().SingleAsync(x => x.Id == fresh.Value.OperationId)).AcknowledgedAtUtc);
        Assert.Equal(120, archive.TotalPrice);
        Assert.Equal(secondDay, archive.ValidExitDate);
        Assert.Null(archive.CollectedBy);
        Assert.Single(archive.TicketArchiveAttachments);
        Assert.False(await afterAck.Set<Ticket>().AnyAsync(x => x.Id == data.TicketId));
        var archivedLookup = await fixture.SendAsync(scan, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Equal("TicketArchived", archivedLookup.Value.ReasonCode);
        Assert.False(archivedLookup.Value.IsValidForExit);

        var sanctions = await fixture.SendAsync(new CollectTicketExceedTransactionCommand(),
            data.ExitGate, data.Supervisor, "Supervisor");
        sanctions.ThrowIfFailed();
        Assert.Equal(2, sanctions.Value.TotalTransactionsCollected);
        Assert.Equal(100, sanctions.Value.TotalExceedAmountCollected);
        Assert.All(sanctions.Value.TicketExceedCollectDetails, item => Assert.Equal(data.ExitCashier, item.ResponsibleUserId));
        var baseCollection = await fixture.SendAsync(new CollectEnterTicketsCommand(),
            data.EntryGate, data.Supervisor, "Supervisor");
        baseCollection.ThrowIfFailed();
        Assert.Equal(20, baseCollection.Value.TotalOriginalPriceCollected);
        Assert.Equal(120, baseCollection.Value.TotalOriginalPriceCollected + sanctions.Value.TotalExceedAmountCollected);
        var snapshots = await afterAck.Set<TicketCollectionTransactionTicket>()
            .Where(x => x.TicketIdSnapshot == data.TicketId).ToListAsync();
        Assert.Equal(3, snapshots.Count);
        Assert.Equal(data.TicketId, Assert.Single(snapshots.Where(x => x.FinancialItemType == FinancialItemType.BaseTicketPayment)).SourceRecordId);
        Assert.Equal(
            new[] { first.Value.TicketExceedTransactionId, second.Value.TicketExceedTransactionId }.Order(),
            snapshots.Where(x => x.FinancialItemType == FinancialItemType.ExceedPayment).Select(x => x.SourceRecordId).Order());
        Assert.Equal(4, Volatile.Read(ref publishCount));
        Assert.False(frames.Reader.TryRead(out _));
        Assert.True((await fixture.SendAsync(new CollectEnterTicketsCommand(),
            data.EntryGate, data.Supervisor, "Supervisor")).IsFailure);
    }

    [SqlBrokerFact]
    public async Task FailureResultsExceptionsAndNestedFailuresRollBackRealSqlChanges()
    {
        await using var fixture = await Fixture.StartAsync();
        foreach (var failure in new[] { "result", "exception", "nested" })
        {
            var result = await fixture.SendAsync(new RollbackProbe(failure), Guid.NewGuid(), Guid.NewGuid(), "Supervisor");
            Assert.True(result.IsFailure);
        }
        await using var verify = fixture.OpenDb();
        Assert.False(await verify.Set<Sanction>().AnyAsync(x => x.Name == "rollback probe"));
        Assert.True((await fixture.SendAsync(new RollbackProbe("success"), Guid.NewGuid(), Guid.NewGuid(), "Supervisor")).IsSuccess);
        Assert.True(await verify.Set<Sanction>().AnyAsync(x => x.Name == "rollback probe"));
    }

    [SqlBrokerFact]
    public async Task ConfirmedEntryAndExitPricingPreserveTheActualCashierAndReportOnlyTheirSettlement()
    {
        var time = new ManualParkingTime(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));
        await using var fixture = await Fixture.StartAsync(time);
        using var simulator = new MqttFactory().CreateMqttClient();
        var frames = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
        simulator.ApplicationMessageReceivedAsync += args =>
        {
            frames.Writer.TryWrite(args.ApplicationMessage.PayloadSegment.ToArray());
            return Task.CompletedTask;
        };
        await simulator.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", fixture.Port)
            .WithClientId("test-entry-device-" + Guid.NewGuid().ToString("N")).Build());
        await simulator.SubscribeAsync(new MqttClientSubscribeOptionsBuilder().WithTopicFilter("sub/network/+",
            MqttQualityOfServiceLevel.AtLeastOnce).Build());

        var seeded = await fixture.SeedAsync();
        var clock = fixture.Clock;
        var now = clock.LocalNow;
        var businessDate = DateOnly.FromDateTime(now);
        Guid ticketId;
        Guid otherSupervisor;
        await using (var seedDb = fixture.OpenDb())
        {
            var configuration = await seedDb.Set<ParkingSystemConfiguration>().SingleAsync();
            configuration.Update(1, 1, 100, PriceType.Exit, VehiclePassengerData.ScannerId,
                PrintType.QrCode, true, true, true, null);
            var scheme = PricingScheme.CreateExit("Test exit hourly", 20, 1);
            var additionalSupervisor = Fixture.NewUser("test-supervisor-2", SystemRoles.SupervisorRoleId);
            seedDb.AddRange(scheme, additionalSupervisor);
            await seedDb.SaveChangesAsync();
            seedDb.Add(OrderPricingSchema.Create(scheme, 1));
            await seedDb.SaveChangesAsync();
            otherSupervisor = additionalSupervisor.Id;
        }

        var issued = await fixture.SendAsync(new AddTicketCommand { ClientRequestId = Guid.NewGuid(), VehicleNumber = "NP TEST 2" },
            seeded.EntryGate, seeded.EntryCashier, "EntranceCashier");
        issued.ThrowIfFailed();
        Assert.Null(issued.Value.TicketId);
        Assert.Null(issued.Value.QrCode);
        await using (var before = fixture.OpenDb())
            Assert.False(await before.Set<Ticket>().AnyAsync(x => x.VehicleNumber == "NP TEST 2"));
        await CompleteGateAsync(simulator, await frames.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(12)));
        await fixture.WaitForStatusAsync(issued.Value.OperationId, GateOperationStatus.Completed);
        var entered = await fixture.SendAsync(new GetEntryRequest(issued.Value.EntryRequestId),
            seeded.EntryGate, seeded.EntryCashier, "EntranceCashier");
        entered.ThrowIfFailed();
        ticketId = entered.Value.TicketId!.Value;
        Assert.Equal("Confirmed", entered.Value.EntryConfirmationStatus);
        Assert.Equal(businessDate, entered.Value.ValidExitDate);
        Assert.NotEmpty(entered.Value.QrCode!);
        time.Advance(TimeSpan.FromMinutes(1));

        var unquoted = await fixture.SendAsync(new ColletByCachierCommand { TicketId = ticketId },
            seeded.ExitGate, seeded.ExitCashier, "ExitCashier");
        Assert.True(unquoted.IsFailure);
        var quoteCommand = new CalculateSalaryCommand { TicketId = ticketId, SanctionIds = [seeded.OrdinaryId] };
        var quote = await fixture.SendAsync(quoteCommand, seeded.ExitGate, seeded.ExitCashier, "ExitCashier");
        quote.ThrowIfFailed();
        Assert.Equal(20, quote.Value.BasePrice);
        Assert.Equal(25, quote.Value.QuotedSanctions);
        Assert.Equal(0, quote.Value.ExceedPrice);
        Assert.True((await fixture.SendAsync(new ColletByCachierCommand
            { TicketId = ticketId, ExpectedBasePrice = 22 }, seeded.ExitGate, seeded.ExitCashier, "ExitCashier")).IsFailure);
        Assert.True((await fixture.SendAsync(new ColletByCachierCommand
            { TicketId = ticketId, ExpectedBasePrice = 20 }, seeded.ExitGate, seeded.ExitCashier, "ExitCashier")).IsSuccess);
        var paid = await fixture.SendAsync(quoteCommand, seeded.ExitGate, seeded.ExitCashier, "ExitCashier");
        Assert.Equal(20, paid.Value.BasePrice);
        Assert.Equal(20, paid.Value.PaidAmount);

        var exit = await fixture.SendAsync(new ExitTicketCommand { TicketId = ticketId },
            seeded.ExitGate, seeded.ExitCashier, "ExitCashier");
        exit.ThrowIfFailed();
        await CompleteGateAsync(simulator, await frames.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(12)));
        await fixture.WaitForStatusAsync(exit.Value.OperationId, GateOperationStatus.Completed);
        var collected = await fixture.SendAsync(new CollectDailyTicketCommand(),
            seeded.ExitGate, seeded.Supervisor, "Supervisor");
        collected.ThrowIfFailed();
        Assert.Equal(20, collected.Value.TotalPriceCollected);

        var history = await fixture.SendAsync(new GetSupervisorCollectionReportQuery
        {
            SupervisorId = seeded.Supervisor, FromDate = now.Date, ToDate = now.Date
        }, seeded.ExitGate, seeded.Supervisor, "Supervisor");
        history.ThrowIfFailed();
        var batch = Assert.Single(history.Value.Transactions);
        Assert.Equal(collected.Value.TransactionId, batch.TransactionId);
        var item = Assert.Single(batch.Tickets);
        Assert.Equal(seeded.ExitCashier, item.ResponsibleUserId);
        Assert.Equal(20, history.Value.TotalExitTicketsAmount);
        var other = await fixture.SendAsync(new GetSupervisorCollectionsReportQuery
        {
            SupervisorId = otherSupervisor, From = now.Date, To = now.Date
        }, seeded.ExitGate, otherSupervisor, "Supervisor");
        other.ThrowIfFailed();
        Assert.Equal(0, other.Value.Summary.GrandTotalCollectionsAmount);
        await using var verify = fixture.OpenDb();
        var archive = await verify.Set<TicketArchive>().SingleAsync(x => x.Id == ticketId);
        Assert.Equal(seeded.EntryCashier, archive.UserId);
        Assert.Equal(seeded.ExitCashier, archive.BasePaymentCashierId);
        Assert.Equal(seeded.ExitGate, archive.BasePaymentGateId);
    }

    private static async Task CompleteGateAsync(IMqttClient simulator, byte[] frame)
    {
        var controller = BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(1, 2));
        byte[] reply = [0x7B, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x7D];
        frame.AsSpan(1, 10).CopyTo(reply.AsSpan(1));
        await simulator.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"ack/network/{controller}")
            .WithPayload(reply).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());
    }

    public sealed record RollbackProbe(string Mode) : ITransactionalCommand<int>;

    public sealed class RollbackProbeHandler(IUnitOfWork db, ISender sender) : ICommandHandler<RollbackProbe, int>
    {
        public async Task<Result<int>> Handle(RollbackProbe command, CancellationToken ct)
        {
            await db.Repository<Sanction>().AddAsync(Sanction.Create("rollback probe", "", 1), ct);
            await db.SaveChangesAsync(ct);
            if (command.Mode == "exception")
                throw new InvalidOperationException("Test failure");
            if (command.Mode == "nested")
                _ = await sender.Send(new RollbackProbe("result"), ct);
            return command.Mode == "result"
                ? Result<int>.Fail(new Error("Rollback.Test", "Test failure", ErrorType.Conflict))
                : Result<int>.Ok(1);
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private WebApplication host;
        private readonly string connection;
        private readonly Func<WebApplication> createHost;
        public int Port { get; }
        public MqttTestLogs Logs { get; }
        public ParkingBusinessClock Clock { get; }
        public TestNotifications Notifications { get; }

        private Fixture(WebApplication host, string connection, int port, TimeProvider time,
            Func<WebApplication> createHost, MqttTestLogs logs, TestNotifications notifications)
        {
            this.host = host;
            this.connection = connection;
            this.createHost = createHost;
            Port = port;
            Logs = logs;
            Notifications = notifications;
            Clock = new(time, Microsoft.Extensions.Options.Options.Create(new NPark.Application.Options.ParkingBusinessOptions()));
        }

        public IServiceProvider Services => host.Services;
        public NParkDBContext OpenDb() => OpenDb(connection);

        private static NParkDBContext OpenDb(string connection) =>
            new(new DbContextOptionsBuilder<NParkDBContext>().UseSqlServer(connection).Options);

        public static async Task<Fixture> StartAsync(TimeProvider? time = null, bool seedCatalog = true,
            bool includeObsoleteSettings = false, int? brokerPort = null, bool enableMqttNetworkServices = false,
            int recoveryIntervalSeconds = 1, IMqttPublisher? publisher = null, bool failNotifications = false,
            Dictionary<string, string?>? entranceSettings = null,
            Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor? sqlProbe = null)
        {
            var port = brokerPort ?? (int.TryParse(Environment.GetEnvironmentVariable("NPARK_TEST_MQTT_PORT"), out var configuredPort)
                ? configuredPort : 1);
            var builder = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("NPARK_TEST_SQL"))
                { InitialCatalog = "NParkV2Test_" + Guid.NewGuid().ToString("N") };
            var sql = builder.ConnectionString;
            await using var db = OpenDb(sql);
            await db.Database.MigrateAsync();

            var logs = new MqttTestLogs();
            var notifications = new TestNotifications(failNotifications);
            var testTime = time ?? TimeProvider.System;
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = sql,
                ["Mqtt:Host"] = "127.0.0.1",
                ["Mqtt:Port"] = port.ToString(),
                ["Mqtt:ClientId"] = builder.InitialCatalog,
                ["Mqtt:ReconnectSeconds"] = "1",
                ["Mqtt:UseTls"] = "false",
                ["MqttHeartbeat:Enabled"] = enableMqttNetworkServices.ToString(),
                ["MqttHeartbeat:IntervalSeconds"] = "1",
                ["MqttHeartbeat:TopicPrefix"] = "sub/network",
                ["MqttHeartbeat:Payload"] = "7BFFA31A2A3A4A7D",
                ["MqttNetworkSubscriber:Enabled"] = enableMqttNetworkServices.ToString(),
                ["MqttNetworkSubscriber:ReconnectSeconds"] = "1",
                ["GateOperation:EnableExitGateMqtt"] = "true",
                ["GateOperation:RecoveryIntervalSeconds"] = recoveryIntervalSeconds.ToString(),
                ["GateOperation:AckTimeoutSeconds"] = "2",
                ["GateOperation:EnableAutomaticRetry"] = "true",
                ["GateOperation:HardwareDeduplicationConfirmed"] = "true",
                ["Jwt:Issuer"] = "npark-test",
                ["Jwt:Audience"] = "npark-test",
                ["Jwt:ExpiryMinutes"] = "5",
                ["Jwt:Secret"] = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
            };
            if (includeObsoleteSettings)
            {
                settings["OvernightParking:PenaltyMode"] = "obsolete";
                settings["OvernightParking:OvernightSanctionId"] = Guid.NewGuid().ToString();
            }
            WebApplication BuildHost()
            {
                var hostBuilder = WebApplication.CreateBuilder();
                hostBuilder.WebHost.UseUrls("http://127.0.0.1:0");
                hostBuilder.Logging.ClearProviders();
                hostBuilder.Logging.AddProvider(logs);
                hostBuilder.Configuration.AddInMemoryCollection(settings);
                if (entranceSettings is not null)
                    hostBuilder.Configuration.AddInMemoryCollection(entranceSettings);
                hostBuilder.Services.AddControllers().AddApplicationPart(typeof(TicketController).Assembly);
                hostBuilder.Services.AddHttpContextAccessor();
                hostBuilder.Services.AddSignalR();
                hostBuilder.Services.AddSingleton<NPark.Api.RealTime.NotificationAudience>();
                NPark.Application.Bootstrap.Bootstrap.AddApplicationBootstrap(hostBuilder.Services);
                NPark.Infrastructure.Bootstrap.Bootstrap.InfrastructureInjection(hostBuilder.Services, hostBuilder.Configuration);
                if (sqlProbe is not null)
                    hostBuilder.Services.AddDbContext<NParkDBContext>(options => options.AddInterceptors(sqlProbe));
                hostBuilder.Services.AddSingleton(testTime);
                hostBuilder.Services.AddSingleton<IRealtimeNotifier>(notifications);
                hostBuilder.Services.AddSingleton<IMqttCaptureSignalRNotifier>(notifications);
                hostBuilder.Services.AddSingleton<ILprSignalRNotifier>(notifications);
                if (publisher is not null)
                    hostBuilder.Services.AddSingleton(publisher);
                hostBuilder.Services.AddTransient<IRequestHandler<RollbackProbe, Result<int>>, RollbackProbeHandler>();
                var app = hostBuilder.Build();
                app.UseAuthentication();
                app.UseAuthorization();
                app.MapHub<NPark.Api.RealTime.NotificationsHub>("/hubs/notifications", o => o.CloseOnAuthenticationExpiration = true);
                app.MapHub<NPark.Api.Hubs.LprHub>("/hubs/lpr", o => o.CloseOnAuthenticationExpiration = true);
                app.MapControllers();
                return app;
            }

            var host = BuildHost();
            await host.StartAsync();
            return new(host, sql, port, testTime, BuildHost, logs, notifications) { SeedCatalog = seedCatalog };
        }

        public async Task RestartAsync()
        {
            await host.StopAsync();
            await host.DisposeAsync();
            host = createHost();
            await host.StartAsync();
        }

        private readonly SemaphoreSlim gateSelection = new(1);

        public async Task<HttpClient> DeviceAsync(Guid gateId, string? deviceId = null, int? parking = null, bool enabled = true)
        {
            await using var db = OpenDb();
            var gate = await db.Set<ParkingGate>().SingleAsync(g => g.Id == gateId);
            var settings = host.Services.GetRequiredService<IOptionsMonitor<LprDeviceOptions>>().CurrentValue;
            var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var device = new LprDevice
            {
                GateId = gateId, Id = deviceId ?? gateId.ToString(), Enabled = enabled,
                ParkingSystemConfigurationId = parking ?? gate.ParkingSystemConfigurationId,
                KeyHashes = [Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))]
            };
            settings.Devices = [.. settings.Devices.Where(x => x.Id != device.Id), device];
            var client = new HttpClient { BaseAddress = new Uri(Assert.Single(host.Urls)) };
            client.DefaultRequestHeaders.Add("X-Lpr-Device", device.Id);
            client.DefaultRequestHeaders.Add("X-Lpr-Key", key);
            return client;
        }

        // Older workflow fixtures predate occupancy. Issue a real database grant once,
        // sharing it among clients for the same simulated login. Never take another owner's gate.
        private async Task<ParkingGate?> SelectForFixtureAsync(Guid? id, Guid user)
        {
            if (!id.HasValue) return null;
            await gateSelection.WaitAsync();
            try
            {
                await using var db = OpenDb();
                var gate = await db.Set<ParkingGate>().SingleOrDefaultAsync(g => g.Id == id);
                if (gate == null || gate.IsOccupied == true) return gate;
                var role = gate.GateType == GateType.Exit ? SystemRoles.ExitCashierRoleId : SystemRoles.EntranceCashierRoleId;
                if (await db.Set<User>().AnyAsync(u => u.Id == user && u.RoleId == role) &&
                    !await db.Set<ParkingGate>().AnyAsync(g => g.IsOccupied == true && g.OccupiedBy == user))
                {
                    gate.Occupy(user, Guid.NewGuid(), Clock.UtcNow);
                    await db.SaveChangesAsync();
                }
                return gate;
            }
            finally { gateSelection.Release(); }
        }

        public async Task<HttpClient> CreateHttpClientAsync(Guid? gateId, Guid userId, bool select = true)
        {
            await using var db = OpenDb();
            await using var scope = host.Services.CreateAsyncScope();
            var provider = scope.ServiceProvider.GetRequiredService<IJwtProvider>();
            var gate = select ? await SelectForFixtureAsync(gateId, userId) :
                await db.Set<ParkingGate>().SingleOrDefaultAsync(x => x.Id == gateId);
            var owner = gate?.OccupiedBy == userId && select;
            var token = await provider.Generate(await db.Set<User>().SingleAsync(x => x.Id == userId), gate,
                sessionId: owner ? gate!.OccupancySessionId : null, occupancyId: owner ? gate!.OccupancyId : null);
            return new HttpClient
            {
                BaseAddress = new Uri(Assert.Single(host.Urls)),
                DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", token.Token) }
            };
        }

        private bool SeedCatalog { get; init; }

        public Task<Result<CreateTicketExceedTransactionCommandResponse>> PayAsync(
            CreateTicketExceedTransactionCommand request, Seed data) =>
            SendAsync(request, data.ExitGate, data.ExitCashier, "ExitCashier");

        public async Task<string> GetTicketQrAsync(Guid ticketId)
        {
            await using var db = OpenDb();
            await using var scope = host.Services.CreateAsyncScope();
            var verification = scope.ServiceProvider.GetRequiredService<IByteVerificationService>();
            var ticket = await db.Set<Ticket>().SingleAsync(x => x.Id == ticketId);
            return Convert.ToHexString(ticket.UniqueGuidPart.Concat(
                [verification.GenerateComplexByte5FromGuid(ticket.UniqueGuidPart)]).ToArray());
        }

        public async Task<T> SendAsync<T>(IRequest<T> request, Guid gate, Guid user, string role, params string[] permissions)
        {
            await using var scope = host.Services.CreateAsyncScope();
            var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            var operational = request is ExitTicketCommand or OpenGateCommand or ValidateExitByTextCommand or
                ValidateExitByVehicleNumberQuery or CalculateSalaryCommand or ColletByCachierCommand or
                CreateTicketExceedTransactionCommand or
                NPark.Application.Feature.TicketsManagement.Command.CalculateSalaryForSubscriber.CalculateSalaryForSubscriberCommand;
            http.HttpContext = Context(gate, user, role, operational ? await SelectForFixtureAsync(gate, user) : null);
            foreach (var permission in permissions)
                ((ClaimsIdentity)http.HttpContext.User.Identity!).AddClaim(new Claim(JwtClaimTypesCustom.Permission, permission));
            try { return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request); }
            finally { http.HttpContext = null; }
        }

        public async Task<IActionResult> ExitHttpAsync(ExitTicketCommand request, Guid gate, Guid user)
        {
            await using var scope = host.Services.CreateAsyncScope();
            var http = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            http.HttpContext = Context(gate, user, "ExitCashier", await SelectForFixtureAsync(gate, user));
            try
            {
                var controller = new TicketController(scope.ServiceProvider.GetRequiredService<ISender>())
                    { ControllerContext = new() { HttpContext = http.HttpContext } };
                return await controller.ExitTicket(request, CancellationToken.None);
            }
            finally { http.HttpContext = null; }
        }

        public async Task<(int Status, string Body)> ExecuteProblemAsync(IActionResult result)
        {
            await using var scope = host.Services.CreateAsyncScope();
            using var body = new MemoryStream();
            var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
            http.Response.Body = body;
            await result.ExecuteResultAsync(new ActionContext(http, new(), new()));
            return (http.Response.StatusCode, System.Text.Encoding.UTF8.GetString(body.ToArray()));
        }

        private static HttpContext Context(Guid gate, Guid user, string role, ParkingGate? selection)
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(JwtClaimTypesCustom.GateId, gate.ToString()),
                new Claim(JwtClaimTypesCustom.UserId, user.ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim(JwtClaimTypesCustom.Permission, "CollectTickets")
            ], "Integration"));
            if (selection != null && role == "Supervisor")
                ((ClaimsIdentity)principal.Identity!).AddClaim(new Claim(JwtClaimTypesCustom.Permission, "GetTickets"));
            if (selection?.OccupiedBy == user)
            {
                var identity = (ClaimsIdentity)principal.Identity!;
                identity.AddClaim(new Claim(JwtClaimTypesCustom.OccupancyId, selection.OccupancyId.ToString()!));
                identity.AddClaim(new Claim(JwtClaimTypesCustom.SessionId, selection.OccupancySessionId.ToString()!));
                identity.AddClaim(new Claim(JwtClaimTypesCustom.Permission, "GetTickets"));
                if (role == "EntranceCashier") identity.AddClaim(new Claim(JwtClaimTypesCustom.Permission, "GenerateTicket"));
            }
            return new DefaultHttpContext { User = principal };
        }

        public async Task<Seed> SeedAsync(bool sameDay = false, string exitController = "54321")
        {
            await using var db = OpenDb();
            var configuration = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Enter,
                VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
            db.Add(configuration);
            await db.SaveChangesAsync();
            var entry = ParkingGate.Create(1, GateType.Entrance, configuration.Id, controlIp: "54320");
            var exit = ParkingGate.Create(2, GateType.Exit, configuration.Id, controlIp: exitController);
            var entryCashier = NewUser("test-entry", SystemRoles.EntranceCashierRoleId);
            var exitCashier = NewUser("test-exit", SystemRoles.ExitCashierRoleId);
            var supervisor = NewUser("test-supervisor", SystemRoles.SupervisorRoleId);
            var ordinary = Sanction.Create("Test ordinary", "", 25);
            var catalogSanction = Sanction.Create("Test catalog sanction", "", 50);
            db.AddRange(entry, exit, entryCashier, exitCashier, supervisor);
            if (SeedCatalog)
                db.AddRange(ordinary, catalogSanction);
            await db.SaveChangesAsync();
            using var scope = host.Services.CreateScope();
            var clock = scope.ServiceProvider.GetRequiredService<ParkingBusinessClock>();
            var start = sameDay ? clock.LocalNow.Date : clock.LocalNow.Date.AddDays(-1).AddHours(10);
            var ticket = Ticket.Create(start, 20, entry.Id, entryCashier.Id, DateOnly.FromDateTime(start), PriceType.Enter);
            ticket.SetVehicleNumber("TEST 123");
            ticket.AddAttachment("existing-test-attachment.jpg");
            ticket.ConfirmBasePayment(entryCashier.Id, entry.Id, clock.UtcNow.AddDays(-1));
            ticket.ConfirmEntry(clock.UtcNow.AddDays(-1));
            db.Add(ticket);
            await db.SaveChangesAsync();
            return new(entry.Id, exit.Id, entryCashier.Id, exitCashier.Id, supervisor.Id,
                ticket.Id, ticket.UniqueCode, start, ordinary.Id, catalogSanction.Id);
        }

        public async Task WaitForStatusAsync(Guid id, GateOperationStatus status)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            while (!timeout.IsCancellationRequested)
            {
                await using var db = OpenDb();
                var operation = await db.Set<GateOperation>().SingleAsync(x => x.Id == id);
                if (operation.Status == status)
                    return;
                await Task.Delay(150);
            }
            await using var verify = OpenDb();
            Assert.Equal(status, (await verify.Set<GateOperation>().SingleAsync(x => x.Id == id)).Status);
        }

        public async Task<Ticket> CreateTicketAsync(Seed data, decimal price, bool confirmEntry)
        {
            await using var db = OpenDb();
            var ticket = Ticket.Create(Clock.LocalNow, price, data.EntryGate, data.EntryCashier, Clock.BusinessDate, PriceType.Enter);
            ticket.ConfirmBasePayment(data.EntryCashier, data.EntryGate, Clock.UtcNow);
            if (confirmEntry)
                ticket.ConfirmEntry(Clock.UtcNow);
            db.Add(ticket);
            await db.SaveChangesAsync();
            return ticket;
        }

        internal static User NewUser(string name, Guid role)
        {
            var user = User.Create(name, name + "@example.test", name, "test", name, name);
            user.SetRole(role);
            return user;
        }

        public async ValueTask DisposeAsync()
        {
            await host.StopAsync();
            await host.DisposeAsync();
            await using var db = OpenDb();
            await db.Database.EnsureDeletedAsync();
        }
    }

    private sealed record Seed(Guid EntryGate, Guid ExitGate, Guid EntryCashier, Guid ExitCashier, Guid Supervisor,
        Guid TicketId, string UniqueCode, DateTime StartDate, Guid OrdinaryId, Guid CatalogSanctionId);

    private sealed class ManualParkingTime(DateTimeOffset initial) : TimeProvider
    {
        private long utcTicks = initial.UtcTicks;

        public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref utcTicks), TimeSpan.Zero);

        public void SetUtc(DateTimeOffset utc) => Interlocked.Exchange(ref utcTicks, utc.UtcTicks);
        public void Advance(TimeSpan duration) => Interlocked.Add(ref utcTicks, duration.Ticks);
    }

    private sealed class TestNotifications(bool fail = false) : IRealtimeNotifier, IMqttCaptureSignalRNotifier, ILprSignalRNotifier
    {
        public System.Collections.Concurrent.ConcurrentQueue<(Guid GateId, string VehicleNumber)> Lpr { get; } = new();
        public System.Collections.Concurrent.ConcurrentQueue<TicketAddedNotification> Added { get; } = new();
        public System.Collections.Concurrent.ConcurrentQueue<GateOperationResponse> Operations { get; } = new();
        public System.Collections.Concurrent.ConcurrentQueue<TicketExitedNotification> Exited { get; } = new();
        public Channel<MqttCaptureDetectedResponse> Captures { get; } = Channel.CreateUnbounded<MqttCaptureDetectedResponse>();
        public Func<TicketExitedNotification, Task>? OnExitAsync { get; set; }
        public Task InvalidateAsync(Guid gateId, bool balance, bool tickets) => Task.CompletedTask;
        public Task NotifyGateOperationAsync(GateOperationResponse payload)
        {
            Operations.Enqueue(payload);
            return fail ? Task.FromException(new InvalidOperationException("Injected SignalR notification failure")) : Task.CompletedTask;
        }
        public Task NotifyTicketAddedAsync(TicketAddedNotification payload)
        {
            Added.Enqueue(payload);
            return fail ? Task.FromException(new InvalidOperationException("Injected TicketAdded notification failure")) : Task.CompletedTask;
        }
        public Task NotifyTicketExitedAsync(TicketExitedNotification payload)
        {
            Exited.Enqueue(payload);
            return OnExitAsync?.Invoke(payload) ?? Task.CompletedTask;
        }
        public Task NotifyCaptureDetectedAsync(MqttCaptureDetectedResponse payload, CancellationToken ct) =>
            Captures.Writer.WriteAsync(payload, ct).AsTask();
        public Task NotifyVehicleDetectedAsync(
            NPark.Application.Feature.LprSignalRManagement.Command.VehicleDetected.LprVehicleDetectedCommandResponse payload,
            CancellationToken ct)
        {
            Lpr.Enqueue((payload.GateId, payload.VehicleNumber));
            return Task.CompletedTask;
        }
    }
}

internal static class TestResultExtensions
{
    public static void ThrowIfFailed<T>(this Result<T> result) =>
        Assert.True(result.IsSuccess, result.IsSuccess ? null : string.Join("; ", result.Errors.Select(e => e.Code + " " + e.Message)));
}
