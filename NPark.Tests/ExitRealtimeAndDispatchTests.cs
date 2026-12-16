using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NPark.Api.RealTime;
using NPark.Application.Abstraction;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlFact]
    public async Task ExitV2HubRejectsAnonymousAndRevokesCurrentAudienceAfterLogout()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync(true);
        using var login = await fixture.CreateHttpClientAsync(null, seed.ExitCashier);
        using var client = await WithGateAsync(login, seed.ExitGate);
        using var anonymous = new HttpClient { BaseAddress = client.BaseAddress };
        foreach (var hub in new[] { "notifications", "lpr" })
        {
            var path = $"/hubs/{hub}/negotiate?negotiateVersion=1";
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(path, null)).StatusCode);
            (await client.PostAsync(path, null)).EnsureSuccessStatusCode();
        }
        var services = fixture.Services;
        var audience = services.GetRequiredService<NotificationAudience>();
        var before = await audience.ResolveAsync(seed.ExitGate);
        var entryGroups = await audience.ResolveAsync(seed.EntryGate);
        Assert.Empty(before.Intersect(entryGroups));
        Assert.Subset((await audience.ResolveAsync(seed.EntryGate, parking: true)).ToHashSet(), before.ToHashSet());
        var notifier = new RealtimeNotifier(services.GetRequiredService<IHubContext<NotificationsHub, IRealtimeNotificationClient>>(), audience);

        using var socket = new ClientWebSocket();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var url = new UriBuilder(client.BaseAddress!) { Scheme = "ws", Path = "/hubs/notifications",
            Query = "access_token=" + client.DefaultRequestHeaders.Authorization!.Parameter };
        await socket.ConnectAsync(url.Uri, timeout.Token);
        async Task<string> ReceiveAsync()
        {
            var buffer = new byte[8192];
            var received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
            return Encoding.UTF8.GetString(buffer, 0, received.Count);
        }
        async Task BarrierAsync()
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes("{\"type\":1,\"invocationId\":\"42\",\"target\":\"JoinGroup\",\"arguments\":[\"other\"]}\u001e"),
                WebSocketMessageType.Text, true, timeout.Token);
            var result = await ReceiveAsync();
            Assert.Contains("\"error\"", result);
            Assert.DoesNotContain("ActiveTicketsChanged", result);
        }
        await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"),
            WebSocketMessageType.Text, true, timeout.Token);
        Assert.Contains("{}", await ReceiveAsync());
        await BarrierAsync();
        await notifier.InvalidateAsync(seed.EntryGate, false, true);
        Assert.Contains("ActiveTicketsChanged", await ReceiveAsync());
        (await client.PostAsJsonAsync(LogoutPath, new { })).EnsureSuccessStatusCode();
        Assert.Single(before.Except(await audience.ResolveAsync(seed.ExitGate)));
        await notifier.InvalidateAsync(seed.EntryGate, false, true);
        await BarrierAsync();
    }

    [SqlFact]
    public async Task ExitV2ChangedControllerRejectsAllOperationTypesAndReleasesReservations()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120,
            entranceSettings: new() { ["SubscriberButtonLock:Enabled"] = "true",
                ["SubscriberButtonLock:SupportedControllerIds:0"] = "54320" });
        var seed = await fixture.SeedAsync(true);
        foreach (var type in Enum.GetValues<GateOperationType>())
        {
            var exit = type is GateOperationType.Exit or GateOperationType.Manual;
            var gateId = exit ? seed.ExitGate : seed.EntryGate;
            var controller = (ushort)(exit ? 54321 : 54320);
            Guid? ticket = type is GateOperationType.Entry or GateOperationType.Exit ? seed.TicketId : null;
            await using var db = fixture.OpenDb();
            var gate = (await db.Set<ParkingGate>().FindAsync(gateId))!;
            gate.SetControlIp(controller.ToString());
            var operation = new GateOperation(Guid.NewGuid(), ticket, gateId, null, controller, type, fixture.Clock.UtcNow);
            db.Add(operation);
            await db.SaveChangesAsync();
            gate.SetControlIp("54000");
            await db.SaveChangesAsync();
            var change = await fixture.SendAsync(new AdvanceGateOperation(operation.Id, GateTransition.Dispatch),
                gateId, seed.Supervisor, "Supervisor");
            change.ThrowIfFailed();
            await db.Entry(operation).ReloadAsync();
            Assert.Equal(GateOperationStatus.Failed, operation.Status);
            Assert.Equal(type == GateOperationType.Entry ? "EntryControllerChanged" : "GateMappingChanged", operation.ErrorCode);
            Assert.Null(operation.ReservedControllerId);
            Assert.Null(operation.ReservedTicketId);
            Assert.Null(operation.DispatchStartedAtUtc);
            Assert.Null(change.Value.DispatchAttemptDeadlineUtc);
            gate.SetControlIp(controller.ToString());
            await db.SaveChangesAsync();
        }
    }

    [SqlFact]
    public async Task ExitV2DashboardAndGateStreamsKeepTheirDistinctAudiencesOnReconnect()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync(true);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(u => u.RoleId == NPark.Domain.FileNames.SystemRoles.AdminRoleId);
        using var dashboard = await fixture.CreateHttpClientAsync(null, admin.Id);
        using var exit = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        var foreignPark = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Enter,
            VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
        db.Add(foreignPark);
        await db.SaveChangesAsync();
        var foreign = ParkingGate.Create(9, GateType.Exit, foreignPark.Id, controlIp: "54111");
        db.Add(foreign);
        await db.SaveChangesAsync();

        var audience = fixture.Services.GetRequiredService<NotificationAudience>();
        var notifier = new RealtimeNotifier(fixture.Services.GetRequiredService<IHubContext<NotificationsHub, IRealtimeNotificationClient>>(), audience);
        var cameras = fixture.Services.GetRequiredService<IHubContext<NPark.Api.Hubs.LprHub>>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = timeout.Token;
        async Task<string> ReceiveAsync(ClientWebSocket socket)
        {
            var buffer = new byte[8192];
            var frame = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            return Encoding.UTF8.GetString(buffer, 0, frame.Count);
        }
        async Task ConnectAsync(ClientWebSocket socket, HttpClient actor, string hub)
        {
            var url = new UriBuilder(actor.BaseAddress!) { Scheme = "ws", Path = "/hubs/" + hub,
                Query = "access_token=" + actor.DefaultRequestHeaders.Authorization!.Parameter };
            await socket.ConnectAsync(url.Uri, ct);
            await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"),
                WebSocketMessageType.Text, true, ct);
            Assert.Contains("{}", await ReceiveAsync(socket));
            // The response to this unsupported method arrives after OnConnectedAsync has completed.
            await socket.SendAsync(Encoding.UTF8.GetBytes("{\"type\":1,\"invocationId\":\"1\",\"target\":\"JoinGroup\",\"arguments\":[]}\u001e"),
                WebSocketMessageType.Text, true, ct);
            Assert.Contains("\"error\"", await ReceiveAsync(socket));
        }

        using var board = new ClientWebSocket();
        using var ticketStream = new ClientWebSocket();
        await ConnectAsync(board, dashboard, "notifications");
        await ConnectAsync(ticketStream, exit, "notifications");
        await notifier.InvalidateAsync(foreign.Id, true, true);
        await notifier.NotifyTicketAddedAsync(new() { GateId = seed.EntryGate, TicketId = seed.TicketId });
        await notifier.InvalidateAsync(seed.EntryGate, false, true);
        var refresh = await ReceiveAsync(ticketStream);
        Assert.Contains("ActiveTicketsChanged", refresh);
        Assert.DoesNotContain("TicketAdded", refresh);
        Assert.DoesNotContain("GateBalanceChanged", refresh);
        var added = await ReceiveAsync(board);
        Assert.Contains("TicketAdded", added);
        Assert.Contains(seed.TicketId.ToString(), added);
        Assert.DoesNotContain("ActiveTicketsChanged", added);

        for (var i = 0; i < 2; i++)
        {
            using var camera = new ClientWebSocket();
            await ConnectAsync(camera, exit, "lpr");
            foreach (var gate in new[] { seed.EntryGate, foreign.Id, seed.ExitGate })
                await cameras.Clients.Groups(await audience.ResolveAsync(gate)).SendAsync("lprExitProcessed", new { gateId = gate }, ct);
            var reading = await ReceiveAsync(camera);
            Assert.Contains(seed.ExitGate.ToString(), reading);
            Assert.DoesNotContain(seed.EntryGate.ToString(), reading);
            Assert.DoesNotContain(foreign.Id.ToString(), reading);
        }
        Assert.Empty(db.Set<GateOperation>());
    }
}
