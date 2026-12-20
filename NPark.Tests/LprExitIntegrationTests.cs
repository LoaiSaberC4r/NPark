using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using MQTTnet;
using NPark.Application.Feature.LprSignalRManagement.Command.VehicleDetected;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const string LprPath = "/api/lpr-signalr/vehicle-detected";
    private const string ExitIp = "192.0.2.77";

    private static async Task SetExitCameraAsync(Fixture fixture, Guid gateId)
    {
        await using var db = fixture.OpenDb();
        var gate = await db.Set<ParkingGate>().SingleAsync(x => x.Id == gateId);
        db.Entry(gate).Property(x => x.LprIp).CurrentValue = ExitIp;
        await db.SaveChangesAsync();
    }

    private static LprVehicleDetectedCommand Reading(string plate = "t E ST 123", Guid? id = null) =>
        new() { LprIp = ExitIp, VehicleNumber = plate, ExternalCaptureId = id };

    private static async Task<LprVehicleDetectedCommandResponse> CaptureAsync(HttpClient device, LprVehicleDetectedCommand input)
    {
        using var response = await device.PostAsJsonAsync(LprPath, input);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<LprVehicleDetectedCommandResponse>())!;
    }

    [SqlFact]
    public async Task AnonymousLprAcceptsOriginalBodyAndLeavesUserOperationsProtected()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync(true);
        await using var db = fixture.OpenDb();
        var gate = (await db.Set<ParkingGate>().FindAsync(seed.EntryGate))!;
        db.Entry(gate).Property(x => x.LprIp).CurrentValue = "10.55.199.198";
        await db.SaveChangesAsync();
        using var anonymous = fixture.AnonymousClient();
        using var response = await anonymous.PostAsJsonAsync(LprPath, new { lprIp = "10.55.199.198", vehicleNumber = "ABC1234" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LprVehicleDetectedCommandResponse>();
        Assert.Equal((seed.EntryGate, "FrontendAccepted", "A B C 1234"), (body!.GateId, body.Disposition, body.VehicleNumber));
        Assert.Equal((seed.EntryGate, body.VehicleNumber), Assert.Single(fixture.Notifications.Lpr));
        var receipt = await db.Set<LprCaptureReceipt>().SingleAsync();
        Assert.Equal($"gate:{seed.EntryGate:N}", receipt.DeviceId);
        Assert.Null(receipt.ExternalId);
        Assert.Equal(seed.TicketId, (await db.Set<Ticket>().SingleAsync()).Id);
        Assert.Empty(db.Set<GateOperation>());
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(ExitPath, new { ticketId = seed.TicketId })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/Gate/{seed.EntryGate}/connection-info")).StatusCode);

        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        cashier.DefaultRequestHeaders.Add("X-Lpr-Device", "wrong-gate");
        cashier.DefaultRequestHeaders.Add("X-Lpr-Key", "obsolete");
        var input = Reading("ABC1234", Guid.NewGuid()) with { LprIp = gate.LprIp! };
        var captured = await CaptureAsync(cashier, input);
        Assert.Equal(seed.EntryGate, captured.GateId);
        var replay = await CaptureAsync(anonymous, input);
        Assert.Equal(("DuplicateSuppressed", captured.CaptureId), (replay.Disposition, replay.CaptureId));
        Assert.Equal(2, fixture.Notifications.Lpr.Count);
    }

    [SqlFact]
    public async Task AnonymousLprRequiresUniqueValidMappingAndDurableCaptureBeforeAuthorization()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = fixture.AnonymousClient();
        await using var db = fixture.OpenDb();
        async Task AssertDeniedAsync(string ip)
        {
            using var denied = await device.PostAsJsonAsync(LprPath, Reading() with { LprIp = ip });
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Contains("Lpr.Forbidden", await denied.Content.ReadAsStringAsync());
        }
        await AssertDeniedAsync("192.0.2.99");
        var entry = (await db.Set<ParkingGate>().FindAsync(seed.EntryGate))!;
        foreach (var ip in new[] { ExitIp, "invalid-address" })
        {
            db.Entry(entry).Property(x => x.LprIp).CurrentValue = ip;
            await db.SaveChangesAsync();
            await AssertDeniedAsync(ip);
        }
        using var invalid = await device.PostAsJsonAsync(LprPath, Reading(" -- "));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        Assert.Contains("Lpr.InvalidPlate", await invalid.Content.ReadAsStringAsync());
        Assert.Empty(fixture.Notifications.Lpr);
        Assert.Empty(db.Set<LprCaptureReceipt>());
        Assert.Empty(db.LprCaptures);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE LprCaptureReceipts ADD CONSTRAINT TestRejectReceipt CHECK (ControllerId = 0)");
        Assert.False((await device.PostAsJsonAsync(LprPath, Reading())).IsSuccessStatusCode);
        Assert.Empty(db.Set<GateOperation>());
        Assert.Empty(db.LprCaptures);
        Assert.Empty(db.Set<TicketExceedTransaction>());
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE LprCaptureReceipts DROP CONSTRAINT TestRejectReceipt");
        var gate = (await db.Set<ParkingGate>().FindAsync(seed.ExitGate))!;
        gate.SetControlIp("invalid");
        await db.SaveChangesAsync();
        Assert.Equal("Rejected", (await CaptureAsync(device, Reading())).Disposition);
        gate.SetControlIp("54320");
        await db.SaveChangesAsync();
        Assert.Equal("InvalidExitGate", (await CaptureAsync(device, Reading())).ReasonCode);
        Assert.Empty(db.Set<GateOperation>());
    }

    [SqlFact]
    public async Task AnonymousLprReplaysArchivedDeviceReceiptsAndRejectsConflictingHistory()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        await using var db = fixture.OpenDb();
        var parking = (await db.Set<ParkingSystemConfiguration>().SingleAsync()).Id;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes("TEST123")));
        // Only durable receipts remain. The old registrations and live captures are gone.
        LprCaptureReceipt Legacy(string device, Guid externalId, int parkingId)
        {
            var capture = new LprCapture(seed.ExitGate, 54321, ExitIp, "TEST 123", fixture.Clock.UtcNow.AddDays(-5));
            var receipt = new LprCaptureReceipt(capture, device, externalId, hash, parkingId, "Backend");
            receipt.Record("NotEligible", seed.TicketId, "BasePaymentRequired");
            return receipt;
        }
        var original = Legacy("retired-sender", Guid.NewGuid(), parking);
        var ambiguous = Guid.NewGuid();
        var moved = Guid.NewGuid();
        db.AddRange(original, Legacy("first", ambiguous, parking), Legacy("second", ambiguous, parking),
            Legacy("relocated", moved, parking + 1));
        await db.SaveChangesAsync();
        using var client = fixture.AnonymousClient();
        var reading = Reading(id: original.ExternalId);
        var replay = await CaptureAsync(client, reading);
        Assert.Equal(("DuplicateSuppressed", original.CaptureId, "BasePaymentRequired"),
            (replay.Disposition, replay.DuplicateOf, replay.ReasonCode));
        Assert.Null(replay.Operation);
        await db.Entry(original).ReloadAsync();
        Assert.Equal("retired-sender", original.DeviceId);
        Assert.NotNull(original.LastReplayAtUtc);
        foreach (var conflict in new[] { reading with { VehicleNumber = "OTHER" }, Reading(id: ambiguous), Reading(id: moved) })
        {
            using var response = await client.PostAsJsonAsync(LprPath, conflict);
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Contains("Lpr.CaptureConflict", await response.Content.ReadAsStringAsync());
        }
        Assert.Empty(fixture.Notifications.Lpr);
        Assert.Empty(db.LprCaptures);
        Assert.Empty(db.Set<GateOperation>());
        Assert.Equal(4, await db.Set<LprCaptureReceipt>().CountAsync());
    }

    [SqlBrokerFact]
    public async Task ExitV2LprNoCashierConcurrentReplayHardwareAckAndArchive()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = fixture.AnonymousClient();
        using var simulator = new MqttFactory().CreateMqttClient();
        var frames = Channel.CreateUnbounded<MqttApplicationMessage>();
        await SubscribeToCommandsAsync(simulator, fixture.Port, frames.Writer);
        await fixture.Logs.WaitForAsync(s => s.Contains("Gate ACK subscription confirmed"));
        var reading = Reading(id: Guid.NewGuid());
        var concurrent = await Task.WhenAll(CaptureAsync(device, reading), CaptureAsync(device, reading),
            CaptureAsync(device, Reading()), CaptureAsync(device, Reading()));
        var accepted = Assert.Single(concurrent, x => x.Disposition == "BackendAccepted");
        var operation = accepted.Operation!;
        Assert.Equal(("Lpr", accepted.CaptureId, seed.TicketId), (operation.Source, operation.CaptureId, operation.TicketId!.Value));
        Assert.All(concurrent, r => Assert.Equal(operation.OperationId, r.Operation!.OperationId));
        var frame = await ReadFrameAsync(frames.Reader);
        AssertOpen(frame, operation, 54321);
        await fixture.WaitForStatusAsync(operation.OperationId, GateOperationStatus.Published);
        await using var db = fixture.OpenDb();
        Assert.Null((await db.Set<GateOperation>().SingleAsync()).UserId);
        Assert.Empty(db.Set<TicketArchive>());
        Assert.Empty(db.Set<ParkingGate>().Where(g => g.IsOccupied == true));
        Assert.Equal(HttpStatusCode.Conflict, (await device.PostAsJsonAsync(LprPath, reading with { VehicleNumber = "OTHER" })).StatusCode);
        await PublishAckAsync(simulator, "ack/network/54321", MakeAck(frame));
        await fixture.WaitForStatusAsync(operation.OperationId, GateOperationStatus.Completed);
        Assert.Equal(seed.TicketId, (await db.Set<TicketArchive>().SingleAsync()).Id);
        var replay = await CaptureAsync(device, reading);
        Assert.Equal(("DuplicateSuppressed", "Completed"), (replay.Disposition, replay.Operation!.Status));
        Assert.Null(Assert.Single(fixture.Notifications.Exited).UserId);
        Assert.Empty(db.Set<TicketExceedTransaction>());
        Assert.Single(db.Set<GateOperation>());
        Assert.False(frames.Reader.TryRead(out _));
    }

    [SqlFact]
    public async Task ExitV2LprTerminalAttemptSurvivesRestartWindowAndControllerRemap()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = fixture.AnonymousClient();
        var originalReading = Reading(id: Guid.NewGuid());
        var original = await CaptureAsync(device, originalReading);
        Assert.Equal("BackendAccepted", original.Disposition);
        await AssertReplayAsync(device, originalReading, original, "Pending");
        await using var db = fixture.OpenDb();
        (await db.Set<ParkingGate>().FindAsync(seed.ExitGate))!.SetControlIp("54322");
        await db.SaveChangesAsync();
        var rejected = await fixture.SendAsync(new AdvanceGateOperation(original.Operation!.OperationId, GateTransition.Dispatch),
            seed.ExitGate, seed.ExitCashier, "ExitCashier");
        rejected.ThrowIfFailed();
        Assert.Equal(("Failed", "GateMappingChanged", true, true), (rejected.Value.Operation!.Status,
            rejected.Value.Operation.ReasonCode, rejected.Value.ControllerReleased, rejected.Value.TicketReleased));
        var remapped = await CaptureAsync(device, Reading());
        AssertFresh(original, remapped);
        Assert.Equal(54322, remapped.Operation!.ControllerId);
        var next = await db.Set<GateOperation>().SingleAsync(o => o.Id == remapped.Operation.OperationId);
        next.MarkDispatchExpired();
        await db.SaveChangesAsync();
        time.Advance(TimeSpan.FromMinutes(3));
        await fixture.RestartAsync();
        using var restored = fixture.AnonymousClient();
        await AssertReplayAsync(restored, originalReading, original, "Failed");
        Assert.Equal(2, await db.Set<GateOperation>().CountAsync());
        var retry = await fixture.SendAsync(new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() },
            seed.ExitGate, seed.ExitCashier, "ExitCashier");
        retry.ThrowIfFailed();
        Assert.Equal(54322, retry.Value.ControllerId);
        Assert.NotEqual(original.Operation.CommandId, retry.Value.CommandId);
        Assert.Equal("Human", retry.Value.Source);
        Assert.True((await db.Set<Ticket>().SingleAsync()).IsCashierCollected);
    }

    [SqlFact]
    public async Task ExitV2LprIneligibleAndExactPlateOnlyCapturesNeverCollectOrRenew()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync();
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = fixture.AnonymousClient();
        await using var db = fixture.OpenDb();
        var unpaid = Ticket.Create(seed.StartDate, 0, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Exit);
        unpaid.SetVehicleNumber("UNPAID");
        unpaid.ConfirmEntry(fixture.Clock.UtcNow);
        var subscriber = Ticket.Create(seed.StartDate, 0, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
        subscriber.SetSubscriber("old", "DUE", "12345678");
        subscriber.ConfirmEntry(fixture.Clock.UtcNow);
        subscriber.AddExceedPrice(20);
        var pending = Ticket.Create(seed.StartDate, 10, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
        pending.SetVehicleNumber("WAIT");
        db.AddRange(unpaid, subscriber, pending);
        await db.SaveChangesAsync();
        foreach (var (plate, reason) in new[] { ("UNPAID", "BasePaymentRequired"), ("WAIT", "EntryNotConfirmed"),
            ("DUE", "SanctionPaymentRequired"), ("TEST123", "OvernightPenaltyRequired"), ("12345678", "TicketNotFound"),
            (await fixture.GetTicketQrAsync(seed.TicketId), "TicketNotFound") })
        {
            var result = await CaptureAsync(device, Reading(plate));
            Assert.Equal(("NotEligible", reason), (result.Disposition, result.ReasonCode));
            Assert.Null(result.Operation);
        }
        Assert.Empty(db.Set<GateOperation>());
        Assert.Empty(db.Set<TicketExceedTransaction>());
        Assert.Equal(DateOnly.FromDateTime(seed.StartDate), (await db.Set<Ticket>().FindAsync(seed.TicketId))!.ValidExitDate);
    }

    [SqlFact]
    public async Task ExitV2LprFrontendPreservesManualExitAndReportsEffectiveMode()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, entranceSettings: SoftwareExitSettings());
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = fixture.AnonymousClient();
        var reading = Reading(id: Guid.NewGuid());
        var first = await CaptureAsync(device, reading);
        Assert.Equal("FrontendAccepted", first.Disposition);
        var replay = await CaptureAsync(device, reading);
        Assert.Equal(("DuplicateSuppressed", first.CaptureId), (replay.Disposition, replay.CaptureId));
        Assert.Single(fixture.Notifications.Lpr);
        var fresh = await CaptureAsync(device, Reading(id: Guid.NewGuid()));
        Assert.Equal("FrontendAccepted", fresh.Disposition);
        Assert.NotEqual(first.CaptureId, fresh.CaptureId);
        Assert.Equal(2, fixture.Notifications.Lpr.Count);
        await using var db = fixture.OpenDb();
        Assert.Empty(db.Set<GateOperation>());
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        var info = await cashier.GetStringAsync($"/api/Gate/{seed.ExitGate}/connection-info");
        Assert.Contains("\"lprAutomationMode\":\"Frontend\"", info);
        var result = await cashier.PostAsJsonAsync(ExitPath, new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() });
        Assert.Equal("Software", (await result.Content.ReadFromJsonAsync<GateOperationResponse>())!.CompletionMode);
    }

    [SqlFact]
    public async Task ExitV2LprManualAndQrAcrossGatesShareOneReservationAndRecovery()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        await using var setup = fixture.OpenDb();
        var other = ParkingGate.Create(3, GateType.Exit, (await setup.Set<ParkingSystemConfiguration>().SingleAsync()).Id,
            lprIp: "192.0.2.88", controlIp: "54322");
        setup.Add(other);
        await setup.SaveChangesAsync();
        using var camera = fixture.AnonymousClient();
        using var camera2 = fixture.AnonymousClient();
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        var qr = await fixture.GetTicketQrAsync(seed.TicketId);
        var manual = cashier.PostAsJsonAsync(ExitPath, new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() });
        var first = camera.PostAsJsonAsync(LprPath, Reading());
        var second = camera2.PostAsJsonAsync(LprPath, Reading() with { LprIp = "192.0.2.88" });
        var packet = fixture.SendAsync(new NPark.Application.Feature.MqttNetworkManagement.ProcessMqttExitPacket.ProcessMqttExitPacketCommand
            { DeviceId = "54321", PayloadBytes = System.Text.Encoding.ASCII.GetBytes(qr) }, seed.ExitGate, seed.ExitCashier, "ExitCashier");
        await Task.WhenAll(manual, first, second, packet);
        foreach (var result in new[] { await first, await second })
        {
            Assert.True(result.IsSuccessStatusCode, await result.Content.ReadAsStringAsync());
            var body = await result.Content.ReadFromJsonAsync<LprVehicleDetectedCommandResponse>();
            if (body!.Operation != null) Assert.Equal(body.GateId, body.Operation.GateId);
        }
        Assert.Contains((await manual).StatusCode, new[] { HttpStatusCode.Accepted, HttpStatusCode.Conflict });
        var row = await setup.Set<GateOperation>().SingleAsync();
        Assert.Equal(seed.TicketId, row.ReservedTicketId);
        Assert.Equal(2, await setup.Set<LprCaptureReceipt>().CountAsync());
        await fixture.RestartAsync();
        using var restarted = fixture.AnonymousClient();
        time.Advance(TimeSpan.FromSeconds(6));
        var repeat = await CaptureAsync(restarted, Reading());
        if (row.GateId == seed.ExitGate) Assert.Equal(row.Id, repeat.Operation!.OperationId);
        else Assert.Null(repeat.Operation);
        Assert.Single(setup.Set<GateOperation>());
    }

    [SqlFact]
    public async Task ExitV2LprTimeoutUnknownAndNewTicketAreIndependent()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = fixture.AnonymousClient();
        await using var db = fixture.OpenDb();
        foreach (var unknown in new[] { true, false })
        {
            var ticket = Ticket.Create(fixture.Clock.LocalNow, 0, seed.EntryGate, seed.EntryCashier,
                fixture.Clock.BusinessDate, PriceType.Exit);
            if (unknown) ticket.SetSubscriber("former", "MEMBER", "001100");
            else
            {
                ticket.SetVehicleNumber("PAY");
                ticket.SetPrice(25);
                ticket.ConfirmBasePayment(seed.ExitCashier, seed.ExitGate, fixture.Clock.UtcNow);
            }
            ticket.ConfirmEntry(fixture.Clock.UtcNow);
            db.Add(ticket);
            await db.SaveChangesAsync();
            var request = Reading(ticket.VehicleNumber!, Guid.NewGuid());
            var original = await CaptureAsync(device, request);
            Assert.Equal("BackendAccepted", original.Disposition);
            var operation = await db.Set<GateOperation>().SingleAsync(o => o.Id == original.Operation!.OperationId);
            operation.BeginDispatch(fixture.Clock.UtcNow);
            if (!unknown) operation.MarkPublished(fixture.Clock.UtcNow);
            operation.MarkUncertain(!unknown);
            await db.SaveChangesAsync();
            Assert.Null(operation.ReservedTicketId);
            Assert.Null(operation.ReservedControllerId);
            var terminal = unknown ? "Unknown" : "TimedOut";
            await AssertReplayAsync(device, request, original, terminal);
            var retry = await CaptureAsync(device, Reading(ticket.VehicleNumber!));
            AssertFresh(original, retry);
            await AssertReplayAsync(device, request, original, terminal);
            var current = await db.Set<GateOperation>().SingleAsync(o => o.Id == retry.Operation!.OperationId);
            current.MarkDispatchExpired();
            await db.SaveChangesAsync();
            await db.Entry(operation).ReloadAsync();
            Assert.Equal(terminal, operation.Status.ToString());
            await db.Entry(ticket).ReloadAsync();
            Assert.Equal(unknown ? 0m : 25m, ticket.Price);
            Assert.True(ticket.IsCashierCollected);
        }
        var first = await CaptureAsync(device, Reading());
        Assert.Equal("BackendAccepted", first.Disposition);
        var old = await db.Set<GateOperation>().SingleAsync(x => x.Id == first.Operation!.OperationId);
        old.BeginDispatch(fixture.Clock.UtcNow);
        old.Acknowledge(0, fixture.Clock.UtcNow);
        await db.SaveChangesAsync();
        (await fixture.SendAsync(new AdvanceGateOperation(old.Id, GateTransition.Complete),
            seed.ExitGate, seed.ExitCashier, "ExitCashier")).ThrowIfFailed();
        var next = Ticket.Create(fixture.Clock.LocalNow, 0, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
        next.SetSubscriber("new", "TEST123", "002200");
        next.ConfirmEntry(fixture.Clock.UtcNow);
        db.Add(next);
        await db.SaveChangesAsync();
        var fresh = await CaptureAsync(device, Reading());
        Assert.Equal(("BackendAccepted", next.Id), (fresh.Disposition, fresh.TicketId!.Value));
        Assert.NotEqual(old.Id, fresh.Operation!.OperationId);
    }

    [SqlFact]
    public async Task ExitV2LprRequiresOneLocalPlateAndAnIndependentlyPaidOvernightRenewal()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync();
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var camera = fixture.AnonymousClient();
        await using var db = fixture.OpenDb();
        var park = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Enter,
            VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
        db.Add(park);
        await db.SaveChangesAsync();
        var foreign = ParkingGate.Create(8, GateType.Entrance, park.Id, controlIp: "54326");
        db.Add(foreign);
        await db.SaveChangesAsync();
        foreach (var (id, plate) in new[] { (foreign.Id, "test123"), (foreign.Id, "FOREIGN"),
            (seed.EntryGate, "DUP"), (seed.EntryGate, "D U P") })
        {
            var ticket = Ticket.Create(seed.StartDate, 20, id, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
            ticket.SetVehicleNumber(plate);
            ticket.ConfirmEntry(fixture.Clock.UtcNow);
            ticket.ConfirmBasePayment(seed.EntryCashier, id, fixture.Clock.UtcNow);
            db.Add(ticket);
        }
        await db.SaveChangesAsync();
        Assert.Equal("TicketNotFound", (await CaptureAsync(camera, Reading("FOREIGN"))).ReasonCode);
        Assert.Equal("AmbiguousTicket", (await CaptureAsync(camera, Reading("dup"))).ReasonCode);
        var overnight = Reading(id: Guid.NewGuid());
        var rejected = await CaptureAsync(camera, overnight);
        Assert.Equal(("OvernightPenaltyRequired", seed.TicketId), (rejected.ReasonCode, rejected.TicketId!.Value));
        Assert.Empty(db.Set<TicketExceedTransaction>());
        Assert.Empty(db.Set<GateOperation>());
        var payment = await fixture.PayAsync(Payment(seed, seed.OrdinaryId, 25, "overnight-lpr"), seed);
        payment.ThrowIfFailed();
        Assert.Equal(fixture.Clock.BusinessDate, payment.Value.ValidExitDate);
        var same = await CaptureAsync(camera, overnight);
        Assert.Equal(("DuplicateSuppressed", "OvernightPenaltyRequired"), (same.Disposition, same.ReasonCode));
        Assert.Null(same.Operation);
        var accepted = await CaptureAsync(camera, Reading(id: Guid.NewGuid()));
        Assert.Equal("BackendAccepted", accepted.Disposition);
        Assert.Equal(seed.TicketId, accepted.Operation!.TicketId);
        Assert.Single(db.Set<TicketExceedTransaction>());
        Assert.Single(db.Set<GateOperation>());
    }

    private static void AssertFresh(LprVehicleDetectedCommandResponse previous, LprVehicleDetectedCommandResponse current)
    {
        Assert.Equal("BackendAccepted", current.Disposition);
        Assert.NotNull(current.Operation);
        Assert.Equal(previous.TicketId, current.TicketId);
        Assert.Equal(current.CaptureId, current.Operation.OperationId);
        Assert.NotEqual(previous.Operation!.OperationId, current.Operation.OperationId);
        Assert.NotEqual(previous.Operation.CommandId, current.Operation.CommandId);
        Assert.Equal("Lpr", current.Operation.Source);
    }

    private static async Task AssertReplayAsync(HttpClient camera, LprVehicleDetectedCommand reading,
        LprVehicleDetectedCommandResponse original, string status)
    {
        var replay = await CaptureAsync(camera, reading);
        Assert.Equal("DuplicateSuppressed", replay.Disposition);
        Assert.Equal(original.CaptureId, replay.CaptureId);
        Assert.Equal(original.CaptureId, replay.DuplicateOf);
        Assert.Equal(original.Operation!.OperationId, replay.Operation!.OperationId);
        Assert.Equal(original.Operation.CommandId, replay.Operation.CommandId);
        Assert.Equal(status, replay.Operation.Status);
    }

    [SqlFact]
    public async Task Pr15LprFailureBusyAndRejectionAllowFreshReadingsWithUnchangedHistory()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var camera = fixture.AnonymousClient();
        await using var db = fixture.OpenDb();
        var reading = Reading(id: Guid.NewGuid());
        var current = await CaptureAsync(camera, reading);
        foreach (var code in new byte[] { 1, 2, 3, 0 })
        {
            var op = await db.Set<GateOperation>().SingleAsync(o => o.Id == current.Operation!.OperationId);
            await AssertReplayAsync(camera, reading, current, "Pending");
            op.BeginDispatch(fixture.Clock.UtcNow);
            op.MarkPublished(fixture.Clock.UtcNow);
            await db.SaveChangesAsync();
            await AssertReplayAsync(camera, reading, current, "Published");
            var observed = await CaptureAsync(camera, Reading());
            Assert.Equal(("OperationReused", op.Id), (observed.Disposition, observed.Operation!.OperationId));
            Assert.True(op.Acknowledge(code, fixture.Clock.UtcNow));
            await db.SaveChangesAsync();
            Assert.Null(op.ReservedControllerId);
            if (code == 0)
            {
                Assert.Equal(seed.TicketId, op.ReservedTicketId);
                await AssertReplayAsync(camera, reading, current, "Acknowledged");
                var waiting = await CaptureAsync(camera, Reading(id: Guid.NewGuid()));
                Assert.Equal(("OperationReused", op.Id), (waiting.Disposition, waiting.Operation!.OperationId));
                (await fixture.SendAsync(new AdvanceGateOperation(op.Id, GateTransition.Complete),
                    seed.ExitGate, seed.Supervisor, "Supervisor")).ThrowIfFailed();
                await AssertReplayAsync(camera, reading, current, "Completed");
                Assert.Equal("TicketNotFound", (await CaptureAsync(camera, Reading())).ReasonCode);
                break;
            }
            Assert.Null(op.ReservedTicketId);
            var error = code == 1 ? "GateExecutionFailed" : code == 2 ? "GateBusy" : "GateRejected";
            Assert.Equal(error, op.ErrorCode);
            await AssertReplayAsync(camera, reading, current, "Failed");
            var version = op.RowVersion.ToArray();
            var nextReading = Reading(id: Guid.NewGuid());
            var fresh = await CaptureAsync(camera, nextReading);
            AssertFresh(current, fresh);
            await AssertReplayAsync(camera, reading, current, "Failed");
            await db.Entry(op).ReloadAsync();
            Assert.Equal(version, op.RowVersion);
            Assert.Equal(GateOperationStatus.Failed, op.Status);
            current = fresh;
            reading = nextReading;
        }
        Assert.Equal(4, await db.Set<GateOperation>().CountAsync());
        var archive = await db.Set<TicketArchive>().SingleAsync();
        Assert.Equal((seed.TicketId, seed.StartDate, seed.UniqueCode), (archive.Id, archive.StartDate, archive.UniqueCode));
        Assert.Equal((20m, seed.EntryCashier, seed.EntryGate),
            (archive.Price, archive.BasePaymentCashierId!.Value, archive.BasePaymentGateId!.Value));
        Assert.Empty(db.Set<TicketExceedTransaction>());
    }

    [SqlFact]
    public async Task Pr15LprCompetingGatesAfterFailureOnlyReserveOneNewCommand()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        await using var db = fixture.OpenDb();
        var other = ParkingGate.Create(3, GateType.Exit, (await db.Set<ParkingSystemConfiguration>().SingleAsync()).Id,
            lprIp: "192.0.2.88", controlIp: "54322");
        db.Add(other);
        await db.SaveChangesAsync();
        using var first = fixture.AnonymousClient();
        using var second = fixture.AnonymousClient();
        var original = await CaptureAsync(first, Reading());
        var old = await db.Set<GateOperation>().SingleAsync();
        old.BeginDispatch(fixture.Clock.UtcNow);
        old.Acknowledge(1, fixture.Clock.UtcNow);
        await db.SaveChangesAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => i % 2 == 0
            ? CaptureAsync(first, Reading(id: Guid.NewGuid()))
            : CaptureAsync(second, Reading(id: Guid.NewGuid()) with { LprIp = "192.0.2.88" })));
        var winner = Assert.Single(results, r => r.Disposition == "BackendAccepted");
        AssertFresh(original, winner);
        foreach (var result in results.Where(x => x != winner))
        {
            if (result.GateId == winner.GateId)
                Assert.Equal(("OperationReused", winner.Operation!.OperationId), (result.Disposition, result.Operation!.OperationId));
            else
            {
                Assert.Null(result.Operation);
                Assert.Equal(("NotEligible", "GateOperationPending"), (result.Disposition, result.ReasonCode));
            }
        }
        Assert.Equal(2, await db.Set<GateOperation>().CountAsync());
        var active = await db.Set<GateOperation>().SingleAsync(x => x.ReservedTicketId == seed.TicketId);
        Assert.Equal(winner.Operation!.OperationId, active.Id);
        Assert.Equal(1, await db.Set<GateOperation>().CountAsync(x => x.ReservedControllerId != null));
        active.MarkDispatchExpired();
        await db.SaveChangesAsync();
        AssertFresh(winner, await CaptureAsync(first, Reading()));
        await db.Entry(old).ReloadAsync();
        Assert.Equal(GateOperationStatus.Failed, old.Status);
    }

    [SqlFact]
    public async Task Pr15FreshReadingRecognizesIndependentConfirmationOfRecordedSanction()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = fixture.AnonymousClient();
        await using var db = fixture.OpenDb();
        var ticket = await db.Set<Ticket>().SingleAsync();
        var sanction = await db.Set<Sanction>().SingleAsync(s => s.Id == seed.OrdinaryId);
        // Model a pre-existing outstanding amount. The public Create endpoint adds a
        // new charge as well as a payment, so it cannot settle this fixture's old debt.
        ticket.AddExceedPrice(sanction.Amount);
        await db.SaveChangesAsync();
        var first = Reading(id: Guid.NewGuid());
        var denied = await CaptureAsync(device, first);
        Assert.Equal("SanctionPaymentRequired", denied.ReasonCode);
        Assert.Empty(db.Set<GateOperation>());
        Assert.Empty(db.Set<TicketExceedTransaction>());

        var payment = TicketExceedTransaction.Create(ticket, 0, sanction.Amount, seed.ExitGate, seed.ExitCashier,
            [sanction], fixture.Clock.UtcNow, fixture.Clock.LocalNow, "client:recorded", SanctionClassification.Ordinary,
            null, null, "[]", ticket.ValidExitDate);
        db.Add(payment);
        await db.SaveChangesAsync();
        Assert.Null((await CaptureAsync(device, first)).Operation);
        var eligible = await CaptureAsync(device, Reading());
        Assert.Equal("BackendAccepted", eligible.Disposition);
        Assert.Equal(ticket.Id, eligible.Operation!.TicketId);
        var confirmed = await db.Set<TicketExceedTransaction>().AsNoTracking().SingleAsync();
        Assert.Equal((payment.Id, 25m, seed.ExitCashier, seed.ExitGate),
            (confirmed.Id, confirmed.ExceedAmount, confirmed.PaymentCashierId!.Value, confirmed.PaymentGateId!.Value));
        Assert.Equal(fixture.Clock.BusinessDate, (await db.Set<Ticket>().AsNoTracking().SingleAsync()).ValidExitDate);
        Assert.Single(db.Set<GateOperation>());
    }

    [SqlFact]
    public async Task Pr15FailedLprDoesNotLockOutQrOrLegacyExitAndKeyedReplayStaysTerminal()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = fixture.AnonymousClient();
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        await using var db = fixture.OpenDb();
        async Task FailAsync(Guid id, string source)
        {
            var operation = await db.Set<GateOperation>().SingleAsync(o => o.Id == id);
            Assert.Equal(source, operation.Source);
            operation.BeginDispatch(fixture.Clock.UtcNow);
            operation.Acknowledge(1, fixture.Clock.UtcNow);
            await db.SaveChangesAsync();
        }
        var original = await CaptureAsync(device, Reading());
        await FailAsync(original.Operation!.OperationId, "Lpr");
        var qr = await fixture.GetTicketQrAsync(seed.TicketId);
        var packet = await fixture.SendAsync(new NPark.Application.Feature.MqttNetworkManagement.ProcessMqttExitPacket.ProcessMqttExitPacketCommand
            { DeviceId = "54321", PayloadBytes = System.Text.Encoding.ASCII.GetBytes(qr) }, seed.ExitGate, seed.ExitCashier, "ExitCashier");
        packet.ThrowIfFailed();
        Assert.Equal("Pending", packet.Value.OperationStatus);
        await FailAsync(packet.Value.OperationId!.Value, "MqttQr");
        var legacy = await RequestExitAsync(cashier, new ExitTicketCommand { TicketId = seed.TicketId });
        await FailAsync(legacy.OperationId, "Human");
        var request = new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() };
        var keyed = await RequestExitAsync(cashier, request);
        await FailAsync(keyed.OperationId, "Human");
        var next = await CaptureAsync(device, Reading());
        AssertFresh(original, next);
        var replay = await cashier.PostAsJsonAsync(ExitPath, request);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        var previous = await replay.Content.ReadFromJsonAsync<GateOperationResponse>();
        Assert.Equal((keyed.OperationId, keyed.CommandId, "Failed"), (previous!.OperationId, previous.CommandId, previous.Status));
        Assert.Equal(5, await db.Set<GateOperation>().CountAsync());
        Assert.Equal(next.Operation!.OperationId, (await db.Set<GateOperation>().SingleAsync(o => o.ReservedTicketId != null)).Id);
    }

    [SqlFact]
    public async Task Pr15FrontendNewCaptureCanPromptFreshKeyedActionAfterFailure()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120,
            entranceSettings: new() { ["LprExit:AutomationMode"] = "Frontend" });
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = fixture.AnonymousClient();
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        var reading = Reading(id: Guid.NewGuid());
        var initial = await CaptureAsync(device, reading);
        Assert.Equal("FrontendAccepted", initial.Disposition);
        var original = await RequestExitAsync(cashier, new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() });
        await using var db = fixture.OpenDb();
        var failed = await db.Set<GateOperation>().SingleAsync();
        failed.MarkDispatchExpired();
        await db.SaveChangesAsync();
        Assert.Equal("DuplicateSuppressed", (await CaptureAsync(device, reading)).Disposition);
        Assert.Single(fixture.Notifications.Lpr);
        var fresh = await CaptureAsync(device, Reading());
        Assert.Equal("FrontendAccepted", fresh.Disposition);
        Assert.NotEqual(initial.CaptureId, fresh.CaptureId);
        Assert.Equal(2, fixture.Notifications.Lpr.Count);
        Assert.Single(db.Set<GateOperation>());
        var next = await RequestExitAsync(cashier, new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() });
        Assert.NotEqual(original.CommandId, next.CommandId);
        Assert.Equal("Human", next.Source);
    }
}
