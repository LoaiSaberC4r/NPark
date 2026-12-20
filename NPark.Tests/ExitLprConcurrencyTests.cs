using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MQTTnet;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.TicketsManagement.Command.ColletByCachier;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlFact]
    public async Task AnonymousLprIndependentPlatesAndIdsRemainDistinctUnderConcurrency()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1,
            entranceSettings: new() { ["LprExit:AutomationMode"] = "Frontend" });
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var camera = fixture.AnonymousClient();
        var readings = Enumerable.Range(0, 6).Select(i => Reading($"PLATE{i}", Guid.NewGuid())).ToArray();
        var results = await Task.WhenAll(readings.Select(input => CaptureAsync(camera, input)));
        Assert.All(results, result => Assert.Equal("FrontendAccepted", result.Disposition));
        Assert.Equal(readings.Length, results.Select(result => result.CaptureId).Distinct().Count());
        await using var db = fixture.OpenDb();
        Assert.Equal(readings.Length, await db.Set<LprCaptureReceipt>().CountAsync());
        Assert.Equal(readings.Length, fixture.Notifications.Lpr.Count);
        Assert.Empty(db.Set<GateOperation>());
    }

    // Hold the first real SQL transaction immediately after its ticket lock is granted.
    // Start the contender while it is held, then let both production handlers finish.
    private sealed class TicketLockBarrier : DbCommandInterceptor
    {
        private string? resource;
        private int requests;
        private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Held { get; } = Signal();
        public TaskCompletionSource Contending { get; } = Signal();
        public TaskCompletionSource Release { get; } = Signal();

        public void Arm(Guid ticket) => resource = $"NPark:Finance:ticket:{ticket:N}";

        private bool Matches(DbCommand command) => resource != null && command.CommandText.Contains("sp_getapplock") &&
            command.Parameters.Cast<DbParameter>().Any(p => p.Value is string value && value == resource);

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Matches(command) && Interlocked.Increment(ref requests) == 2)
                Contending.TrySetResult();
            return ValueTask.FromResult(result);
        }

        public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (Matches(command) && Held.TrySetResult())
                await Release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
            return result;
        }
    }

    private static async Task<Ticket> QuotedVisitorAsync(Fixture fixture, Seed seed)
    {
        var (_, _, tier) = await SeedPricingAsync(fixture);
        await SetPricingModeAsync(fixture, PriceType.Exit, TimeSpan.FromMinutes(2));
        await using var db = fixture.OpenDb();
        db.Attach(tier);
        db.Add(OrderPricingSchema.Create(tier, 1));
        var ticket = Ticket.Create(fixture.Clock.LocalNow.AddMinutes(-59), 0, seed.EntryGate, seed.EntryCashier,
            fixture.Clock.BusinessDate, PriceType.Exit);
        ticket.SetVehicleNumber("DUE 25");
        ticket.ConfirmEntry(fixture.Clock.UtcNow);
        db.Add(ticket);
        await db.SaveChangesAsync();
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        (await cashier.PostAsJsonAsync("/api/Ticket/CalculateQrCodeTicketSalary", new { ticketId = ticket.Id }))
            .EnsureSuccessStatusCode();
        await db.Entry(ticket).ReloadAsync();
        Assert.Equal(25m, ticket.Price);
        return ticket;
    }

    [SqlFact]
    public Task Pr15BaseConfirmationOwnsTicketBeforeLpr() => RacePaymentAsync(overnight: false, paymentFirst: true);

    [SqlFact]
    public Task Pr15LprOwnsTicketBeforeBaseConfirmation() => RacePaymentAsync(overnight: false, paymentFirst: false);

    [SqlFact]
    public Task Pr15OvernightConfirmationOwnsTicketBeforeLpr() => RacePaymentAsync(overnight: true, paymentFirst: true);

    [SqlFact]
    public Task Pr15LprOwnsTicketBeforeOvernightConfirmation() => RacePaymentAsync(overnight: true, paymentFirst: false);

    private static async Task RacePaymentAsync(bool overnight, bool paymentFirst)
    {
        var barrier = new TicketLockBarrier();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120, sqlProbe: barrier);
        var seed = await fixture.SeedAsync(sameDay: !overnight);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        await using var db = fixture.OpenDb();
        var ticket = overnight ? await db.Set<Ticket>().AsNoTracking().SingleAsync() : await QuotedVisitorAsync(fixture, seed);
        using var camera = fixture.AnonymousClient();
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        var body = new VerifyBasePayment(ticket.Id, 25);
        var fine = Payment(seed, seed.OrdinaryId, 25, "race");
        Task<HttpResponseMessage> Pay() => overnight
            ? cashier.PostAsJsonAsync("/api/TicketExceedTransaction/Create", fine)
            : cashier.PostAsJsonAsync("/api/Ticket/CollectCashierV2", body);
        var reading = Reading(ticket.VehicleNumber!, Guid.NewGuid());
        Task<HttpResponseMessage> Capture() => camera.PostAsJsonAsync(LprPath, reading);
        barrier.Arm(ticket.Id);
        var first = paymentFirst ? Pay() : Capture();
        Task<HttpResponseMessage> second;
        try
        {
            await barrier.Held.Task.WaitAsync(TimeSpan.FromSeconds(12));
            second = paymentFirst ? Capture() : Pay();
            await barrier.Contending.Task.WaitAsync(TimeSpan.FromSeconds(12));
            Assert.Empty(db.Set<GateOperation>());
            Assert.Empty(db.Set<TicketExceedTransaction>());
        }
        finally { barrier.Release.TrySetResult(); }
        await Task.WhenAll(first, second);
        using var paid = await (paymentFirst ? first : second);
        using var detected = await (paymentFirst ? second : first);
        Assert.True(paid.IsSuccessStatusCode, await paid.Content.ReadAsStringAsync());
        var result = await detected.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<
            NPark.Application.Feature.LprSignalRManagement.Command.VehicleDetected.LprVehicleDetectedCommandResponse>();
        if (!paymentFirst)
        {
            Assert.Equal(overnight ? "OvernightPenaltyRequired" : "BasePaymentRequired", result!.ReasonCode);
            Assert.Null(result.Operation);
            Assert.Empty(db.Set<GateOperation>());
            var replay = await CaptureAsync(camera, reading);
            Assert.Equal(("DuplicateSuppressed", result.ReasonCode), (replay.Disposition, replay.ReasonCode));
            Assert.Null(replay.Operation);
            result = await CaptureAsync(camera, Reading(ticket.VehicleNumber!, Guid.NewGuid()));
        }
        Assert.Equal("BackendAccepted", result!.Disposition);
        var operation = await db.Set<GateOperation>().SingleAsync();
        Assert.Equal(result.CaptureId, operation.Id);
        Assert.Equal(ticket.Id, operation.ReservedTicketId);
        Assert.Equal(54321, operation.ReservedControllerId);
        var after = await db.Set<Ticket>().AsNoTracking().SingleAsync(t => t.Id == ticket.Id);
        Assert.Equal((ticket.StartDate, ticket.UniqueCode, fixture.Clock.BusinessDate),
            (after.StartDate, after.UniqueCode, after.ValidExitDate));
        if (overnight)
        {
            (await Pay()).EnsureSuccessStatusCode();
            var row = await db.Set<TicketExceedTransaction>().SingleAsync();
            Assert.Equal(("client:race", 25m, SanctionPaymentStatus.Confirmed),
                (row.IdempotencyKey, row.ExceedAmount, row.PaymentStatus));
            Assert.Equal((seed.ExitGate, seed.ExitCashier), (row.PaymentGateId!.Value, row.PaymentCashierId!.Value));
            Assert.Single(db.Set<OvernightPenaltyCoverage>());
            Assert.Equal(ticket.BasePaymentConfirmedAtUtc, after.BasePaymentConfirmedAtUtc);
            Assert.Equal(25m, after.ExceedPrice);
        }
        else
        {
            Assert.Equal((25m, BasePaymentStatus.Paid, seed.ExitCashier, seed.ExitGate),
                (after.Price, after.BasePaymentStatus, after.BasePaymentCashierId!.Value, after.BasePaymentGateId!.Value));
            Assert.Equal(fixture.Clock.UtcNow, after.BasePaymentConfirmedAtUtc);
            Assert.Empty(db.Set<TicketExceedTransaction>());
        }
        var balance = await ReadBalanceAsync(cashier);
        Assert.Equal((1, 25m), (balance.TotalPaymentCount, balance.TotalOutstandingAmount));
    }

    [SqlBrokerFact]
    public async Task Pr15LostBaseResponseLprTimeoutLateAckAndArchivePreserveOnePayment()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        var ticket = await QuotedVisitorAsync(fixture, seed);
        using var camera = fixture.AnonymousClient();
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        using var simulator = new MqttFactory().CreateMqttClient();
        var frames = Channel.CreateUnbounded<MqttApplicationMessage>();
        await SubscribeToCommandsAsync(simulator, fixture.Port, frames.Writer);
        await fixture.Logs.WaitForAsync(s => s.Contains("Gate ACK subscription confirmed"));
        var denied = Reading(ticket.VehicleNumber!, Guid.NewGuid());
        Assert.Equal("BasePaymentRequired", (await CaptureAsync(camera, denied)).ReasonCode);
        var body = new VerifyBasePayment(ticket.Id, 25);
        var paidAt = fixture.Clock.UtcNow;
        // Drop the committed response before the simulated consumer can see its status.
        (await cashier.PostAsJsonAsync("/api/Ticket/CollectCashierV2", body)).Dispose();
        Assert.Null((await CaptureAsync(camera, denied)).Operation);
        var reading = Reading(ticket.VehicleNumber!, Guid.NewGuid());
        var initial = await CaptureAsync(camera, reading);
        Assert.Equal("BackendAccepted", initial.Disposition);
        var old = initial.Operation!;
        var oldFrame = await ReadFrameAsync(frames.Reader);
        AssertOpen(oldFrame, old, 54321);
        await fixture.WaitForStatusAsync(old.OperationId, GateOperationStatus.Published);
        await AssertReplayAsync(camera, reading, initial, "Published");
        async Task VerifyAsync(string source)
        {
            using var response = await cashier.PostAsJsonAsync(VerifyPath, body);
            var receipt = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<BasePaymentReceipt>();
            Assert.Equal(new BasePaymentReceipt(ticket.Id, "Confirmed", source, 25, seed.ExitCashier,
                seed.ExitGate, paidAt, "Exit"), receipt);
        }
        await VerifyAsync("Ticket");
        time.Advance(TimeSpan.FromSeconds(3)); // The ACK timeout is two seconds. Still within the five-second window.
        await fixture.WaitForStatusAsync(old.OperationId, GateOperationStatus.TimedOut);
        await AssertReplayAsync(camera, reading, initial, "TimedOut");
        await using var db = fixture.OpenDb();
        Assert.Single(db.Set<GateOperation>());
        Assert.False(frames.Reader.TryRead(out _));
        var freshReading = Reading(ticket.VehicleNumber!, Guid.NewGuid());
        var fresh = await CaptureAsync(camera, freshReading);
        AssertFresh(initial, fresh);
        var command = await ReadFrameAsync(frames.Reader);
        AssertOpen(command, fresh.Operation!, 54321);
        await fixture.WaitForStatusAsync(fresh.Operation!.OperationId, GateOperationStatus.Published);
        await PublishAckAsync(simulator, "ack/network/54321", MakeAck(oldFrame));
        await fixture.Logs.WaitForAsync(s => s.Contains($"Reason=LateAckForTerminalOperation, ControllerId=54321, CommandId={old.CommandId}"));
        var rows = await db.Set<GateOperation>().AsNoTracking().ToDictionaryAsync(x => x.Id);
        Assert.Equal(GateOperationStatus.TimedOut, rows[old.OperationId].Status);
        Assert.Equal(GateOperationStatus.Published, rows[fresh.Operation.OperationId].Status);
        Assert.Null(rows[fresh.Operation.OperationId].AckStatusCode);
        Assert.Empty(db.Set<TicketArchive>());
        await PublishAckAsync(simulator, "ack/network/54321", MakeAck(command));
        await fixture.WaitForStatusAsync(fresh.Operation.OperationId, GateOperationStatus.Completed);
        await VerifyAsync("Archive");
        await AssertReplayAsync(camera, reading, initial, "TimedOut");
        await AssertReplayAsync(camera, freshReading, fresh, "Completed");
        var archive = await db.Set<TicketArchive>().SingleAsync();
        Assert.Equal(fresh.Operation.OperationId, archive.ExitOperationId);
        Assert.Equal((ticket.Id, ticket.UniqueCode, ticket.StartDate), (archive.Id, archive.UniqueCode, archive.StartDate));
        Assert.Equal((1, 25m), ((await ReadBalanceAsync(cashier)).TotalPaymentCount, archive.Price));
        time.Advance(TimeSpan.FromDays(4));
        await fixture.RestartAsync();
        await WaitForAsync(fixture, context => context.LprCapturesArchive.CountAsync(), count => count == 3);
        using var restarted = fixture.AnonymousClient();
        await AssertReplayAsync(restarted, reading, initial, "TimedOut");
        await AssertReplayAsync(restarted, freshReading, fresh, "Completed");
        Assert.Equal(2, await db.Set<GateOperation>().CountAsync());
        Assert.Equal(3, await db.Set<LprCaptureReceipt>().CountAsync());
        Assert.Empty(db.Set<TicketExceedTransaction>());
        Assert.False(frames.Reader.TryRead(out _));
    }

    [SqlBrokerFact]
    public async Task Pr15HardwareAckAndArchiveRaceMixedSettlementWithoutRechargingOrRepublishing()
    {
        var barrier = new TicketLockBarrier();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), sqlProbe: barrier);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        var ticket = await QuotedVisitorAsync(fixture, seed);
        using var camera = fixture.AnonymousClient();
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.Supervisor);
        using var simulator = new MqttFactory().CreateMqttClient();
        var frames = Channel.CreateUnbounded<MqttApplicationMessage>();
        await SubscribeToCommandsAsync(simulator, fixture.Port, frames.Writer);
        await fixture.Logs.WaitForAsync(s => s.Contains("Gate ACK subscription confirmed"));
        (await cashier.PostAsJsonAsync("/api/Ticket/CollectCashierV2", new VerifyBasePayment(ticket.Id, 25))).EnsureSuccessStatusCode();
        var keys = new List<PaymentKey> { new("Base", ticket.Id) };
        foreach (var (id, amount) in new[] { (seed.OrdinaryId, 25m), (seed.CatalogSanctionId, 50m) })
        {
            var result = await fixture.PayAsync(Payment(seed, id, amount, id.ToString()) with { TicketId = ticket.Id }, seed);
            result.ThrowIfFailed();
            keys.Add(new("Sanction", result.Value.TicketExceedTransactionId));
        }
        var before = await ReadBalanceAsync(cashier);
        Assert.Equal((25m, 75m, 3), (before.BaseAmount, before.SanctionAmount, before.TotalPaymentCount));
        var request = new ConfirmParkingSettlement(Guid.NewGuid(), seed.ExitCashier, keys.ToArray(), 100m);
        const string path = "/api/Finance/settlements";
        var preview = await supervisor.PostAsJsonAsync(path + "/preview", request);
        Assert.True((await preview.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ParkingPreview>())!.Eligible);
        var reading = Reading(ticket.VehicleNumber!, Guid.NewGuid());
        var capture = await CaptureAsync(camera, reading);
        var op = capture.Operation!;
        var frame = await ReadFrameAsync(frames.Reader);
        AssertOpen(frame, op, 54321);
        await fixture.WaitForStatusAsync(op.OperationId, GateOperationStatus.Published);
        await using var db = fixture.OpenDb();
        barrier.Arm(ticket.Id);
        var confirmation = supervisor.PostAsJsonAsync(path, request);
        try
        {
            await barrier.Held.Task.WaitAsync(TimeSpan.FromSeconds(12));
            await PublishAckAsync(simulator, "ack/network/54321", MakeAck(frame));
            await barrier.Contending.Task.WaitAsync(TimeSpan.FromSeconds(12));
            await AssertReplayAsync(camera, reading, capture, "Acknowledged");
            Assert.Empty(db.Set<TicketArchive>());
            Assert.True(await db.Set<Ticket>().AnyAsync(x => x.Id == ticket.Id));
        }
        finally { barrier.Release.TrySetResult(); }
        using var committed = await confirmation;
        var receipt = await committed.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ParkingReceipt>();
        Assert.Equal((3, 100m, seed.ExitCashier, seed.ExitGate),
            (receipt!.TransactionCount, receipt.TotalAmount, receipt.EmployeeUserId, receipt.GateId));
        Assert.True(keys.ToHashSet().SetEquals(receipt.Items.Select(i => new PaymentKey(i.Category, i.SourceRecordId))));
        await fixture.WaitForStatusAsync(op.OperationId, GateOperationStatus.Completed);
        var archive = await db.Set<TicketArchive>().SingleAsync();
        Assert.Equal((ticket.Id, 25m, 75m, seed.ExitCashier, seed.ExitGate),
            (archive.Id, archive.Price, archive.ExceedPrice, archive.BasePaymentCashierId!.Value, archive.BasePaymentGateId!.Value));
        var fines = await db.Set<TicketExceedTransaction>().AsNoTracking().ToListAsync();
        Assert.Equal(2, fines.Count);
        Assert.All(fines, s =>
        {
            Assert.Equal(seed.ExitCashier, s.PaymentCashierId);
            Assert.Equal(seed.ExitGate, s.PaymentGateId);
            Assert.Contains(new PaymentKey("Sanction", s.Id), keys);
        });
        var replay = await supervisor.PostAsJsonAsync(path, request);
        Assert.Equal(receipt.SettlementId, (await replay.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ParkingReceipt>())!.SettlementId);
        Assert.Equal(HttpStatusCode.Conflict,
            (await supervisor.PostAsJsonAsync(path, request with { RequestId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(0, (await ReadBalanceAsync(cashier)).TotalPaymentCount);
        Assert.Single(db.Set<TicketCollectionTransaction>());
        Assert.Equal(3, await db.Set<TicketCollectionTransactionTicket>().CountAsync());
        Assert.Single(db.Set<GateOperation>());
        Assert.False(frames.Reader.TryRead(out _));
    }
}
