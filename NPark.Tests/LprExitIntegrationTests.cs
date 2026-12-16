using System.Net;
using System.Net.Http.Json;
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
    public async Task ExitV2LprRequiresBoundDeviceAndDurableCaptureBeforeAnyAuthorization()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = await fixture.DeviceAsync(seed.ExitGate);
        using var anonymous = new HttpClient { BaseAddress = device.BaseAddress };
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        using var disabled = await fixture.DeviceAsync(seed.ExitGate, "disabled", enabled: false);
        using var invalid = await fixture.DeviceAsync(seed.ExitGate, "invalid");
        invalid.DefaultRequestHeaders.Remove("X-Lpr-Key");
        invalid.DefaultRequestHeaders.Add("X-Lpr-Key", new string('x', 48));
        foreach (var client in new[] { anonymous, cashier, disabled, invalid })
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(LprPath, Reading())).StatusCode);
        using var wrongGate = await fixture.DeviceAsync(seed.EntryGate);
        using var wrongPark = await fixture.DeviceAsync(seed.ExitGate, "other", int.MaxValue);
        foreach (var client in new[] { wrongGate, wrongPark })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(LprPath, Reading())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await device.PostAsJsonAsync(LprPath, Reading() with { LprIp = "192.0.2.99" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await device.PostAsJsonAsync(LprPath, Reading(" -- "))).StatusCode);
        await using var db = fixture.OpenDb();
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

    [SqlBrokerFact]
    public async Task ExitV2LprNoCashierConcurrentReplayHardwareAckAndArchive()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time);
        var seed = await fixture.SeedAsync(true);
        await SetExitCameraAsync(fixture, seed.ExitGate);
        using var device = await fixture.DeviceAsync(seed.ExitGate);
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
        using var device = await fixture.DeviceAsync(seed.ExitGate);
        var original = await CaptureAsync(device, Reading());
        Assert.Equal("BackendAccepted", original.Disposition);
        await using var db = fixture.OpenDb();
        (await db.Set<ParkingGate>().FindAsync(seed.ExitGate))!.SetControlIp("54322");
        await db.SaveChangesAsync();
        var rejected = await fixture.SendAsync(new AdvanceGateOperation(original.Operation!.OperationId, GateTransition.Dispatch),
            seed.ExitGate, seed.ExitCashier, "ExitCashier");
        rejected.ThrowIfFailed();
        Assert.Equal(("Failed", "GateMappingChanged", true, true), (rejected.Value.Operation!.Status,
            rejected.Value.Operation.ReasonCode, rejected.Value.ControllerReleased, rejected.Value.TicketReleased));
        time.Advance(TimeSpan.FromMinutes(3));
        await fixture.RestartAsync();
        using var restored = await fixture.DeviceAsync(seed.ExitGate);
        var repeated = await CaptureAsync(restored, Reading());
        Assert.Equal(("DuplicateSuppressed", "GateFreshRequestRequired"), (repeated.Disposition, repeated.ReasonCode));
        Assert.Single(db.Set<GateOperation>());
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
        using var device = await fixture.DeviceAsync(seed.ExitGate);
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
        using var device = await fixture.DeviceAsync(seed.ExitGate);
        Assert.Equal("FrontendAccepted", (await CaptureAsync(device, Reading())).Disposition);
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
        using var camera = await fixture.DeviceAsync(seed.ExitGate);
        using var camera2 = await fixture.DeviceAsync(other.Id);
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
        using var restarted = await fixture.DeviceAsync(seed.ExitGate);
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
        using var device = await fixture.DeviceAsync(seed.ExitGate);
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
            var request = Reading(ticket.VehicleNumber!);
            var original = await CaptureAsync(device, request);
            Assert.Equal("BackendAccepted", original.Disposition);
            var operation = await db.Set<GateOperation>().SingleAsync(o => o.Id == original.Operation!.OperationId);
            operation.BeginDispatch(fixture.Clock.UtcNow);
            if (!unknown) operation.MarkPublished(fixture.Clock.UtcNow);
            operation.MarkUncertain(!unknown);
            await db.SaveChangesAsync();
            time.Advance(TimeSpan.FromSeconds(10));
            Assert.Equal("GateFreshRequestRequired", (await CaptureAsync(device, request)).ReasonCode);
            Assert.Null(operation.ReservedTicketId);
            Assert.Null(operation.ReservedControllerId);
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
        using var camera = await fixture.DeviceAsync(seed.ExitGate);
        await using var db = fixture.OpenDb();
        var park = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Enter,
            VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
        db.Add(park);
        await db.SaveChangesAsync();
        var foreign = ParkingGate.Create(8, GateType.Entrance, park.Id, controlIp: "54326");
        db.Add(foreign);
        await db.SaveChangesAsync();
        foreach (var (id, plate) in new[] { (foreign.Id, "test123"), (seed.EntryGate, "DUP"), (seed.EntryGate, "D U P") })
        {
            var ticket = Ticket.Create(seed.StartDate, 20, id, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
            ticket.SetVehicleNumber(plate);
            ticket.ConfirmEntry(fixture.Clock.UtcNow);
            ticket.ConfirmBasePayment(seed.EntryCashier, id, fixture.Clock.UtcNow);
            db.Add(ticket);
        }
        await db.SaveChangesAsync();
        Assert.Equal("AmbiguousTicket", (await CaptureAsync(camera, Reading("dup"))).ReasonCode);
        var rejected = await CaptureAsync(camera, Reading());
        Assert.Equal(("OvernightPenaltyRequired", seed.TicketId), (rejected.ReasonCode, rejected.TicketId!.Value));
        Assert.Empty(db.Set<TicketExceedTransaction>());
        Assert.Empty(db.Set<GateOperation>());
        var payment = await fixture.PayAsync(Payment(seed, seed.OrdinaryId, 25, "overnight-lpr"), seed);
        payment.ThrowIfFailed();
        Assert.Equal(fixture.Clock.BusinessDate, payment.Value.ValidExitDate);
        time.Advance(TimeSpan.FromSeconds(6));
        var accepted = await CaptureAsync(camera, Reading());
        Assert.Equal("BackendAccepted", accepted.Disposition);
        Assert.Equal(seed.TicketId, accepted.Operation!.TicketId);
        Assert.Single(db.Set<TicketExceedTransaction>());
        Assert.Single(db.Set<GateOperation>());
    }
}
