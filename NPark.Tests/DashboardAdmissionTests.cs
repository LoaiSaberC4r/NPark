using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlFact]
    public async Task DashboardAdmissionTwoAvailableSlotsReplayRestartAndReduction()
    {
        var actor = Guid.NewGuid();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120,
            entranceSettings: EntranceSettings(actor));
        var seed = await fixture.SeedAsync(true);
        var second = await AnotherEntranceAsync(fixture);
        await ConfigureEntranceAsync(fixture, seed, actor, PriceType.Exit);
        await using var db = fixture.OpenDb();
        var config = await db.Set<ParkingSystemConfiguration>().SingleAsync();
        db.Entry(config).Property(x => x.AllowedParkingSlots).CurrentValue = 3;
        await db.SaveChangesAsync();
        var command = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), VehicleNumber = "CAP 1" };
        var other = command with { ClientRequestId = Guid.NewGuid(), VehicleNumber = "CAP 2" };
        var attempts = await Task.WhenAll(fixture.SendAsync(command, seed.EntryGate, seed.EntryCashier, "EntranceCashier"),
            fixture.SendAsync(other, second.Gate, second.Cashier, "EntranceCashier"));
        foreach (var result in attempts) result.ThrowIfFailed();

        await fixture.RestartAsync();
        db.Entry(config).Property(x => x.AllowedParkingSlots).CurrentValue = 1;
        await db.SaveChangesAsync();
        var replay = await fixture.SendAsync(command, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        replay.ThrowIfFailed();
        Assert.Equal(attempts[0].Value.OperationId, replay.Value.OperationId);
        using var admin = await DashboardAdmin(fixture);
        var capacity = Data(await ReadDashboard(admin, "overview")).GetProperty("capacity");
        Assert.Equal(2, capacity.GetProperty("reservedEntrySlots").GetInt32());
        Assert.Equal(2, capacity.GetProperty("overCapacityCount").GetInt32());
        Assert.Equal(0, capacity.GetProperty("availableAdmissionSlots").GetInt32());
        Assert.Equal(2, await db.PendingEntryRequests.CountAsync(x => x.ResourcesReserved));
    }

    [SqlFact]
    public async Task DashboardAdmissionSharedLockBlocksVisitorsSubscribersAndAutomaticAttemptsAtFullCapacity()
    {
        var actor = Guid.NewGuid();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120,
            entranceSettings: EntranceSettings(actor));
        var seed = await fixture.SeedAsync(true);
        await ConfigureEntranceAsync(fixture, seed, actor, PriceType.Exit);
        var visitor = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), VehicleNumber = "CAP 3" };
        await using var db = fixture.OpenDb();
        var config = await db.Set<ParkingSystemConfiguration>().SingleAsync();
        var pricing = PricingScheme.CreateSubscription("Entry membership", DurationType.Days, null, null, 30, 10, null);
        db.Add(ParkingMemberships.Create("Subscriber", "100", "12345", "CAR 1", "9234", pricing,
            fixture.Clock.LocalNow.AddDays(-1), fixture.Clock.LocalNow.AddDays(1)));
        var hardware = new ParkingHardwareEvent(EntranceController, new byte[8], 1, 1, 1, 0, "AABBCCDD", 0, null,
            fixture.Clock.UtcNow, VisitorPacket(1, "AABBCCDD"));
        db.Add(hardware);
        db.Entry(hardware).Property(x => x.StorageAckSentAtUtc).CurrentValue = fixture.Clock.UtcNow;
        // This test drives the handler directly. Keep the recovery worker from claiming its event first.
        db.Entry(hardware).Property(x => x.RetryAfterUtc).CurrentValue = fixture.Clock.UtcNow.AddHours(1);
        await db.SaveChangesAsync();
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        await using var scope = fixture.Services.CreateAsyncScope();
        var writer = scope.ServiceProvider.GetRequiredService<NPark.Infrastructure.NParkDBContext>();
        await using (var tx = await writer.Database.BeginTransactionAsync())
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IEntryLock>().AdmissionAsync(config.Id, default));
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(visitor.ClientRequestId.ToString()!), "ClientRequestId");
            form.Add(new StringContent(visitor.VehicleNumber!), "VehicleNumber");
            var pending = cashier.PostAsync("/api/Ticket/AddTicket", form);
            await Task.Delay(150);
            Assert.False(pending.IsCompleted);
            await writer.Set<ParkingSystemConfiguration>().ExecuteUpdateAsync(x => x.SetProperty(c => c.AllowedParkingSlots, 1));
            await tx.CommitAsync();
            await ProblemAsync(await pending, HttpStatusCode.Conflict, "ParkingFull");
        }
        var subscriber = visitor with { ClientRequestId = Guid.NewGuid(), IsSubscriber = true, VehicleNumber = "CAR1", CardNumber = "9234" };
        var result = await fixture.SendAsync(subscriber, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        Assert.Equal("ParkingFull", Assert.Single(result.Errors).Code);
        var pickup = await fixture.SendAsync(new IssueAutomaticVisitorTicket(hardware.Id), seed.EntryGate, actor, "EntranceCashier");
        pickup.ThrowIfFailed();
        Assert.Equal("ParkingFull", pickup.Value.ReasonCode);
        foreach (var size in new int?[] { null, 0, -1 })
        {
            await db.Set<ParkingSystemConfiguration>().ExecuteUpdateAsync(x => x.SetProperty(c => c.AllowedParkingSlots, size));
            var invalid = await fixture.SendAsync(visitor, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
            Assert.Equal("EntryCapacityUnavailable", Assert.Single(invalid.Errors).Code);
        }
        Assert.Empty(await db.Set<GateOperation>().ToListAsync());
        Assert.Empty(await db.PendingEntryRequests.ToListAsync());
    }

    [SqlFact]
    public async Task DashboardAdmissionConcurrentExitAndReadLeaveExactlyOneCommitment()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1,
            recoveryIntervalSeconds: 120, entranceSettings: SoftwareExitSettings());
        var seed = await fixture.SeedAsync(true);
        await SetPricingModeAsync(fixture, PriceType.Exit);
        await using var db = fixture.OpenDb();
        await db.Set<ParkingSystemConfiguration>().ExecuteUpdateAsync(x => x.SetProperty(c => c.AllowedParkingSlots, 1));
        using var admin = await DashboardAdmin(fixture);
        await ReadDashboard(admin, "overview");
        var entry = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), VehicleNumber = "CAP 4" };
        var exit = new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() };
        var watch = Stopwatch.StartNew();
        var snapshot = ReadDashboard(admin, "overview");
        var departure = fixture.SendAsync(exit, seed.ExitGate, seed.ExitCashier, "ExitCashier");
        var admission = fixture.SendAsync(entry, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        await Task.WhenAll(snapshot, departure, admission);
        output.WriteLine($"Concurrent overview, exit and entry: {watch.Elapsed.TotalMilliseconds:F1} ms");
        Assert.InRange(Data(await snapshot).GetProperty("capacity").GetProperty("occupiedAndReservedSlots").GetInt32(), 0, 1);
        if ((await departure).IsFailure)
            (await fixture.SendAsync(exit, seed.ExitGate, seed.ExitCashier, "ExitCashier")).ThrowIfFailed();
        if ((await admission).IsFailure)
        {
            Assert.Contains(Assert.Single((await admission).Errors).Code, new[] { "ParkingFull", "Common.Conflict" });
            (await fixture.SendAsync(entry, seed.EntryGate, seed.EntryCashier, "EntranceCashier")).ThrowIfFailed();
        }
        var final = Data(await ReadDashboard(admin, "overview")).GetProperty("capacity");
        Assert.Equal(0, final.GetProperty("vehiclesInside").GetInt32());
        Assert.Equal(1, final.GetProperty("reservedEntrySlots").GetInt32());
    }

    [SqlFact]
    public async Task DashboardFinanceRevocationAndDirectIdentifierIsolation()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync(true);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        using var other = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.Supervisor);
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        const string payments = "/api/Finance/payments/explorer";
        var path = payments + "?sourceRecordId=" + seed.TicketId;
        Assert.Equal(1, Total(await ReadDashboard(supervisor, path)));
        var denied = await ReadDashboard(other, path);
        Assert.Equal(0, Total(denied));
        Assert.Equal(0, denied.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.GetAsync($"/api/User/{seed.EntryCashier}/financial-profile")).StatusCode);
        var withoutMembership = await fixture.SendAsync(new DashboardQuery(Section.Payments, new()
        {
            PaymentCategory = Application.Feature.Finance.PaymentCategory.Membership
        }), seed.EntryGate, seed.Supervisor, "Supervisor");
        Assert.True(withoutMembership.IsFailure);
        await using var db = fixture.OpenDb();
        (await db.Set<User>().SingleAsync(x => x.Id == seed.Supervisor)).SetRole(SystemRoles.ExitCashierRoleId);
        await db.SaveChangesAsync();
        foreach (var route in new[] { path, "/api/Finance/balances", "/api/Finance/settlements/explorer" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.GetAsync(route)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(route)).StatusCode);
        }
    }
}
