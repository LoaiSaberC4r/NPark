using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;
using NPark.Application.Feature.LprSignalRManagement.Command.VehicleDetected;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using NPark.Infrastructure;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const ushort EntranceController = 54320;
    private const string EntranceCamera = "127.0.0.1";
    private const string ExitCamera = "127.0.0.22";

    [SqlBrokerFact]
    public async Task VehicleNumberDisplayAndLegacyCaptureDedupPreserveSubscriberLockAndAckIssuance()
    {
        const ushort secondController = 54322;
        const string secondCamera = "127.0.0.23";
        var time = EntranceTime();
        var settings = EntranceSettings();
        settings["SubscriberButtonLock:SupportedControllerIds:1"] = secondController.ToString();
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: settings);
        var seed = await fixture.SeedAsync(sameDay: true);
        await ConfigureEntranceAsync(fixture, seed);
        await using (var db = fixture.OpenDb())
        {
            var price = PricingScheme.CreateSubscription("Test membership", DurationType.Days, null, null, 80, 30, null);
            db.Add(price);
            await db.SaveChangesAsync();
            db.AddRange(
                ParkingMemberships.Create("Valid test member", "100", "100", "SUB 101", "11223344", price,
                    fixture.Clock.LocalNow.AddDays(-1), fixture.Clock.LocalNow.AddDays(1)),
                ParkingMemberships.Create("Expired test member", "200", "200", "OLD 101", "88776655", price,
                    fixture.Clock.LocalNow.AddDays(-2), fixture.Clock.LocalNow));
            var exit = await db.Set<ParkingGate>().SingleAsync(x => x.Id == seed.ExitGate);
            db.Entry(exit).Property(x => x.LprIp).CurrentValue = ExitCamera;
            exit.SetControlIp("legacy-address");
            await db.SaveChangesAsync();
        }

        using var simulator = new MqttFactory().CreateMqttClient();
        var commands = Channel.CreateUnbounded<MqttApplicationMessage>();
        await SubscribeToCommandsAsync(simulator, fixture.Port, commands.Writer);
        await fixture.Logs.WaitForAsync(log => log.Contains("Gate ACK subscription confirmed"));
        using var cashier = await fixture.DeviceAsync(seed.EntryGate);
        using var human = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        using var forbidden = await human.PostAsJsonAsync("/api/Gate/open",
            new { controllerId = EntranceController.ToString(), operationType = "LockCardButton" });
        Assert.False(forbidden.IsSuccessStatusCode);

        Guid otherGate = Guid.Empty;
        var visitor = await DetectWithDisplayAsync(EntranceCamera, "أبج 123");
        Assert.Equal("أ ب ج 123", visitor.VehicleNumber);
        await DetectAsync(cashier, EntranceCamera, "OLD 101");
        using var exitCamera = await fixture.DeviceAsync(seed.ExitGate);
        await DetectAsync(exitCamera, ExitCamera, "SUB 101");
        Assert.Equal("S U B 101", (await DetectWithDisplayAsync(EntranceCamera, "S-UB101")).VehicleNumber);
        Assert.Equal(4, fixture.Notifications.Lpr.Count);
        Assert.False(commands.Reader.TryRead(out _));

        const string raw = " sub\t\u00A0101 ";
        var detection = DetectWithDisplayAsync(EntranceCamera, raw);
        var lockFrame = await ReadFrameAsync(commands.Reader);
        var duplicate = DetectWithDisplayAsync(EntranceCamera, "SU B101");
        Assert.Equal($"sub/network/{EntranceController}", lockFrame.Topic);
        var lockCommand = BinaryPrimitives.ReadUInt64BigEndian(lockFrame.PayloadSegment.AsSpan()[3..11]);
        Assert.Equal(GatePacketCodec.EncodeLock(EntranceController, lockCommand), lockFrame.PayloadSegment.ToArray());
        Assert.Equal(4, fixture.Notifications.Lpr.Count);
        await WaitForAsync(fixture, db => db.LprCaptures.CountAsync(), count => count == 6);
        await using (var db = fixture.OpenDb())
        {
            var capture = await db.LprCaptures.SingleAsync(x => x.GateId == seed.ExitGate);
            Assert.Null(capture.ControllerId);
            var gateOperation = await db.Set<GateOperation>().SingleAsync();
            Assert.Equal(GateOperationType.LockCardButton, gateOperation.Type);
            Assert.Null(gateOperation.TicketIdSnapshot);
            Assert.Equal(1, await db.Set<Ticket>().CountAsync());
        }
        var lockOperation = await WaitForAsync(fixture, db => db.Set<GateOperation>().FirstOrDefaultAsync(),
            operation => operation?.Status == GateOperationStatus.Published);
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(lockFrame));
        var responses = await Task.WhenAll(detection, duplicate);
        Assert.Equal("s u b 101", responses[0].VehicleNumber);
        Assert.Equal("S U B 101", responses[1].VehicleNumber);
        Assert.Contains((seed.EntryGate, visitor.VehicleNumber), fixture.Notifications.Lpr);
        Assert.All(responses, result => Assert.Contains((seed.EntryGate, result.VehicleNumber), fixture.Notifications.Lpr));
        Assert.Equal(6, fixture.Notifications.Lpr.Count);
        await fixture.WaitForStatusAsync(lockOperation!.Id, GateOperationStatus.Completed);
        await using (var db = fixture.OpenDb())
        {
            var capture = (await db.LprCaptures.FindAsync(lockOperation.Id))!;
            Assert.Equal(raw, capture.VehicleNumber);
            Assert.Equal("SUB101", capture.NormalizedVehicleNumber);
            db.Entry(capture).Property(x => x.NormalizedVehicleNumber).CurrentValue = raw.Trim().Replace(" ", "").ToUpperInvariant();
            await db.SaveChangesAsync();
        }
        await DetectAsync(cashier, EntranceCamera, "SUB101");
        Assert.False(commands.Reader.TryRead(out _));

        await using (var db = fixture.OpenDb())
        {
            var original = (await db.Set<ParkingGate>().FindAsync(seed.EntryGate))!;
            original.SetControlIp(secondController.ToString());
            await db.SaveChangesAsync();
            var gate = ParkingGate.Create(3, GateType.Entrance, original.ParkingSystemConfigurationId,
                controlIp: EntranceController.ToString());
            db.Add(gate);
            db.Entry(gate).Property(x => x.LprIp).CurrentValue = secondCamera;
            await db.SaveChangesAsync();
            otherGate = gate.Id;
        }
        await AssertIndependentLockAsync(EntranceCamera, seed.EntryGate, secondController);
        await AssertIndependentLockAsync(secondCamera, otherGate, EntranceController);
        await using (var db = fixture.OpenDb())
        {
            (await db.Set<ParkingGate>().FindAsync(otherGate))!.SetControlIp("54323");
            await db.SaveChangesAsync();
            (await db.Set<ParkingGate>().FindAsync(seed.EntryGate))!.SetControlIp(EntranceController.ToString());
            await db.SaveChangesAsync();
        }

        var ticket = await fixture.SendAsync(new AddTicketCommand
            { ClientRequestId = Guid.NewGuid(), IsSubscriber = true, VehicleNumber = "SUB101", CardNumber = "11223344" },
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        ticket.ThrowIfFailed();
        var authorized = ticket.Value;
        var openFrame = await ReadFrameAsync(commands.Reader);
        Assert.Equal(GatePacketCodec.EncodeOpen(EntranceController, ulong.Parse(authorized.CommandId)), openFrame.PayloadSegment.ToArray());
        Assert.NotEqual(lockCommand.ToString(), authorized.CommandId);
        await fixture.WaitForStatusAsync(authorized.OperationId, GateOperationStatus.Published);
        var lateLockAck = MakeAck(lockFrame);
        lateLockAck[11] = 1;
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", lateLockAck);
        await fixture.Logs.WaitForAsync(log => log.Contains("LateAckForTerminalOperation"));
        await using (var db = fixture.OpenDb())
        {
            Assert.Null(authorized.TicketId);
            Assert.Equal(1, await db.Set<Ticket>().CountAsync());
        }
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(openFrame));
        await fixture.WaitForStatusAsync(authorized.OperationId, GateOperationStatus.Completed);
        time.Advance(TimeSpan.FromSeconds(61));
        await DetectAsync(cashier, EntranceCamera, "SUB101");
        await using var verify = fixture.OpenDb();
        var issued = await verify.Set<Ticket>().SingleAsync(x => x.CardNumber == "11223344");
        Assert.Equal((true, "11223344", 0m, EntryConfirmationStatus.Confirmed),
            (issued.IsSubscriber, issued.CardNumber, issued.Price, issued.EntryConfirmationStatus));
        Assert.Equal(4, await verify.Set<GateOperation>().CountAsync());
        Assert.All(await verify.Set<GateOperation>().ToListAsync(), op => Assert.Null(op.ReservedControllerId));

        async Task<LprVehicleDetectedCommandResponse> DetectWithDisplayAsync(string camera, string vehicle)
        {
            using var other = camera == secondCamera ? await fixture.DeviceAsync(otherGate) : null;
            using var response = await (other ?? cashier).PostAsJsonAsync("/api/lpr-signalr/vehicle-detected",
                new LprVehicleDetectedCommand { LprIp = camera, VehicleNumber = vehicle });
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<LprVehicleDetectedCommandResponse>())!;
        }

        async Task AssertIndependentLockAsync(string camera, Guid gate, ushort controller)
        {
            var pending = DetectWithDisplayAsync(camera, "SU\tB101");
            var frame = await ReadFrameAsync(commands.Reader);
            var commandId = BinaryPrimitives.ReadUInt64BigEndian(frame.PayloadSegment.AsSpan()[3..11]);
            Assert.Equal(GatePacketCodec.EncodeLock(controller, commandId), frame.PayloadSegment.ToArray());
            var operation = await WaitForAsync(fixture,
                db => db.Set<GateOperation>().SingleOrDefaultAsync(x => x.CommandId == (long)commandId),
                op => op?.Status is GateOperationStatus.Published);
            Assert.Equal(gate, operation!.GateId);
            await PublishAckAsync(simulator, $"ack/network/{controller}", MakeAck(frame));
            Assert.Equal(gate, (await pending).GateId);
            await fixture.WaitForStatusAsync(operation.Id, GateOperationStatus.Completed);
        }
    }

    [SqlBrokerFact]
    public async Task SubscriberLockUsesRegisteredLprIpForDirectAndRelayedRequests()
    {
        // The API listens on loopback, so its HTTP peer differs from this registered camera.
        const string registeredCamera = "192.0.2.20";
        const string detectionPath = "/api/lpr-signalr/vehicle-detected";
        var time = EntranceTime();
        var settings = EntranceSettings();
        settings["SubscriberButtonLock:SupportedControllerIds:1"] = "54321";
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: settings);
        var seed = await fixture.SeedAsync(sameDay: true);
        await using (var db = fixture.OpenDb())
        {
            var entrance = await db.Set<ParkingGate>().SingleAsync(x => x.Id == seed.EntryGate);
            db.Entry(entrance).Property(x => x.LprIp).CurrentValue = registeredCamera;
            entrance.SetControlIp("54310");
            var exit = await db.Set<ParkingGate>().SingleAsync(x => x.Id == seed.ExitGate);
            db.Entry(exit).Property(x => x.LprIp).CurrentValue = ExitCamera;
            var price = PricingScheme.CreateSubscription("Test membership", DurationType.Days, null, null, 80, 30, null);
            db.Add(price);
            await db.SaveChangesAsync();
            db.Add(ParkingMemberships.Create("Valid test member", "100", "100", "SUB 101", "11223344", price,
                fixture.Clock.LocalNow.AddDays(-1), fixture.Clock.LocalNow.AddDays(1)));
            await db.SaveChangesAsync();
        }

        using var simulator = new MqttFactory().CreateMqttClient();
        var commands = Channel.CreateUnbounded<MqttApplicationMessage>();
        await SubscribeToCommandsAsync(simulator, fixture.Port, commands.Writer);
        await fixture.Logs.WaitForAsync(log => log.Contains("Gate ACK subscription confirmed"));
        using var cashier = await fixture.DeviceAsync(seed.EntryGate);
        using var unknown = await cashier.PostAsJsonAsync(detectionPath,
            new LprVehicleDetectedCommand { LprIp = "192.0.2.30", VehicleNumber = "SUB 101" });
        Assert.Equal(HttpStatusCode.Forbidden, unknown.StatusCode);
        Assert.Contains("Lpr.Forbidden", await unknown.Content.ReadAsStringAsync());

        await DetectAsync(cashier, registeredCamera, "SUB 101");
        using var exitCamera = await fixture.DeviceAsync(seed.ExitGate);
        await DetectAsync(exitCamera, ExitCamera, "SUB 101");
        Assert.Equal(new[] { seed.EntryGate, seed.ExitGate }, fixture.Notifications.Lpr.Select(x => x.GateId).ToArray());
        await using (var db = fixture.OpenDb())
        {
            Assert.Equal(2, await db.LprCaptures.CountAsync());
            Assert.Empty(await db.Set<GateOperation>().ToListAsync());
            var entrance = await db.Set<ParkingGate>().SingleAsync(x => x.Id == seed.EntryGate);
            entrance.SetControlIp(EntranceController.ToString());
            await db.SaveChangesAsync();
        }

        var relayBuilder = WebApplication.CreateSlimBuilder();
        relayBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var relay = relayBuilder.Build();
        relay.MapPost(detectionPath, async (LprVehicleDetectedCommand detection, CancellationToken ct) =>
        {
            using var response = await cashier.PostAsJsonAsync(detectionPath, detection, ct);
            return Results.StatusCode((int)response.StatusCode);
        });
        await relay.StartAsync();
        using var relayClient = new HttpClient { BaseAddress = new Uri(Assert.Single(relay.Urls)) };

        foreach (var sender in new[] { cashier, relayClient })
        {
            var detected = DetectAsync(sender, registeredCamera, "SUB 101");
            var command = await ReadFrameAsync(commands.Reader);
            Assert.Equal($"sub/network/{EntranceController}", command.Topic);
            var commandId = BinaryPrimitives.ReadUInt64BigEndian(command.PayloadSegment.AsSpan()[3..11]);
            Assert.Equal(GatePacketCodec.EncodeLock(EntranceController, commandId), command.PayloadSegment.ToArray());
            var operation = await WaitForAsync(fixture,
                db => db.Set<GateOperation>().SingleOrDefaultAsync(x => x.CommandId == (long)commandId),
                x => x?.Status == GateOperationStatus.Published);
            await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(command));
            await detected;
            await fixture.WaitForStatusAsync(operation!.Id, GateOperationStatus.Completed);
            time.Advance(TimeSpan.FromSeconds(61));
        }

        settings["SubscriberButtonLock:Enabled"] = "false";
        await fixture.RestartAsync();
        using var disabledCashier = await fixture.DeviceAsync(seed.EntryGate);
        await DetectAsync(disabledCashier, registeredCamera, "SUB 101");
        Assert.False(commands.Reader.TryRead(out _));
        Assert.Equal(5, fixture.Notifications.Lpr.Count);
        await using var verify = fixture.OpenDb();
        Assert.Equal(5, await verify.LprCaptures.CountAsync());
        var operations = await verify.Set<GateOperation>().ToListAsync();
        Assert.Equal(2, operations.Count);
        Assert.All(operations, op =>
        {
            Assert.Equal(GateOperationType.LockCardButton, op.Type);
            Assert.Equal(seed.EntryGate, op.GateId);
            Assert.Null(op.TicketIdSnapshot);
            Assert.Null(op.ReservedControllerId);
        });
    }

    [SqlBrokerFact]
    public async Task SubscriberLockFailureAndTimeoutReleaseControllerAndStillNotify()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: EntranceSettings());
        var seed = await fixture.SeedAsync(sameDay: true);
        await ConfigureEntranceAsync(fixture, seed);
        await using (var db = fixture.OpenDb())
        {
            var price = PricingScheme.CreateSubscription("Test membership", DurationType.Days, null, null, 80, 30, null);
            db.Add(price);
            await db.SaveChangesAsync();
            db.Add(ParkingMemberships.Create("Valid test member", "100", "100", "SUB 101", "11223344", price,
                fixture.Clock.LocalNow.AddDays(-1), fixture.Clock.LocalNow.AddDays(1)));
            await db.SaveChangesAsync();
        }
        using var simulator = new MqttFactory().CreateMqttClient();
        var commands = Channel.CreateUnbounded<MqttApplicationMessage>();
        await SubscribeToCommandsAsync(simulator, fixture.Port, commands.Writer);
        await fixture.Logs.WaitForAsync(log => log.Contains("Gate ACK subscription confirmed"));
        using var cashier = await fixture.DeviceAsync(seed.EntryGate);

        foreach (var failure in new[] { GateOperationStatus.Failed, GateOperationStatus.TimedOut })
        {
            var detection = DetectAsync(cashier, EntranceCamera, "SUB 101");
            var frame = await ReadFrameAsync(commands.Reader);
            var commandId = (long)BinaryPrimitives.ReadUInt64BigEndian(frame.PayloadSegment.AsSpan()[3..11]);
            var original = await WaitForAsync(fixture,
                db => db.Set<GateOperation>().SingleOrDefaultAsync(x => x.CommandId == commandId),
                x => x?.Status == GateOperationStatus.Published);
            if (failure == GateOperationStatus.Failed)
            {
                var failedAck = MakeAck(frame);
                failedAck[11] = 1;
                await PublishAckAsync(simulator, $"ack/network/{EntranceController}", failedAck);
            }
            else
            {
                time.Advance(TimeSpan.FromSeconds(2));
            }
            await detection;
            await fixture.WaitForStatusAsync(original!.Id, failure);
            time.Advance(TimeSpan.FromSeconds(61));
        }
        await using var verify = fixture.OpenDb();
        Assert.Equal(2, fixture.Notifications.Lpr.Count);
        Assert.Equal(2, await verify.Set<GateOperation>().CountAsync());
        Assert.All(await verify.Set<GateOperation>().ToListAsync(), op => Assert.Null(op.ReservedControllerId));
        Assert.Equal(seed.TicketId, (await verify.Set<Ticket>().SingleAsync()).Id);
        Assert.False(commands.Reader.TryRead(out _));
    }

    [SqlBrokerFact]
    public async Task VisitorReplayMatchesLatestCaptureThenIssuesCardOnlyAndPreservesBothAttempts()
    {
        var time = EntranceTime();
        var systemUserId = Guid.NewGuid();
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: EntranceSettings(systemUserId));
        var seed = await fixture.SeedAsync(sameDay: true);
        await ConfigureEntranceAsync(fixture, seed, systemUserId, PriceType.Exit);
        using var simulator = new MqttFactory().CreateMqttClient();
        var (commands, storageAcks) = await SubscribeToEntranceAsync(fixture, simulator);
        using var cashier = await fixture.DeviceAsync(seed.EntryGate);
        await DetectAsync(cashier, EntranceCamera, "OLDER");
        time.Advance(TimeSpan.FromSeconds(1));
        await DetectAsync(cashier, EntranceCamera, "LATEST");
        await using (var db = fixture.OpenDb())
        {
            db.LprCaptures.AddRange(
                new LprCapture(seed.EntryGate, EntranceController, EntranceCamera, "FUTURE", fixture.Clock.UtcNow.AddMinutes(10)),
                new LprCapture(seed.EntryGate, 7, EntranceCamera, "OTHER CONTROLLER", fixture.Clock.UtcNow));
            await db.SaveChangesAsync();
        }
        var receipt = fixture.Clock.UtcNow;
        var packet = VisitorPacket(1, "007B7DAB");
        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PublishVisitorAsync(simulator, packet)));
        for (var i = 0; i < 4; i++)
            AssertStorageAck(await ReadFrameAsync(storageAcks), packet);

        var command = await ReadFrameAsync(commands);
        var hardware = await WaitForAsync(fixture, db => db.ParkingHardwareEvents.FirstOrDefaultAsync(),
            row => row?.GateOperationId.HasValue == true);
        var operationId = hardware!.GateOperationId!.Value;
        Assert.Null(hardware.TicketId);
        await fixture.WaitForStatusAsync(operationId, GateOperationStatus.Published);
        await using (var db = fixture.OpenDb())
        {
            var gateOperation = await db.Set<GateOperation>().SingleAsync();
            var entry = await db.PendingEntryRequests.SingleAsync();
            Assert.Equal((hardware.Id, entry.TicketId, EntranceController, true),
                (gateOperation.Id, gateOperation.TicketIdSnapshot!.Value, (ushort)gateOperation.ControllerId,
                    gateOperation.IsAutomaticVisitorEntry));
            Assert.Equal(GatePacketCodec.EncodeOpen(EntranceController, (ulong)gateOperation.CommandId), command.PayloadSegment.ToArray());
            Assert.Equal(("007B7DAB", "LATEST", systemUserId, 0m), (entry.CardNumber, entry.VehicleNumber, entry.UserId, entry.BaseAmount));
            Assert.Null(entry.SubscriberId);
            Assert.False(await db.Set<Ticket>().AnyAsync(x => x.Id == entry.TicketId));
            Assert.Equal(receipt, hardware.ReceivedAtUtc);
            Assert.Equal(fixture.Clock.ToBusinessTime(receipt), entry.StartDate);
            Assert.Equal(0x1D, hardware.Flags);
            Assert.Equal(fixture.Clock.ToUtc(DateTimeOffset.FromUnixTimeSeconds(0x6B0527E0).DateTime), hardware.HardwareOccurredAtUtc);
            Assert.Equal(packet, hardware.RawPayload);
            Assert.Null((await db.LprCaptures.FindAsync(entry.LprCaptureId))!.TicketId);
            Assert.Empty(fixture.Notifications.Added);
        }
        var conflict = VisitorPacket(1, "DEADBEEF");
        await PublishVisitorAsync(simulator, conflict);
        await fixture.Logs.WaitForAsync(log => log.Contains("ParkingEventPayloadConflict"));
        Assert.False(storageAcks.TryRead(out _));
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(command));
        var completed = await WaitForAsync(fixture, db => db.ParkingHardwareEvents.FirstOrDefaultAsync(),
            row => row?.ProcessingStatus == ParkingEventProcessingStatus.Completed);
        await using (var db = fixture.OpenDb())
        {
            var ticket = await db.Set<Ticket>().SingleAsync(x => x.Id == completed!.TicketId);
            Assert.Equal((EntryConfirmationStatus.Confirmed, BasePaymentStatus.Unpaid, "LATEST", false),
                (ticket.EntryConfirmationStatus, ticket.BasePaymentStatus, ticket.VehicleNumber, ticket.IsCashierCollected));
            Assert.Equal(ticket.Id, (await db.LprCaptures.FindAsync(completed!.LprCaptureId))!.TicketId);
        }
        await fixture.Logs.WaitForAsync(log => log.Contains("Gate operation and ticket completed"));

        time.Advance(TimeSpan.FromSeconds(2));
        var secondPacket = VisitorPacket(2, "AABBCCDD");
        await PublishVisitorAsync(simulator, secondPacket);
        AssertStorageAck(await ReadFrameAsync(storageAcks), secondPacket);
        var secondCommand = await ReadFrameAsync(commands);
        await using (var db = fixture.OpenDb())
        {
            var cardOnly = await db.PendingEntryRequests.SingleAsync(x => x.CardNumber == "AABBCCDD");
            Assert.Null(cardOnly.VehicleNumber);
            Assert.False(await db.Set<Ticket>().AnyAsync(x => x.Id == cardOnly.TicketId));
        }
        var secondOperation = await WaitForAsync(fixture,
            db => db.Set<GateOperation>().SingleOrDefaultAsync(x => x.Id != operationId),
            op => op?.Status == GateOperationStatus.Published);
        time.Advance(TimeSpan.FromSeconds(2));
        await fixture.WaitForStatusAsync(secondOperation!.Id, GateOperationStatus.TimedOut);
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(secondCommand));
        await fixture.RestartAsync();
        await fixture.Logs.WaitForAsync(log => log.Contains("Gate ACK subscription confirmed"));
        await WaitForAsync(fixture, db => db.ParkingHardwareEvents.CountAsync(x => x.ProcessingStatus == ParkingEventProcessingStatus.Failed),
            count => count == 1);
        Guid secondEntry;
        await using (var verify = fixture.OpenDb())
        {
            Assert.Equal(2, await verify.ParkingHardwareEvents.CountAsync());
            Assert.Equal(2, await verify.Set<GateOperation>().CountAsync());
            Assert.Equal(2, await verify.Set<Ticket>().CountAsync());
            Assert.Null((await verify.Set<GateOperation>().FindAsync(secondOperation.Id))!.ReservedControllerId);
            Assert.False(await verify.Set<Ticket>().AnyAsync(x => x.CardNumber == "AABBCCDD"));
            var entry = await verify.PendingEntryRequests.SingleAsync(x => x.CardNumber == "AABBCCDD");
            Assert.Equal(EntryRequestStatus.AttemptFailed, entry.Status);
            secondEntry = entry.Id;
        }
        Assert.False(commands.TryRead(out _));
        var retry = await fixture.SendAsync(new RetryEntryRequest(secondEntry, Guid.NewGuid()),
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        retry.ThrowIfFailed();
        var cardOnlyFrame = await ReadFrameAsync(commands);
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(cardOnlyFrame));
        await fixture.WaitForStatusAsync(retry.Value.OperationId, GateOperationStatus.Completed);
        await using var final = fixture.OpenDb();
        var cardOnlyTicket = await final.Set<Ticket>().SingleAsync(x => x.CardNumber == "AABBCCDD");
        Assert.Null(cardOnlyTicket.VehicleNumber);
        Assert.Equal(EntryConfirmationStatus.Confirmed, cardOnlyTicket.EntryConfirmationStatus);
    }

    [SqlBrokerFact]
    public async Task EntrancePricingAndInvalidHardwareEventsNeverIssueTickets()
    {
        var systemUserId = Guid.NewGuid();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), entranceSettings: EntranceSettings(systemUserId));
        var seed = await fixture.SeedAsync(sameDay: true);
        await ConfigureEntranceAsync(fixture, seed, systemUserId, PriceType.Enter, hasLpr: false);
        using var simulator = new MqttFactory().CreateMqttClient();
        var (commands, storageAcks) = await SubscribeToEntranceAsync(fixture, simulator);
        byte[][] frames =
        [
            VisitorPacket(1, "10203040"),
            VisitorPacket(2, null),
            VisitorPacket(3, "11223344", lane: 2),
            VisitorPacket(4, null, outcome: 4),
            VisitorPacket(5, "AABBCCDD", schema: 2)
        ];
        foreach (var frame in frames)
        {
            await PublishVisitorAsync(simulator, frame);
            AssertStorageAck(await ReadFrameAsync(storageAcks), frame);
        }
        await WaitForAsync(fixture, db => db.ParkingHardwareEvents.CountAsync(x => x.ProcessedAtUtc != null),
            count => count == frames.Length);
        await using (var db = fixture.OpenDb())
        {
            var configuration = await db.Set<ParkingSystemConfiguration>().SingleAsync();
            db.Entry(configuration).Property(x => x.PriceType).CurrentValue = PriceType.Exit;
            var gate = await db.Set<ParkingGate>().SingleAsync(x => x.Id == seed.EntryGate);
            gate.SetScanner(true);
            db.Remove(await db.Set<User>().SingleAsync(x => x.Id == systemUserId));
            await db.SaveChangesAsync();
        }
        for (uint sequence = 6; sequence <= 8; sequence++)
        {
            var frame = VisitorPacket(sequence, "0099AABB");
            await PublishVisitorAsync(simulator, frame);
            AssertStorageAck(await ReadFrameAsync(storageAcks), frame);
            await WaitForAsync(fixture, db => db.ParkingHardwareEvents.CountAsync(x => x.ProcessedAtUtc != null),
                count => count == sequence);
            await using var db = fixture.OpenDb();
            var gate = await db.Set<ParkingGate>().SingleAsync(x => x.Id == seed.EntryGate);
            gate.SetScanner(false);
            if (sequence == 7)
                gate.SetControlIp("54310");
            await db.SaveChangesAsync();
        }
        await using var verify = fixture.OpenDb();
        Assert.Equal(5, await verify.ParkingHardwareEvents.CountAsync(x => x.ProcessingStatus == ParkingEventProcessingStatus.Rejected));
        Assert.Equal(3, await verify.ParkingHardwareEvents.CountAsync(x => x.ProcessingStatus == ParkingEventProcessingStatus.Ignored));
        var reasons = await verify.ParkingHardwareEvents.Select(x => x.FailureReasonCode).ToListAsync();
        Assert.Contains("AutomaticVisitorEntryRequiresExitPricing", reasons);
        Assert.Contains("ScannerPhotoRequired", reasons);
        Assert.Contains("AutomaticVisitorSystemActorUnavailable", reasons);
        Assert.Contains("EntranceControllerNotMapped", reasons);
        Assert.Empty(await verify.Set<GateOperation>().ToListAsync());
        Assert.Empty(await verify.Set<TicketCollectionTransaction>().ToListAsync());
        Assert.Equal(seed.TicketId, (await verify.Set<Ticket>().SingleAsync()).Id);
        Assert.False(commands.TryRead(out _));
    }

    [SqlBrokerFact]
    public async Task AutomaticEntryRecoversCommittedEventAndTicketWithoutRepublishingAnAuthorizedCommand()
    {
        var time = EntranceTime();
        var actor = Guid.NewGuid();
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: EntranceSettings(actor));
        var seed = await fixture.SeedAsync(sameDay: true);
        await ConfigureEntranceAsync(fixture, seed, actor, PriceType.Exit, hasLpr: false);
        using var simulator = new MqttFactory().CreateMqttClient();
        var (commands, storageAcks) = await SubscribeToEntranceAsync(fixture, simulator);
        await using (var db = fixture.OpenDb())
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [ParkingHardwareEvents] ADD CONSTRAINT " +
                "[TestFailHardwareStorage] CHECK ([ControllerId] = 1)");
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [GateOperations] ADD CONSTRAINT " +
                "[TestFailAutomaticAuthorization] CHECK ([IsAutomaticVisitorEntry] = 0)");
        }
        var packet = VisitorPacket(15, "DEAD007D");
        await PublishVisitorAsync(simulator, packet);
        await fixture.Logs.WaitForAsync(log => log.Contains("Parking event intake or storage ACK failed"));
        Assert.False(storageAcks.TryRead(out _));
        await using (var db = fixture.OpenDb())
        {
            Assert.Empty(await db.ParkingHardwareEvents.ToListAsync());
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [ParkingHardwareEvents] DROP CONSTRAINT [TestFailHardwareStorage]");
        }
        var receipt = fixture.Clock.UtcNow;
        await PublishVisitorAsync(simulator, packet);
        AssertStorageAck(await ReadFrameAsync(storageAcks), packet);
        await fixture.Logs.WaitForAsync(log => log.Contains("Parking event processing will retry"));
        var hardware = await WaitForAsync(fixture, db => db.ParkingHardwareEvents.FirstOrDefaultAsync(),
            x => x is { ProcessingStatus: ParkingEventProcessingStatus.Received, ProcessingAttempts: > 0 });
        Assert.Null(hardware!.TicketId);
        Assert.Null(hardware.GateOperationId);
        await using (var db = fixture.OpenDb())
        {
            Assert.Empty(await db.Set<GateOperation>().ToListAsync());
            Assert.Empty(await db.PendingEntryRequests.ToListAsync());
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [GateOperations] DROP CONSTRAINT [TestFailAutomaticAuthorization]");
        }
        time.Advance(TimeSpan.FromSeconds(10));
        await fixture.RestartAsync();
        var command = await ReadFrameAsync(commands);
        await fixture.WaitForStatusAsync(hardware.Id, GateOperationStatus.Published);
        await fixture.RestartAsync();
        await PublishVisitorAsync(simulator, packet);
        AssertStorageAck(await ReadFrameAsync(storageAcks), packet);
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(command));
        var complete = await WaitForAsync(fixture, db => db.ParkingHardwareEvents.FirstOrDefaultAsync(),
            x => x?.ProcessingStatus == ParkingEventProcessingStatus.Completed);
        await using var verify = fixture.OpenDb();
        Assert.Equal((hardware.Id, receipt), (complete!.Id, complete.ReceivedAtUtc));
        var ticket = await verify.Set<Ticket>().SingleAsync(x => x.Id == complete.TicketId);
        Assert.Equal((fixture.Clock.ToBusinessTime(receipt), EntryConfirmationStatus.Confirmed, "DEAD007D"),
            (ticket.StartDate, ticket.EntryConfirmationStatus, ticket.CardNumber));
        Assert.Null(ticket.VehicleNumber);
        Assert.Single(await verify.Set<GateOperation>().ToListAsync());
        Assert.False(commands.TryRead(out _));

        var legacyTicket = Ticket.Create(fixture.Clock.LocalNow, 0, seed.EntryGate, actor, fixture.Clock.BusinessDate, PriceType.Exit);
        legacyTicket.AssignVisitorCard("DEAD0016");
        var legacyEvent = new ParkingHardwareEvent(EntranceController, [0, 0, 3, 0x15, 0, 0, 0, 16], 1, 1, 1, 0,
            "DEAD0016", 0, null, fixture.Clock.UtcNow, VisitorPacket(16, "DEAD0016"));
        legacyEvent.ResolveGate(seed.EntryGate);
        legacyEvent.RecordTicket(legacyTicket.Id, null);
        verify.AddRange(legacyEvent, legacyTicket);
        verify.Entry(legacyEvent).Property(x => x.StorageAckSentAtUtc).CurrentValue = fixture.Clock.UtcNow;
        await verify.SaveChangesAsync();
        var legacyCommand = await ReadFrameAsync(commands);
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(legacyCommand));
        var legacyComplete = await WaitForAsync(fixture, db => db.ParkingHardwareEvents.SingleAsync(x => x.Id == legacyEvent.Id),
            x => x.ProcessingStatus == ParkingEventProcessingStatus.Completed);
        Assert.Equal(legacyTicket.Id, legacyComplete.TicketId);
        Assert.Equal(EntryConfirmationStatus.Confirmed,
            (await verify.Set<Ticket>().AsNoTracking().SingleAsync(x => x.Id == legacyTicket.Id)).EntryConfirmationStatus);
    }

    [SqlFact]
    public async Task LprArchiveRollsBackOnFailureAndPreservesTheOriginalCaptureIdAndTicketLink()
    {
        var time = EntranceTime();
        var settings = new Dictionary<string, string?> { ["LprCapture:ArchiveBatchSize"] = "1" };
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: settings);
        var seed = await fixture.SeedAsync(sameDay: true);
        var now = fixture.Clock.UtcNow;
        var old = new LprCapture(seed.EntryGate, EntranceController, EntranceCamera, "ARCHIVED", now.AddDays(-3).AddSeconds(-1));
        var fresh = new LprCapture(seed.EntryGate, EntranceController, EntranceCamera, "RETAINED", now.AddDays(-3));
        old.Claim(seed.TicketId, now.AddDays(-3));
        await using (var db = fixture.OpenDb())
        {
            var packet = VisitorPacket(11, "00000011");
            var hardware = new ParkingHardwareEvent(EntranceController, packet[3..11], 1, 1, 1, 0, "00000011", 0,
                null, now.AddDays(-3), packet);
            hardware.RecordTicket(seed.TicketId, old.Id);
            db.AddRange(old, fresh, hardware);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [LprCapturesArchive] ADD CONSTRAINT " +
                "[TestFailArchive] CHECK ([ControllerId] IS NULL)");
        }
        await fixture.RestartAsync();
        await fixture.Logs.WaitForAsync(log => log.Contains("LPR archive batch failed"));
        await using (var db = fixture.OpenDb())
        {
            Assert.Equal(2, await db.LprCaptures.CountAsync());
            Assert.Empty(await db.LprCapturesArchive.ToListAsync());
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [LprCapturesArchive] DROP CONSTRAINT [TestFailArchive]");
        }
        await fixture.RestartAsync();
        await WaitForAsync(fixture, db => db.LprCapturesArchive.CountAsync(), count => count == 1);
        await fixture.RestartAsync();
        await using var verify = fixture.OpenDb();
        var archived = await verify.LprCapturesArchive.SingleAsync();
        Assert.Equal((old.Id, old.CapturedAtUtc, old.ProcessedAtUtc, old.TicketId, now),
            (archived.Id, archived.CapturedAtUtc, archived.ProcessedAtUtc, archived.TicketId, archived.ArchivedAtUtc));
        Assert.Equal(old.Id, (await verify.ParkingHardwareEvents.SingleAsync()).LprCaptureId);
        Assert.Equal(fresh.Id, (await verify.LprCaptures.SingleAsync()).Id);
        Assert.Equal(seed.TicketId, (await verify.Set<Ticket>().SingleAsync()).Id);
    }

    private static ManualParkingTime EntranceTime() => new(new DateTimeOffset(2026, 11, 25, 10, 0, 0, TimeSpan.Zero));

    private static Dictionary<string, string?> EntranceSettings(Guid? systemUserId = null) => new()
    {
        ["GateOperation:EnableExitGateMqtt"] = "false",
        ["LprExit:AutomationMode"] = "Frontend",
        ["SubscriberButtonLock:Enabled"] = "true",
        ["SubscriberButtonLock:SupportedControllerIds:0"] = EntranceController.ToString(),
        ["MqttParkingEvents:Enabled"] = systemUserId.HasValue.ToString(),
        ["AutomaticVisitorEntry:Enabled"] = systemUserId.HasValue.ToString(),
        ["AutomaticVisitorEntry:SystemUserId"] = systemUserId?.ToString(),
        ["AutomaticVisitorEntry:SupportedControllerIds:0"] = EntranceController.ToString()
    };

    private static async Task ConfigureEntranceAsync(Fixture fixture, Seed seed, Guid? systemUserId = null,
        PriceType pricing = PriceType.Enter, bool hasLpr = true)
    {
        await using var db = fixture.OpenDb();
        var gate = await db.Set<ParkingGate>().SingleAsync(x => x.Id == seed.EntryGate);
        if (hasLpr)
            db.Entry(gate).Property(x => x.LprIp).CurrentValue = EntranceCamera;
        var configuration = await db.Set<ParkingSystemConfiguration>().SingleAsync();
        db.Entry(configuration).Property(x => x.PriceType).CurrentValue = pricing;
        if (systemUserId is Guid id)
        {
            var systemUser = Fixture.NewUser("test-mqtt-actor", SystemRoles.EntranceCashierRoleId);
            db.Entry(systemUser).Property(x => x.Id).CurrentValue = id;
            db.Add(systemUser);
        }
        await db.SaveChangesAsync();
    }

    private static async Task DetectAsync(HttpClient cashier, string camera, string vehicle)
    {
        using var response = await cashier.PostAsJsonAsync("/api/lpr-signalr/vehicle-detected",
            new LprVehicleDetectedCommand { LprIp = camera, VehicleNumber = vehicle });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static async Task<(ChannelReader<MqttApplicationMessage> Commands, ChannelReader<MqttApplicationMessage> StorageAcks)>
        SubscribeToEntranceAsync(Fixture fixture, IMqttClient simulator)
    {
        var commands = Channel.CreateUnbounded<MqttApplicationMessage>();
        var acks = Channel.CreateUnbounded<MqttApplicationMessage>();
        await SubscribeToCommandsAsync(simulator, fixture.Port, commands.Writer);
        simulator.ApplicationMessageReceivedAsync += args =>
        {
            if (args.ApplicationMessage.Topic == $"parking/v1/ack/{EntranceController}")
                acks.Writer.TryWrite(args.ApplicationMessage);
            return Task.CompletedTask;
        };
        await simulator.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
            .WithTopicFilter($"parking/v1/ack/{EntranceController}", MqttQualityOfServiceLevel.AtLeastOnce).Build());
        await fixture.Logs.WaitForAsync(log => log.Contains("MQTT parking event subscription confirmed"));
        await fixture.Logs.WaitForAsync(log => log.Contains("Gate ACK subscription confirmed"));
        return (commands.Reader, acks.Reader);
    }

    private static byte[] VisitorPacket(uint sequence, string? uid, byte lane = 1, byte outcome = 1, byte schema = 1)
    {
        var card = uid is null ? Array.Empty<byte>() : Convert.FromHexString(uid);
        var packet = new byte[(schema == 1 ? 21 : 27) + card.Length];
        packet[0] = 0x7B;
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(1), EntranceController);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(3), 789);
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(7), sequence);
        packet[11] = schema;
        packet[12] = lane;
        packet[13] = outcome;
        packet[14] = 0x1D;
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(15), 0x6B0527E0);
        packet[19] = (byte)card.Length;
        card.CopyTo(packet, 20);
        packet[^1] = 0x7D;
        return packet;
    }

    private static async Task PublishVisitorAsync(IMqttClient simulator, byte[] packet)
    {
        var result = await simulator.PublishAsync(new MqttApplicationMessageBuilder()
            .WithTopic($"parking/v1/event/{EntranceController}").WithPayload(packet)
            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce).Build());
        Assert.True(result.IsSuccess);
    }

    private static void AssertStorageAck(MqttApplicationMessage ack, byte[] packet)
    {
        Assert.Equal($"parking/v1/ack/{EntranceController}", ack.Topic);
        Assert.Equal(MqttQualityOfServiceLevel.AtLeastOnce, ack.QualityOfServiceLevel);
        Assert.False(ack.Retain);
        Assert.Equal(ParkingEventPacketCodec.EncodeStorageAck(packet), ack.PayloadSegment.ToArray());
    }

    private static async Task<T> WaitForAsync<T>(Fixture fixture, Func<NParkDBContext, Task<T>> query, Func<T, bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true)
        {
            await using var db = fixture.OpenDb();
            var result = await query(db);
            if (predicate(result))
                return result;
            if (timeout.IsCancellationRequested)
                throw new TimeoutException($"The database did not reach the expected state. Last observed value: {result}.");
            await Task.Delay(100);
        }
    }
}
