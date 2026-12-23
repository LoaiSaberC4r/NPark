using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;
using NPark.Application.Abstraction;
using NPark.Application.Feature.MqttNetworkManagement.ProcessMqttExitPacket;
using NPark.Application.Feature.TicketsManagement.Command.CalculateSalary;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Feature.TicketsManagement.Command.RegisterDispenserV2Ticket;
using NPark.Application.Feature.TicketsManagement.Command.ValidateExitByText;
using NPark.Application.Feature.TicketsManagement.Query.GetExitTicketForAdmin;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;
using static NPark.Tests.DispenserV2ProtocolTests;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private static uint Epoch(DateTime utc) => (uint)new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds();

    private static async Task SendPaperAsync(IMqttClient simulator, byte[] frame)
    {
        var result = await simulator.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic($"parking/v1/event/{EntranceController}").WithPayload(frame)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());
        Assert.True(result.IsSuccess);
    }

    private static ParkingHardwareEvent PaperRow(byte[] raw, DateTime received)
    {
        var id = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(1));
        Assert.True(ParkingEventPacketCodec.TryDecode($"parking/v1/event/{id}", raw, out var packet, out _));
        return new(id, packet.EventId, 3, packet.Lane, 1, 7, null, packet.RawTimestamp,
            packet.PaperTicket!.Value.EntryUtc, received, raw);
    }

    [SqlBrokerFact]
    public async Task DispenserV2CommitsBeforeAckUsesExistingPaymentsAndArchivesOnlyAfterExitAck()
    {
        var time = EntranceTime();
        var actor = Guid.NewGuid();
        var settings = EntranceSettings(actor);
        settings["GateOperation:EnableExitGateMqtt"] = "true";
        settings["MqttHeartbeat:ExcludedControllerIds:0"] = EntranceController.ToString();
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: settings, enableMqttNetworkServices: true);
        var data = await fixture.SeedAsync(true);
        await ConfigureEntranceAsync(fixture, data, actor, PriceType.Exit);
        var startUtc = fixture.Clock.UtcNow.AddMinutes(-40);
        var packet = Paper(EntranceController, 1, Epoch(startUtc), 42);
        var qr = packet[20..33];
        var hex = Convert.ToHexString(qr);
        var base64 = Convert.ToBase64String(qr);
        await using (var db = fixture.OpenDb())
        {
            db.Add(OrderPricingSchema.Create(PricingScheme.CreateExit("V2 hourly", 25, 1), 1));
            db.Entry(await db.Set<ParkingSystemConfiguration>().SingleAsync()).Property(x => x.AllowedParkingSlots).CurrentValue = 1;
            db.AddRange(new LprCapture(data.EntryGate, EntranceController, EntranceCamera, "RIGHT 42", startUtc.AddSeconds(-1)),
                new LprCapture(data.EntryGate, EntranceController, EntranceCamera, "NEW CAR", fixture.Clock.UtcNow),
                new LprCapture(data.EntryGate, 7, EntranceCamera, "WRONG", startUtc));
            await db.SaveChangesAsync();
        }

        using var simulator = new MqttFactory().CreateMqttClient();
        var beats = Channel.CreateUnbounded<string>();
        simulator.ApplicationMessageReceivedAsync += args =>
        {
            if (args.ApplicationMessage.PayloadSegment.Count == 8)
                beats.Writer.TryWrite(args.ApplicationMessage.Topic);
            return Task.CompletedTask;
        };
        var (commands, acks) = await SubscribeToEntranceAsync(fixture, simulator);
        using var cashier = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        const string scan = "/api/Ticket/ScanTicket";
        var unknown = await cashier.PostAsJsonAsync(scan, new { qrCode = base64 });
        Assert.Equal(HttpStatusCode.Conflict, unknown.StatusCode);
        Assert.Contains("DispenserV2TicketNotSynchronized", await unknown.Content.ReadAsStringAsync());
        var offline = await ReadExitAsync(qr);
        Assert.Equal("DispenserV2TicketNotSynchronized", offline.ErrorCode);
        Assert.Null(offline.OperationId);

        await SendPaperAsync(simulator, packet);
        AssertStorageAck(await ReadFrameAsync(acks), packet);
        Guid ticketId;
        await using (var db = fixture.OpenDb())
        {
            var issued = await db.DispenserV2TicketIdentities.SingleAsync();
            ticketId = issued.TicketId;
            var ticket = await db.Set<Ticket>().SingleAsync(t => t.Id == ticketId);
            var hardware = await db.ParkingHardwareEvents.SingleAsync();
            Assert.Equal(hardware.Id, issued.HardwareEventId);
            Assert.Equal(ParkingEventProcessingStatus.Completed, hardware.ProcessingStatus);
            Assert.Equal(qr, issued.OriginalQrBytes);
            Assert.Equal(startUtc, issued.EntryUtc);
            Assert.Equal(fixture.Clock.UtcNow, issued.ReceivedAtUtc);
            Assert.Equal(ticket.Id, hardware.TicketId);
            Assert.Equal(startUtc, ticket.EntryConfirmedAtUtc);
            Assert.Equal(fixture.Clock.ToBusinessTime(startUtc), ticket.StartDate);
            Assert.Equal(DateOnly.FromDateTime(ticket.StartDate), ticket.ValidExitDate);
            Assert.Equal((actor, data.EntryGate, "RIGHT 42"), (ticket.UserId, ticket.GateId, ticket.VehicleNumber));
            Assert.Equal(ticketId, (await db.LprCaptures.SingleAsync(x => x.Id == hardware.LprCaptureId)).TicketId);
            Assert.Equal(EntryConfirmationStatus.Confirmed, ticket.EntryConfirmationStatus);
            Assert.Equal(PriceType.Exit, ticket.PricingModeSnapshot);
            Assert.Equal(BasePaymentStatus.Unpaid, ticket.BasePaymentStatus);
            Assert.False(ticket.BasePriceCalculated || ticket.IsSubscriber || ticket.IsCollected || ticket.IsCashierCollected);
            Assert.Null(ticket.EndDate);
            Assert.Null(ticket.CardNumber);
            Assert.Equal(0m, ticket.Price + ticket.ExceedPrice);
            Assert.Null(hardware.GateOperationId);
            Assert.False(await db.PendingEntryRequests.AnyAsync());
            Assert.False(await db.Set<GateOperation>().AnyAsync());
        }
        await fixture.Logs.WaitForAsync(log => log.Contains("V2 entry exceeds capacity"));
        await using (var scope = fixture.Services.CreateAsyncScope())
        {
            var slots = await scope.ServiceProvider.GetRequiredService<IAdmissionCapacity>().ReadAsync(default);
            Assert.Equal(2, slots.VehiclesInside);
            Assert.True(slots.IsOverCapacity);
        }
        Assert.Equal("sub/network/54321", await beats.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.False(commands.TryRead(out _));
        Assert.Null(Assert.Single(fixture.Notifications.Added).EntryRequestId);
        var result = await cashier.PostAsJsonAsync(scan, new { qrCode = base64 });
        result.EnsureSuccessStatusCode();
        Assert.Equal(ticketId, (await result.Content.ReadFromJsonAsync<GetExitTicketForAdminQueryResponse>())!.Id);
        const string longCard = "12345678901234567890123456";
        await using (var legacyDb = fixture.OpenDb())
        {
            (await legacyDb.Set<Ticket>().FindAsync(data.TicketId))!.AssignVisitorCard(longCard);
            await legacyDb.SaveChangesAsync();
        }
        Assert.Equal(data.TicketId, (await LookupAsync(longCard)).TicketId);
        var legacy = await fixture.GetTicketQrAsync(data.TicketId);
        (await cashier.PostAsJsonAsync(scan, new { qrCode = Convert.ToBase64String(Convert.FromHexString(legacy)) })).EnsureSuccessStatusCode();
        Assert.False((await cashier.PostAsJsonAsync(scan, new { qrCode = Convert.ToBase64String(Encoding.ASCII.GetBytes(hex)) })).IsSuccessStatusCode);
        var alias = await fixture.GetTicketQrAsync(ticketId);
        Assert.Null((await LookupAsync(alias)).TicketId);
        Assert.Null((await LookupAsync(hex[..10])).TicketId);
        Assert.Equal(ticketId, (await LookupAsync(base64)).TicketId);
        Assert.Equal("BasePaymentRequired", (await LookupAsync(hex)).ReasonCode);
        Assert.Equal("BasePaymentRequired", (await ReadExitAsync(qr)).ErrorCode);
        Assert.Equal("MqttExit.ControllerId.Mismatch", (await ReadExitAsync(qr, "1")).ErrorCode);
        var altered = qr.ToArray();
        altered[^1] ^= 1;
        Assert.Equal("DispenserV2TicketNotSynchronized", (await ReadExitAsync(altered)).ErrorCode);
        var quote = await fixture.SendAsync(new CalculateSalaryCommand { TicketId = ticketId },
            data.ExitGate, data.ExitCashier, "ExitCashier");
        quote.ThrowIfFailed();
        Assert.Equal(25, quote.Value.BasePrice);
        (await cashier.PostAsJsonAsync("/api/Ticket/CollectCashierV2", new { ticketId, expectedBasePrice = 25 })).EnsureSuccessStatusCode();
        time.Advance(TimeSpan.FromDays(1));
        Assert.True((await LookupAsync(hex)).RequiresOvernightPenalty);
        var payment = Payment(data with { TicketId = ticketId, StartDate = fixture.Clock.ToBusinessTime(startUtc) },
            data.OrdinaryId, 25, "v2-renewal");
        var renewal = await fixture.PayAsync(payment, data);
        renewal.ThrowIfFailed();
        Assert.Equal(hex, renewal.Value.TicketInfo);
        Assert.Equal(fixture.Clock.BusinessDate, renewal.Value.ValidExitDate);
        Assert.Equal(renewal.Value.TicketExceedTransactionId, (await fixture.PayAsync(payment, data)).Value.TicketExceedTransactionId);
        await SendPaperAsync(simulator, packet);
        AssertStorageAck(await ReadFrameAsync(acks), packet);
        Assert.True((await LookupAsync(hex)).IsValidForExit);

        await fixture.Logs.WaitForAsync(x => x.Contains("MQTT subscriber connected."));
        byte[] readerFrame = [0x7B, 0xD4, 0x31, 0xBD, .. qr, 0x7D];
        var readerResult = await simulator.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic("publish/network/54321").WithPayload(readerFrame)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build());
        Assert.True(readerResult.IsSuccess);
        var exit = await fixture.Notifications.Captures.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(ticketId, exit.TicketId);
        Assert.True(exit.IsValidForExit, exit.ErrorCode);
        var open = await ReadFrameAsync(commands);
        Assert.Equal("sub/network/54321", open.Topic);
        Assert.Equal(16, open.PayloadSegment.Count);
        await fixture.WaitForStatusAsync(exit.OperationId!.Value, GateOperationStatus.Published);
        await PublishAckAsync(simulator, "ack/network/54321", MakeAck(open));
        await fixture.WaitForStatusAsync(exit.OperationId.Value, GateOperationStatus.Completed);
        Assert.Equal("TicketArchived", (await LookupAsync(hex)).ReasonCode);
        Assert.Equal("TicketArchived", (await ReadExitAsync(qr)).ErrorCode);
        Assert.Equal(hex, (await fixture.PayAsync(payment, data)).Value.TicketInfo);
        await SendPaperAsync(simulator, packet);
        AssertStorageAck(await ReadFrameAsync(acks), packet);
        await using var verify = fixture.OpenDb();
        Assert.Equal(ticketId, (await verify.DispenserV2TicketIdentities.SingleAsync()).TicketId);
        Assert.Null(await verify.Set<Ticket>().FindAsync(ticketId));
        var archive = await verify.Set<TicketArchive>().SingleAsync();
        Assert.Equal((ticketId, fixture.Clock.ToBusinessTime(startUtc), 25m, 25m),
            (archive.Id, archive.StartDate, archive.Price, archive.ExceedPrice));
        Assert.Single(await verify.Set<GateOperation>().ToListAsync());
        Assert.Single(fixture.Notifications.Added);
        Assert.False(commands.TryRead(out _));

        async Task<ValidateExitByTextCommandResponse> LookupAsync(string text) =>
            (await fixture.SendAsync(new ValidateExitByTextCommand { Text = text }, data.ExitGate, data.ExitCashier, "ExitCashier")).Value;
        async Task<ProcessMqttExitPacketResponse> ReadExitAsync(byte[] bytes, string controller = "54321") =>
            (await fixture.SendAsync(new ProcessMqttExitPacketCommand
                { DeviceId = controller, PayloadBytes = [0x7B, 0xD4, 0x31, 0xBD, .. bytes, 0x7D] },
                data.ExitGate, data.ExitCashier, "ExitCashier")).Value;
    }

    [SqlFact]
    public async Task DispenserV2ConcurrentRegistrationBindsOneCaptureAndProtectsTheOriginalLane()
    {
        var actor = Guid.NewGuid();
        var settings = EntranceSettings(actor);
        settings["AutomaticVisitorEntry:SupportedControllerIds:1"] = "54322";
        await using var fixture = await Fixture.StartAsync(EntranceTime(), entranceSettings: settings);
        var data = await fixture.SeedAsync(true);
        await ConfigureEntranceAsync(fixture, data, actor, PriceType.Exit);
        var now = fixture.Clock.UtcNow;
        var utc = Epoch(now.AddDays(-1));
        var first = PaperRow(Paper(EntranceController, 1, utc, uint.MaxValue), now);
        var sameCapture = PaperRow(Paper(EntranceController, 1, utc, 2), now);
        var conflict = PaperRow(Paper(EntranceController, 1, utc + 1, uint.MaxValue), now);
        var second = PaperRow(Paper(54322, 3, utc, uint.MaxValue), now);
        var reassigned = PaperRow(Paper(EntranceController, 3, utc, 4), now);
        var reservedPlate = PaperRow(Paper(EntranceController, 1, utc + 60, 5), now);
        var capture = new LprCapture(data.EntryGate, EntranceController, EntranceCamera, "FIRST", now.AddDays(-1));
        await using var db = fixture.OpenDb();
        var original = (await db.Set<ParkingGate>().FindAsync(data.EntryGate))!;
        var other = ParkingGate.Create(3, GateType.Entrance, original.ParkingSystemConfigurationId, controlIp: "54322");
        db.AddRange(first, sameCapture, conflict, second, reassigned, reservedPlate, other, capture,
            new LprCapture(data.EntryGate, EntranceController, EntranceCamera, "test123", now.AddDays(-1).AddSeconds(58)));
        await db.SaveChangesAsync();

        var results = await Task.WhenAll(Enumerable.Repeat(first, 4).Append(sameCapture).Select(Register));
        Assert.Equal(2, results.Count(x => x.Added != null));
        Assert.All(results, result => Assert.Null(result.Rejection));
        Assert.Equal("DispenserV2IdentityConflict", (await Register(conflict)).Rejection);
        Assert.NotNull((await Register(second)).Added);
        Assert.NotNull((await Register(reservedPlate)).Added);
        var tickets = await db.Set<Ticket>().AsNoTracking().Where(t => t.Id != data.TicketId).ToListAsync();
        Assert.Equal(4, tickets.Count);
        var assigned = Assert.Single(tickets, t => t.VehicleNumber != null);
        Assert.Equal("FIRST", assigned.VehicleNumber);
        Assert.Equal(assigned.Id, (await db.LprCaptures.AsNoTracking().SingleAsync(x => x.Id == capture.Id)).TicketId);
        Assert.All(tickets, t => Assert.Equal(fixture.Clock.BusinessDate.AddDays(-1), t.ValidExitDate));
        Assert.Equal(2, await db.DispenserV2TicketIdentities.CountAsync(x => x.TicketSequence == uint.MaxValue));
        original.SetControlIp("54323");
        other.SetControlIp(EntranceController.ToString());
        await db.SaveChangesAsync();
        Assert.Equal(new DispenserRegistration(), await Register(first));
        Assert.Equal("DispenserV2ControllerMappingConflict", (await Register(reassigned)).Rejection);
        Assert.Equal(4, await db.DispenserV2TicketIdentities.CountAsync());
        Assert.False(await db.Set<GateOperation>().AnyAsync());

        async Task<DispenserRegistration> Register(ParkingHardwareEvent item)
        {
            var result = await fixture.SendAsync(new RegisterDispenserV2TicketCommand(item.Id),
                data.EntryGate, actor, "EntranceCashier");
            result.ThrowIfFailed();
            return result.Value;
        }
    }

    [SqlBrokerFact]
    public async Task DispenserV2InvalidConfigurationsAndConflictingEventsNeverReceiveSuccess()
    {
        var actor = Guid.NewGuid();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), entranceSettings: EntranceSettings(actor));
        var data = await fixture.SeedAsync(true);
        using var simulator = new MqttFactory().CreateMqttClient();
        var (commands, acks) = await SubscribeToEntranceAsync(fixture, simulator);
        var utc = Epoch(fixture.Clock.UtcNow);
        await Reject(1, "AutomaticVisitorEntryRequiresExitPricing");
        await SetPricingModeAsync(fixture, PriceType.Exit);
        await Reject(2, "AutomaticVisitorSystemActorUnavailable");
        await ConfigureEntranceAsync(fixture, data, actor, PriceType.Exit, false);
        await Reject(3, "DispenserV2ControllerMappingConflict", 2);
        var valid = Paper(EntranceController, 1, utc, 4);
        await SendPaperAsync(simulator, valid);
        AssertStorageAck(await ReadFrameAsync(acks), valid);
        await SendPaperAsync(simulator, Paper(EntranceController, 2, utc, 4));
        await fixture.Logs.WaitForAsync(x => x.Contains("ParkingEventPayloadConflict"));
        await SendPaperAsync(simulator, Paper(EntranceController, 1, utc + 1, 4));
        await fixture.Logs.WaitForAsync(x => x.Contains("DispenserV2IdentityConflict"));
        await using var db = fixture.OpenDb();
        (await db.Set<ParkingGate>().FindAsync(data.EntryGate))!.SetControlIp("123");
        await db.SaveChangesAsync();
        await Reject(5, "EntranceControllerNotMapped");
        await SendPaperAsync(simulator, valid);
        AssertStorageAck(await ReadFrameAsync(acks), valid);
        Assert.False(acks.TryRead(out _));
        Assert.False(commands.TryRead(out _));
        Assert.Single(await db.DispenserV2TicketIdentities.ToListAsync());
        Assert.Equal(5, await db.ParkingHardwareEvents.CountAsync(x => x.ProcessingStatus == ParkingEventProcessingStatus.Rejected &&
            x.StorageAckSentAtUtc == null && x.TicketId == null));

        async Task Reject(uint sequence, string reason, byte lane = 1)
        {
            await SendPaperAsync(simulator, Paper(EntranceController, lane, utc, sequence));
            await WaitForAsync(fixture, context => context.ParkingHardwareEvents.AnyAsync(x => x.FailureReasonCode == reason), x => x);
            Assert.False(acks.TryRead(out _));
        }
    }

    [SqlFact]
    public async Task DispenserV2RollbackRestartAndLostAckTimestampRecoverWithoutReissuing()
    {
        var actor = Guid.NewGuid();
        var time = EntranceTime();
        var publisher = new PaperAckProbe();
        await using var fixture = await Fixture.StartAsync(time, publisher: publisher, entranceSettings: EntranceSettings(actor));
        var data = await fixture.SeedAsync(true);
        await ConfigureEntranceAsync(fixture, data, actor, PriceType.Exit, false);
        var frame = Paper(EntranceController, 1, Epoch(fixture.Clock.UtcNow.AddDays(-2)), 42);
        var row = PaperRow(frame, fixture.Clock.UtcNow);
        await using var db = fixture.OpenDb();
        db.Add(row);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE DispenserV2TicketIdentity ADD CONSTRAINT CK_InjectFailure CHECK (TicketSequence <> 42)
            """);
        time.Advance(TimeSpan.FromSeconds(3));
        await WaitForAsync(fixture, context => context.ParkingHardwareEvents.AnyAsync(x => x.ProcessingAttempts > 0), x => x);
        Assert.False(await db.DispenserV2TicketIdentities.AnyAsync());
        Assert.Equal(1, await db.Set<Ticket>().CountAsync());
        Assert.Equal(0, publisher.Attempts);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE DispenserV2TicketIdentity DROP CONSTRAINT CK_InjectFailure");
        await fixture.RestartAsync();
        time.Advance(TimeSpan.FromSeconds(65));
        await fixture.Logs.WaitForAsync(log => log.Contains("V2 storage ACK publication or timestamp persistence failed"));
        var committed = await db.DispenserV2TicketIdentities.SingleAsync();
        Assert.Equal(2, await db.Set<Ticket>().CountAsync());
        Assert.Null((await db.ParkingHardwareEvents.AsNoTracking().SingleAsync()).StorageAckSentAtUtc);
        await fixture.RestartAsync();
        time.Advance(TimeSpan.FromSeconds(65));
        await WaitForAsync(fixture, context => context.ParkingHardwareEvents.AnyAsync(x => x.StorageAckSentAtUtc != null), x => x);
        var count = publisher.Attempts;
        Assert.True(count >= 2);
        // Simulate the durable state after the broker received the ACK but the timestamp update failed.
        await db.ParkingHardwareEvents.ExecuteUpdateAsync(u => u.SetProperty(x => x.StorageAckSentAtUtc, (DateTime?)null));
        await fixture.RestartAsync();
        await WaitForAsync(fixture, context => context.ParkingHardwareEvents.AnyAsync(x => x.StorageAckSentAtUtc != null), x => x);
        Assert.True(publisher.Attempts > count);
        Assert.Equal(ParkingEventPacketCodec.EncodeStorageAck(frame), publisher.Payload);
        Assert.Equal(committed.TicketId, (await db.DispenserV2TicketIdentities.SingleAsync()).TicketId);
        Assert.Equal(2, await db.Set<Ticket>().CountAsync());
        Assert.False(await db.Set<GateOperation>().AnyAsync());
    }

    private sealed class PaperAckProbe : IMqttPublisher
    {
        public int Attempts;
        public byte[]? Payload { get; private set; }
        public Task EnsureConnectedAsync(CancellationToken ct) => Task.CompletedTask;
        public Task PublishStringAsync(string topic, string payload, MqttPublishOptions options, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task PublishBytesAsync(string topic, ReadOnlyMemory<byte> payload, MqttPublishOptions options,
            CancellationToken ct, Func<bool>? canPublish = null)
        {
            Assert.Equal($"parking/v1/ack/{EntranceController}", topic);
            Assert.Equal(new MqttPublishOptions(1, false), options);
            if (Interlocked.Increment(ref Attempts) == 1)
                throw new IOException("Injected broker outage");
            Payload = payload.ToArray();
            return Task.CompletedTask;
        }
    }

    [SqlFact]
    public async Task DispenserV2IdempotentMigrationPreservesLegacyTicketsAndEnforcesRegistryIntegrity()
    {
        const string previous = "20261223105219_MembershipGateSettlement";
        const string current = "20261223132902_AddDispenserV2TicketIdentity";
        await using var fixture = await Fixture.StartAsync(recoveryIntervalSeconds: 120);
        var data = await fixture.SeedAsync();
        await using var db = fixture.OpenDb();
        await db.Database.MigrateAsync(previous);
        var script = db.GetService<IMigrator>().GenerateScript(previous, current, MigrationsSqlGenerationOptions.Idempotent);
        await db.Database.OpenConnectionAsync();
        try
        {
            for (var pass = 0; pass < 2; pass++)
                foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                    if (!string.IsNullOrWhiteSpace(batch))
                        await db.Database.ExecuteSqlRawAsync(batch);
        }
        finally { await db.Database.CloseConnectionAsync(); }

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        var legacy = await db.Set<Ticket>().SingleAsync();
        Assert.Equal((data.TicketId, data.UniqueCode), (legacy.Id, legacy.UniqueCode));
        Assert.False(await db.DispenserV2TicketIdentities.AnyAsync());
        const string insert = """
            INSERT INTO DispenserV2TicketIdentity
            (TicketId,ParkingSystemConfigurationId,GateId,ControllerId,HardwareGateId,TicketSequence,OriginalQrBytes,EntryUtc,ReceivedAtUtc,HardwareEventId)
            VALUES (NEWID(),{0},NEWID(),{1},{2},{3},{4},SYSUTCDATETIME(),SYSUTCDATETIME(),NEWID())
            """;
        var qr = Convert.FromHexString("0000002AED020065016B2B9830");
        foreach (var args in new[] { new long[] { 0, 101, 1, 42 }, [1, 0, 1, 42], [1, 65536, 1, 42],
                     [1, 101, 0, 42], [1, 101, 1, 0], [1, 101, 1, 4294967296] })
        {
            var error = await Assert.ThrowsAsync<SqlException>(() =>
                db.Database.ExecuteSqlRawAsync(insert, args[0], args[1], args[2], args[3], qr));
            Assert.Equal(547, error.Number);
        }
        await db.Database.ExecuteSqlRawAsync(insert, 1, 101, 1, 42, qr);
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(insert, 1, 101, 1, 43, qr));
        Assert.Equal(2601, duplicate.Number);
        var immutable = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE DispenserV2TicketIdentity SET TicketSequence=43"));
        Assert.Equal(51208, immutable.Number);
        Assert.Equal(51209, (await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync(previous))).Number);
        Assert.Single(await db.DispenserV2TicketIdentities.AsNoTracking().ToListAsync());
    }

    [SqlBrokerFact]
    public async Task DispenserV2RetriesSqlUniqueViolationRejectsCrossParkingAndRespectsPendingPlate()
    {
        var actor = Guid.NewGuid();
        var probe = new PaperCollisionProbe();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), entranceSettings: EntranceSettings(actor), sqlProbe: probe);
        var data = await fixture.SeedAsync(true);
        await ConfigureEntranceAsync(fixture, data, actor, PriceType.Exit);
        var now = fixture.Clock.UtcNow;
        var packet = Paper(EntranceController, 1, Epoch(now), 1);
        await using var db = fixture.OpenDb();
        var pending = new PendingEntryRequest(Guid.NewGuid(), data.EntryGate, data.EntryCashier, EntranceController,
            PriceType.Exit, 0, null, fixture.Clock.LocalNow, now, Guid.NewGuid(), "paper-test", "PENDING 1", null, null);
        pending.BeginAttempt(Guid.NewGuid());
        db.AddRange(pending, new LprCapture(data.EntryGate, EntranceController, EntranceCamera, "pending1", now));
        await db.SaveChangesAsync();

        probe.ExistingCode = Convert.FromHexString(data.UniqueCode);
        using var simulator = new MqttFactory().CreateMqttClient();
        var (commands, acks) = await SubscribeToEntranceAsync(fixture, simulator);
        await SendPaperAsync(simulator, packet);
        AssertStorageAck(await ReadFrameAsync(acks), packet);
        Assert.True(probe.InjectedCollision);
        Assert.Equal(2, probe.InsertAttempts);
        await fixture.Logs.WaitForAsync(x => x.Contains("V2 registration retry after conflict"));
        var issued = await db.DispenserV2TicketIdentities.SingleAsync();
        var ticket = await db.Set<Ticket>().SingleAsync(x => x.Id == issued.TicketId);
        Assert.NotEqual(data.UniqueCode, ticket.UniqueCode);
        Assert.Null(ticket.VehicleNumber);
        Assert.Null((await db.LprCaptures.SingleAsync()).TicketId);
        Assert.Equal(2, await db.Set<Ticket>().CountAsync());

        var other = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Exit,
            VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
        db.Add(other);
        await db.SaveChangesAsync();
        var exit = ParkingGate.Create(4, GateType.Exit, other.Id, controlIp: "54323");
        db.Add(exit);
        await db.SaveChangesAsync();
        var lookup = await fixture.SendAsync(new ProcessMqttExitPacketCommand
        {
            DeviceId = "54323", PayloadBytes = Encoding.ASCII.GetBytes(Convert.ToHexString(packet[20..33]))
        }, exit.Id, data.ExitCashier, "ExitCashier");
        lookup.ThrowIfFailed();
        Assert.Equal("DispenserV2TicketNotSynchronized", lookup.Value.ErrorCode);
        Assert.Null(lookup.Value.TicketId);
        Assert.False(commands.TryRead(out _));
    }

    private sealed class PaperCollisionProbe : DbCommandInterceptor
    {
        public byte[]? ExistingCode;
        public bool InjectedCollision;
        public int InsertAttempts;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            // Force the first GUID prefix check to see the seeded ticket, then exercise the
            // SQL Server unique-key exception path on the first actual registration write.
            if (!InjectedCollision && ExistingCode != null && command.CommandText.Contains("FROM [Tickets]") &&
                command.CommandText.Contains("[UniqueGuidPart] =") &&
                command.Parameters.Cast<DbParameter>().FirstOrDefault(p => p.Value is byte[] { Length: 4 }) is { } parameter)
            {
                parameter.Value = ExistingCode;
                InjectedCollision = true;
            }
            if (command.CommandText.Contains("INSERT INTO [DispenserV2TicketIdentity]") && ++InsertAttempts == 1)
                command.CommandText = "CREATE TABLE #Conflict (Id int PRIMARY KEY); INSERT #Conflict VALUES (1),(1);" + command.CommandText;
            return ValueTask.FromResult(result);
        }
    }

    [SqlBrokerFact]
    public async Task DispenserV2DisabledWithholdsAckAndHeartbeatExclusionDoesNotBlockCommands()
    {
        var time = EntranceTime();
        var settings = EntranceSettings();
        settings["MqttParkingEvents:Enabled"] = "true";
        settings["GateOperation:EnableExitGateMqtt"] = "true";
        settings["MqttHeartbeat:ExcludedControllerIds:0"] = "54321";
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: settings, enableMqttNetworkServices: true);
        var data = await fixture.SeedAsync(true);
        await SetPricingModeAsync(fixture, PriceType.Exit);
        using var simulator = new MqttFactory().CreateMqttClient();
        var beats = Channel.CreateUnbounded<string>();
        simulator.ApplicationMessageReceivedAsync += args =>
        {
            if (args.ApplicationMessage.PayloadSegment.Count == 8)
                beats.Writer.TryWrite(args.ApplicationMessage.Topic);
            return Task.CompletedTask;
        };
        var (commands, acks) = await SubscribeToEntranceAsync(fixture, simulator);
        var paper = Paper(EntranceController, 1, Epoch(fixture.Clock.UtcNow), 9);
        await SendPaperAsync(simulator, paper);
        await WaitForAsync(fixture, db => db.ParkingHardwareEvents.AnyAsync(x => x.Schema == 3), x => x);
        time.Advance(TimeSpan.FromMinutes(1));
        var visitor = VisitorPacket(11, "AABBCCDD");
        await PublishVisitorAsync(simulator, visitor);
        AssertStorageAck(await ReadFrameAsync(acks), visitor);
        for (var i = 0; i < 2; i++)
            Assert.Equal($"sub/network/{EntranceController}", await beats.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(12)));
        await using var db = fixture.OpenDb();
        var stored = await db.ParkingHardwareEvents.SingleAsync(x => x.Schema == 3);
        Assert.Equal(data.EntryGate, stored.GateId);
        Assert.Null(stored.StorageAckSentAtUtc);
        Assert.False(acks.TryRead(out _));
        Assert.False(await db.DispenserV2TicketIdentities.AnyAsync());
        Assert.False(commands.TryRead(out _));

        using var cashier = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        var operation = await RequestExitAsync(cashier, new ExitTicketCommand { TicketId = data.TicketId, RequestId = Guid.NewGuid() });
        var open = await ReadFrameAsync(commands);
        AssertOpen(open, operation, 54321);
        await fixture.WaitForStatusAsync(operation.OperationId, GateOperationStatus.Published);
        await PublishAckAsync(simulator, "ack/network/54321", MakeAck(open));
        await fixture.WaitForStatusAsync(operation.OperationId, GateOperationStatus.Completed);
    }
}
