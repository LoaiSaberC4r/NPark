using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.SignalR;
using Microsoft.OpenApi.Models;
using NPark.Api.Controllers;
using Swashbuckle.AspNetCore.Swagger;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NPark.Api.RealTime;
using NPark.Application.Abstraction;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Infrastructure;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlFact]
    public async Task DashboardV2CairoBoundariesCapacityAndPerformance()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync();
        using var client = await DashboardAdmin(fixture);
        await using var db = fixture.OpenDb();
        var config = await db.Set<ParkingSystemConfiguration>().SingleAsync();
        var clock = fixture.Clock;
        await fixture.CreateTicketAsync(seed, 10, false);
        foreach (var (day, hours) in new[] { ("2026-04-24", 23), ("2026-10-29", 25), ("2026-05-01", 24) })
        {
            var data = Data(await ReadDashboard(client, "traffic/trends?from=" + day));
            Assert.Equal(hours, data.GetProperty("points").GetArrayLength());
            Assert.All(data.GetProperty("points").EnumerateArray(), p => Assert.Equal(0, p.GetProperty("totalMovements").GetInt32()));
        }
        foreach (var (end, expected) in new[] { ("2026-01-02", "Daily"), ("2026-02-01", "Weekly"), ("2026-05-01", "Monthly") })
            Assert.Equal(expected, Data(await ReadDashboard(client, "traffic/trends?from=2026-01-01&to=" + end))
                .GetProperty("granularity").GetString());

        for (var i = 0; i < 3; i++) await fixture.CreateTicketAsync(seed, 10, true);
        foreach (var (slots, status) in new (int?, string)[] { (6, "Available"), (5, "NearlyFull"), (4, "Full"), (3, "OverCapacity"), (null, "NotConfigured") })
        {
            db.Entry(config).Property(x => x.AllowedParkingSlots).CurrentValue = slots;
            await db.SaveChangesAsync();
            var capacity = Data(await ReadDashboard(client, "overview")).GetProperty("capacity");
            Assert.Equal(4, capacity.GetProperty("vehiclesInside").GetInt32());
            Assert.Equal(status, capacity.GetProperty("capacityStatus").GetString());
            if (slots == 3) Assert.True(capacity.GetProperty("occupancyPercentage").GetDecimal() > 100);
            if (slots == null) Assert.Equal(JsonValueKind.Null, capacity.GetProperty("occupancyPercentage").ValueKind);
        }
        db.Entry(config).Property(x => x.AllowedParkingSlots).CurrentValue = 200;
        var used = (await db.Set<Ticket>().Select(x => x.UniqueCode).ToListAsync()).ToHashSet();
        for (var i = 0; i < 2000; i++)
        {
            var at = clock.UtcNow.AddMinutes(-i - 1);
            var t = Ticket.Create(clock.ToBusinessTime(at), 20, seed.EntryGate, seed.EntryCashier,
                DateOnly.FromDateTime(clock.ToBusinessTime(at)), PriceType.Enter);
            if (!used.Add(t.UniqueCode)) { i--; continue; }
            t.ConfirmEntry(at);
            t.ConfirmBasePayment(seed.EntryCashier, seed.EntryGate, at);
            if (i < 100) db.Add(t);
            else
            {
                var op = new GateOperation(Guid.NewGuid(), t.Id, seed.ExitGate, seed.ExitCashier, 54321,
                    GateOperationType.Exit, at.AddMinutes(29), completionMode: GateOperationCompletionMode.Software);
                op.CompleteSoftwareExit(at.AddMinutes(30));
                t.CompleteExit(seed.ExitGate, clock.ToBusinessTime(at.AddMinutes(30)));
                db.AddRange(op, TicketArchive.CreateFromTicket(t, op.Id));
            }
        }
        await db.SaveChangesAsync();
        var list = await ReadDashboard(client, "tickets?view=Inside&pageSize=1");
        Assert.Equal(104, Total(list));
        Assert.Equal(Data(list)[0].GetProperty("ticketId").GetGuid(), Data(await ReadDashboard(client,
            "tickets?view=Inside&pageSize=1"))[0].GetProperty("ticketId").GetGuid());
        var summary = Data(await ReadDashboard(client, "traffic/summary?from=2026-11-23&to=2026-11-25"));
        Assert.Equal(1900, summary.GetProperty("duration").GetProperty("sampleCount").GetInt32());
        Assert.Equal(30, summary.GetProperty("duration").GetProperty("medianMinutes").GetDouble());
        Assert.Equal(30, summary.GetProperty("duration").GetProperty("p90Minutes").GetDouble());
        var gate = Data(await ReadDashboard(client, $"gates/{seed.ExitGate}?from=2026-11-23&to=2026-11-25")).GetProperty("gates")[0];
        Assert.Equal(0, gate.GetProperty("hardware").GetProperty("denominator").GetInt32());
        Assert.Equal(1900, gate.GetProperty("completedExits").GetInt32());
        var history = Data(await ReadDashboard(client, "occupancy/history?from=2026-11-23&to=2026-11-25"));
        Assert.Equal(104, history.GetProperty("closing").GetInt32());
        var cell = Data(await ReadDashboard(client, "traffic/heatmap")).GetProperty("cells").EnumerateArray()
            .Single(c => c.GetProperty("weekday").GetString() == "Wednesday" && c.GetProperty("hourOfDay").GetInt32() == 11);
        Assert.Equal(cell.GetProperty("entries").GetInt32(), Total(await ReadDashboard(client,
            "tickets?view=ConfirmedEntries&weekday=Wednesday&hourOfDay=11")));
        foreach (var path in new[] { "overview", "tickets?view=Inside", "finance/summary", "occupancy/history?from=2026-11-23&to=2026-11-25" })
        {
            await ReadDashboard(client, path);
            var samples = new List<double>();
            for (var i = 0; i < 20; i++)
            {
                var watch = Stopwatch.StartNew();
                await ReadDashboard(client, path);
                samples.Add(watch.Elapsed.TotalMilliseconds);
            }
            samples.Sort();
            output.WriteLine($"{path} P50 {samples[9]:F1} ms P95 {samples[18]:F1} ms");
        }
    }

    [SqlFact]
    public async Task DashboardV2InvalidationsOnlyAfterCommitAndForAuthorizedConnections()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync();
        using var admin = await DashboardAdmin(fixture);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NParkDBContext>();
        var queue = scope.ServiceProvider.GetRequiredService<DashboardChanges>();
        var ticket = await db.Set<Ticket>().SingleAsync(x => x.Id == seed.TicketId);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        var next = queue.NextAsync(ct);
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            ticket.SetVehicleNumber("ROLLBACK");
            await db.SaveChangesAsync(ct);
            Assert.False(next.IsCompleted);
            await transaction.RollbackAsync(ct);
        }
        Assert.False(next.IsCompleted);
        await db.Entry(ticket).ReloadAsync(ct);
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            ticket.SetVehicleNumber("COMMIT");
            await db.SaveChangesAsync(ct);
            Assert.False(next.IsCompleted);
            await transaction.CommitAsync(ct);
        }
        var hints = await next;
        Assert.Contains("Overview", hints);
        Assert.Contains("Finance", hints);
        Assert.Contains("Traffic", hints);
        async Task<string> Exchange(ClientWebSocket socket, string message)
        {
            await socket.SendAsync(Encoding.UTF8.GetBytes(message + "\u001e"), WebSocketMessageType.Text, true, ct);
            var buffer = new byte[8192];
            var frame = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
            return Encoding.UTF8.GetString(buffer, 0, frame.Count);
        }
        const string join = """{"type":1,"invocationId":"1","target":"JoinGroup","arguments":[]}""";
        async Task Connect(ClientWebSocket socket, HttpClient client)
        {
            var uri = new UriBuilder(client.BaseAddress!)
            {
                Scheme = "ws",
                Path = "/hubs/notifications",
                Query = "access_token=" + client.DefaultRequestHeaders.Authorization!.Parameter
            };
            await socket.ConnectAsync(uri.Uri, ct);
            Assert.Contains("{}", await Exchange(socket, """{"protocol":"json","version":1}"""));
            Assert.Contains("error", await Exchange(socket, join));
        }
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        using var gate = new ClientWebSocket();
        await Connect(gate, cashier);
        using var sender = ActivatorUtilities.CreateInstance<DashboardBroadcast>(fixture.Services);
        await sender.StartAsync(ct);
        for (var i = 0; i < 2; i++)
        {
            using var board = new ClientWebSocket();
            await Connect(board, admin);
            await ReadDashboard(admin, "overview");
            ticket.SetVehicleNumber("REFRESH " + i);
            await db.SaveChangesAsync(ct);
            var data = new byte[8192];
            var received = await board.ReceiveAsync(new ArraySegment<byte>(data), ct);
            var payload = Encoding.UTF8.GetString(data, 0, received.Count);
            Assert.Contains("DashboardInvalidated", payload);
            Assert.DoesNotContain("REFRESH", payload);
            Assert.DoesNotContain(seed.EntryCashier.ToString(), payload);
            // A response after the broadcast is a barrier on the gate connection.
            var response = await Exchange(gate, join);
            Assert.DoesNotContain("DashboardInvalidated", response);
            Assert.Contains("error", response);
        }
        Assert.Empty(await db.Set<GateOperation>().ToArrayAsync(ct));
        await sender.StopAsync(ct);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var reader = scope.ServiceProvider.GetRequiredService<IDashboardReader>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.ReadAsync(new(Section.Overview, new()), cancelled.Token));
    }

    [SqlFact]
    public async Task DashboardV2ExitPricingIndependentSanctionsReplayAndArchive()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, entranceSettings: SoftwareExitSettings());
        var seed = await fixture.SeedAsync(true);
        using var client = await DashboardAdmin(fixture);
        await SetPricingModeAsync(fixture, PriceType.Exit);
        var ticket = Ticket.Create(fixture.Clock.LocalNow, 30, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Exit);
        ticket.ConfirmEntry(fixture.Clock.UtcNow);
        ticket.SetPrice(30);
        ticket.ConfirmBasePayment(seed.ExitCashier, seed.ExitGate, fixture.Clock.UtcNow);
        await using var db = fixture.OpenDb();
        db.Add(ticket);
        await db.SaveChangesAsync();
        foreach (var (key, id, amount) in new[] { ("one", seed.OrdinaryId, 25m), ("two", seed.CatalogSanctionId, 50m) })
        {
            var payment = Payment(seed, id, amount, key) with { TicketId = ticket.Id, ExpectedValidExitDate = fixture.Clock.BusinessDate };
            var paid = await fixture.PayAsync(payment, seed);
            paid.ThrowIfFailed();
            Assert.Equal(paid.Value.TicketExceedTransactionId, (await fixture.PayAsync(payment, seed)).Value.TicketExceedTransactionId);
        }
        var exit = new ExitTicketCommand { TicketId = ticket.Id, RequestId = Guid.NewGuid() };
        (await fixture.SendAsync(exit, seed.ExitGate, seed.ExitCashier, "ExitCashier")).ThrowIfFailed();
        var filtered = await ReadDashboard(client, "finance/summary?paymentGateId=" + seed.ExitGate);
        var report = Data(filtered);
        var navigation = filtered.GetProperty("navigation");
        Assert.False(navigation.TryGetProperty("officePayments", out _));
        foreach (var key in new[] { "totalConfirmedRevenue", "baseRevenue", "sanctionRevenue", "visitorRevenue" })
            Assert.Equal(report.GetProperty(key).GetDecimal(),
                (await Follow(client, navigation.GetProperty(key))).GetProperty("totalAmount").GetDecimal());
        Assert.Equal(105, report.GetProperty("totalConfirmedRevenue").GetDecimal());
        Assert.Equal(75, report.GetProperty("sanctionRevenue").GetDecimal());
        foreach (var dimension in report.GetProperty("breakdown").EnumerateObject())
        {
            Assert.Equal(105, dimension.Value.EnumerateArray().Sum(g => g.GetProperty("amount").GetDecimal()));
            foreach (var group in dimension.Value.EnumerateArray())
            {
                var page = await Follow(client, group.GetProperty("drillDown"));
                Assert.Equal(group.GetProperty("count").GetInt32(), Total(page));
                Assert.Equal(group.GetProperty("amount").GetDecimal(), page.GetProperty("totalAmount").GetDecimal());
            }
        }
        var chart = Data(await ReadDashboard(client, "finance/trends?paymentGateId=" + seed.ExitGate));
        Assert.Equal(105, chart.GetProperty("points").EnumerateArray().Sum(x =>
            x.GetProperty("values").GetProperty("totalConfirmedRevenue").GetDecimal()));
        Assert.Equal(0, Data(await ReadDashboard(client, "finance/summary?paymentGateId=" + seed.EntryGate)).GetProperty("totalConfirmedRevenue").GetDecimal());
        var payments = await ReadDashboard(client, $"/api/Finance/payments/explorer?ticketId={ticket.Id}&pageSize=1");
        Assert.Equal(3, Total(payments));
        Assert.Equal(105, payments.GetProperty("totalAmount").GetDecimal());
        var beyond = await ReadDashboard(client, $"/api/Finance/payments/explorer?ticketId={ticket.Id}&pageSize=1&pageNumber=4");
        Assert.Empty(Data(beyond).EnumerateArray());
        Assert.Equal(105, beyond.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(3, Total(beyond));
        var timeline = Data(await ReadDashboard(client, $"tickets/{ticket.Id}/timeline")).EnumerateArray().ToArray();
        Assert.Contains(timeline, x => x.GetProperty("eventType").GetString() == "SoftwareExitCompleted");
        Assert.DoesNotContain(timeline, x => x.GetProperty("eventType").GetString() == "ExitAcknowledged");
        var keys = (await db.Set<TicketExceedTransaction>().Where(x => x.TicketIdSnapshot == ticket.Id)
            .Select(x => x.Id).ToListAsync()).Select(id => new PaymentKey("Sanction", id)).ToList();
        keys.Add(new("Base", ticket.Id));
        var settle = fixture.SendAsync(new ConfirmParkingSettlement(Guid.NewGuid(), seed.ExitCashier, keys.ToArray(), 105),
            seed.ExitGate, seed.Supervisor, "Supervisor");
        var concurrent = ReadDashboard(client, "finance/summary");
        (await settle).ThrowIfFailed();
        Assert.Equal(105, Data(await concurrent).GetProperty("totalConfirmedRevenue").GetDecimal());
        var receipts = await ReadDashboard(client, "/api/Finance/settlements/explorer?view=Receipts");
        Assert.Equal(1, Total(receipts));
        Assert.Equal(3, Data(receipts)[0].GetProperty("lineCount").GetInt32());
        Assert.Equal(105, receipts.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(3, Total(await ReadDashboard(client, "/api/Finance/settlements/explorer?view=Lines")));
        var activity = Data(await ReadDashboard(client, "activity"));
        var receipt = Assert.Single(activity.EnumerateArray(), x => x.GetProperty("eventType").GetString() == "SupervisorSettlementCompleted");
        Assert.Equal(105, receipt.GetProperty("amount").GetDecimal());
        Assert.Equal(seed.Supervisor, receipt.GetProperty("userId").GetGuid());
        Assert.Equal(105, (await Follow(client, receipt.GetProperty("drillDown"))).GetProperty("totalAmount").GetDecimal());
    }

    [Fact]
    public async Task DashboardV2SwaggerAdvertisesOnlySupportedFilters()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(DashboardV2Controller).Assembly);
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(c => c.OperationFilter<NPark.Api.Attribute.DashboardOperationFilter>());
        await using var app = builder.Build();
        app.MapControllers();
        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        var paths = document.Paths.Where(x => x.Key.StartsWith(Dashboard, StringComparison.Ordinal)).ToList();
        Assert.Equal(22, paths.Count);
        Assert.All(paths, p => Assert.Equal(OperationType.Get, Assert.Single(p.Value.Operations.Keys)));
        var traffic = document.Paths[Dashboard + "traffic/summary"].Operations[OperationType.Get];
        Assert.DoesNotContain(traffic.Parameters, x => x.Name.Equals("supervisorId", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(traffic.Parameters, x => x.Name.Equals("customerType", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("application/json", traffic.Responses["200"].Content.Keys);
        Assert.DoesNotContain("/api/Dashboard", document.Paths.Keys);
        foreach (var removed in new[] { "payments", "unsettled", "employees" })
            Assert.DoesNotContain("/api/Finance/" + removed, document.Paths.Keys);
        foreach (var path in paths.Select(x => x.Key).Concat(new[] { "/api/Finance/payments/explorer",
            "/api/Finance/settlements/explorer", "/api/Finance/balances", "/api/User/{id}/financial-profile" }))
        {
            var op = document.Paths[path].Operations[OperationType.Get];
            var schema = op.Responses["200"].Content["application/json"].Schema;
            foreach (var response in schema.AnyOf.Count == 0 ? new[] { schema }.AsEnumerable() : schema.AnyOf)
            {
                var data = document.Components.Schemas[response.Reference.Id].Properties["data"];
                Assert.True(data.Reference != null || data.Items?.Reference != null, path);
            }
            Assert.Contains("application/problem+json", op.Responses["400"].Content.Keys);
        }
        var schemas = document.Components.Schemas;
        var payments = document.Paths["/api/Finance/payments/explorer"].Operations[OperationType.Get];
        var variants = payments.Responses["200"].Content["application/json"].Schema.AnyOf;
        Assert.Contains(variants, x => schemas[x.Reference.Id].Properties["data"].Items.Reference.Id == "SanctionTicketRow");
        Assert.All(variants, x => Assert.Equal("FinancialTotals", schemas[x.Reference.Id].Properties["totals"].Reference.Id));
        Assert.True(schemas["Money"].Properties["pricingMode"].Nullable);
        Assert.Equal("string", schemas["Money"].Properties["dateQuality"].Type);
        Assert.Contains("unresolvedAmount", schemas["FinancialTotals"].Properties.Keys);
        Assert.Contains("sanctions", schemas["FinanceSummary"].Properties.Keys);
        Assert.Equal("string", document.Components.Schemas["OperationRow"].Properties["commandId"].Type);
        Assert.True(document.Components.Schemas["DrillDown"].Properties["filters"].AnyOf.Count >= 5);
    }

    [SqlFact]
    public async Task DashboardV2OperationalExceptionsAndMembershipWindows()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync();
        using var client = await DashboardAdmin(fixture);
        await using var db = fixture.OpenDb();
        var now = fixture.Clock.UtcNow;
        var local = fixture.Clock.LocalNow;
        var plan = PricingScheme.CreateSubscription("Window", DurationType.Days, null, null, 10, 5, null);
        db.Add(plan);
        foreach (var days in new[] { -1, 0, 1, 6, 7, 29, 30, 60 })
        {
            var from = days == 60 ? local.AddDays(10) : local.AddDays(-10);
            db.Add(ParkingMemberships.Create("Test " + days, "123", "N" + days, "CAR " + days, "C" + days, plan, from, local.AddDays(days).AddMinutes(1)));
        }
        for (var i = 0; i < 4; i++)
        {
            var op = new GateOperation(Guid.NewGuid(), i == 0 ? seed.TicketId : null, seed.ExitGate, seed.ExitCashier, 54321,
                i == 0 ? GateOperationType.Exit : GateOperationType.Manual, now.AddMinutes(-4));
            op.BeginDispatch(now.AddMinutes(-3));
            if (i < 2) op.Acknowledge((byte)(1 - i), now.AddMinutes(-2));
            if (i == 1) op.Complete(now.AddMinutes(-1));
            if (i >= 2)
            {
                op.MarkUncertain(i == 2);
                op.ModifiedOnUtc = now.AddMinutes(-1);
                Assert.False(op.Acknowledge(0, now));
            }
            db.Add(op);
        }
        await db.SaveChangesAsync();
        var members = Data(await ReadDashboard(client, "memberships/summary")).GetProperty("live").GetProperty("memberships");
        foreach (var (view, n) in new[] { ("All",8), ("Expired",1), ("Upcoming",1), ("Active",6),
            ("ExpiringToday",1), ("ExpiringTomorrow",1), ("ExpiringWithin7Days",3), ("ExpiringWithin30Days",5) })
        {
            Assert.Equal(n, members.GetProperty(view).GetInt32());
            Assert.Equal(n, Total(await ReadDashboard(client, "memberships?view=" + view)));
        }
        var overview = Data(await ReadDashboard(client, "overview"));
        Assert.Equal(1, overview.GetProperty("capacity").GetProperty("vehiclesInside").GetInt32());
        Assert.Equal(1, Total(await ReadDashboard(client, "tickets?view=ExpiredExitValidity")));
        Assert.Equal(1, Total(await ReadDashboard(client, "tickets?view=LongStay")));
        var gate = Data(await ReadDashboard(client, $"gates/{seed.ExitGate}")).GetProperty("gates")[0];
        Assert.Equal("Unknown", gate.GetProperty("controllerStatus").GetString());
        Assert.Equal(3, gate.GetProperty("hardware").GetProperty("denominator").GetInt32());
        Assert.Equal(1, gate.GetProperty("hardware").GetProperty("successes").GetInt32());
        Assert.Equal(0, gate.GetProperty("completedExits").GetInt32());
        var alerts = Data(await ReadDashboard(client, "alerts")).EnumerateArray().Select(x => x.GetProperty("alertType").GetString()).ToArray();
        Assert.Contains("GateUnknown", alerts);
        Assert.Contains("GateTimedOut", alerts);
        Assert.Contains("ExpiredExitValidity", alerts);
        var data = Data(await ReadDashboard(client, "traffic/summary?from=2026-11-24"));
        Assert.Equal(1, data.GetProperty("confirmedEntries").GetInt32());
        Assert.Equal(System.Text.Json.JsonValueKind.Null, data.GetProperty("comparison").GetProperty("confirmedEntries").GetProperty("changePercentage").ValueKind);
    }

    [SqlFact]
    public async Task DashboardV2LegacyFallbackInvalidDurationsAndMissingEvidenceAreExplicit()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync();
        using var admin = await DashboardAdmin(fixture);
        await using var db = fixture.OpenDb();
        var clock = fixture.Clock;
        var ticket = await db.Set<Ticket>().SingleAsync();
        db.Entry(ticket).Property(x => x.BasePaymentConfirmedAtUtc).CurrentValue = null;
        db.Entry(ticket).Property(x => x.BasePaymentCashierId).CurrentValue = null;
        db.Entry(ticket).Property(x => x.BasePaymentGateId).CurrentValue = null;
        db.Entry(ticket).Property(x => x.BasePaymentStatus).CurrentValue = BasePaymentStatus.Legacy;
        foreach (var minutes in new[] { -75, 15 })
        {
            var t = Ticket.Create(clock.LocalNow.AddMinutes(minutes), 0, seed.EntryGate,
                seed.EntryCashier, clock.BusinessDate, PriceType.Exit);
            t.CompleteExit(seed.ExitGate, clock.LocalNow);
            var archive = TicketArchive.CreateFromTicket(t, Guid.NewGuid());
            db.Add(archive);
            db.Entry(archive).Property(x => x.EntryConfirmationStatus).CurrentValue = EntryConfirmationStatus.Legacy;
            db.Entry(archive).Property(x => x.ExitOperationId).CurrentValue = null;
        }
        await db.SaveChangesAsync();
        var traffic = await ReadDashboard(admin, "traffic/summary");
        Assert.Equal("Partial", traffic.GetProperty("metadata").GetProperty("dataStatus").GetString());
        var duration = Data(traffic).GetProperty("duration");
        Assert.Equal(1, duration.GetProperty("sampleCount").GetInt32());
        Assert.Equal(1, duration.GetProperty("invalidCount").GetInt32());
        Assert.Equal(2, duration.GetProperty("legacyFallbackCount").GetInt32());
        Assert.Equal(75, duration.GetProperty("averageMinutes").GetDouble());
        Assert.Equal(2, Total(await ReadDashboard(admin, "tickets?view=ConfirmedEntries&missingIssuance=true")));
        var finance = await ReadDashboard(admin, "finance/summary");
        Assert.Equal(1, Data(finance).GetProperty("excludedUndatedAllDates").GetInt32());
        Assert.Equal(20, Data(finance).GetProperty("excludedUndatedAmount").GetDecimal());
        var missing = await Follow(admin, finance.GetProperty("navigation").GetProperty("excludedUndatedAllDates"));
        Assert.Equal(20, missing.GetProperty("totalAmount").GetDecimal());
        var balance = Assert.Single(Data(await ReadDashboard(admin, "/api/Finance/balances")).EnumerateArray());
        Assert.Equal(20, (await Follow(admin, balance.GetProperty("drillDown"))).GetProperty("totalAmount").GetDecimal());
        var evidence = await ReadDashboard(admin, "/api/Finance/payments/explorer?undated=true&ambiguous=true&unattributed=true");
        Assert.Equal(1, Total(evidence));
        Assert.Equal(20, evidence.GetProperty("totalAmount").GetDecimal());
        var future = await ReadDashboard(admin, "occupancy/history?from=2026-11-26");
        Assert.Equal("Unavailable", future.GetProperty("metadata").GetProperty("dataStatus").GetString());
        var timeline = await ReadDashboard(admin, $"tickets/{ticket.Id}/timeline");
        Assert.DoesNotContain(Data(timeline).EnumerateArray(), x =>
            x.GetProperty("eventType").GetString() is "TicketIssued" or "CustomerPaymentConfirmed");
    }

    private sealed class BrokenDashboardHub : IHubContext<NotificationsHub, IRealtimeNotificationClient>
    {
        public TaskCompletionSource Attempted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IGroupManager Groups => throw new NotSupportedException();
        public IHubClients<IRealtimeNotificationClient> Clients
        {
            get
            {
                Attempted.TrySetResult();
                throw new IOException("Simulated SignalR transport failure");
            }
        }
    }

    [SqlFact]
    public async Task DashboardV2MidnightIssuanceSubscriberHistoryAndFailedDelivery()
    {
        var publisher = new GateFrameSpy();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, publisher: publisher);
        var seed = await fixture.SeedAsync();
        using var admin = await DashboardAdmin(fixture);
        await using var scope = fixture.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NParkDBContext>();
        var changes = scope.ServiceProvider.GetRequiredService<DashboardChanges>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct = timeout.Token;
        var midnight = fixture.Clock.StartOfDayUtc(fixture.Clock.BusinessDate);
        var local = fixture.Clock.LocalNow;
        var plan = PricingScheme.CreateSubscription("Weekly", DurationType.Days, null, null, 0, 7, null);
        var member = ParkingMemberships.Create("Visitor", "111", "ID-111", "TEST 123", "NEW-111", plan,
            local.AddDays(-2), local.AddDays(-1));
        var subscriber = ParkingMemberships.Create("Subscriber", "222", "ID-222", "OLD 222", "OLD-222", plan,
            local.AddDays(-7), local.AddMinutes(-5));
        db.AddRange(plan, member, subscriber);
        await db.SaveChangesAsync(ct);
        await changes.NextAsync(ct);

        var request = new PendingEntryRequest(Guid.NewGuid(), seed.EntryGate, seed.EntryCashier, 54320,
            PriceType.Enter, 0, null, local.Date.AddMinutes(-2), midnight.AddMinutes(-2),
            Guid.NewGuid(), "member", null, null, subscriber);
        var entry = new GateOperation(Guid.NewGuid(), request.TicketId, seed.EntryGate, seed.EntryCashier, 54320,
            GateOperationType.Entry, midnight.AddMinutes(-1), entryRequestId: request.Id);
        request.BeginAttempt(entry.Id);
        entry.BeginDispatch(midnight.AddSeconds(-10));
        Assert.True(entry.Acknowledge(0, midnight.AddTicks(-1)));
        request.RecordAttemptOutcome(entry);
        var ticket = request.Issue(entry, midnight);
        entry.Complete(midnight);
        db.AddRange(request, entry, ticket);
        await db.SaveChangesAsync(ct);
        var hints = await changes.NextAsync(ct);
        Assert.Contains("Traffic", hints);
        Assert.Contains("Overview", hints);
        var yesterday = Data(await ReadDashboard(admin, "traffic/summary?from=2026-11-24&customerType=Subscriber"));
        Assert.Equal(1, yesterday.GetProperty("confirmedEntries").GetInt32());
        Assert.Equal(0, yesterday.GetProperty("issuedTickets").GetInt32());
        var today = Data(await ReadDashboard(admin, "traffic/summary?from=2026-11-25&customerType=Subscriber"));
        Assert.Equal(0, today.GetProperty("confirmedEntries").GetInt32());
        Assert.Equal(1, today.GetProperty("issuedTickets").GetInt32());
        Assert.Equal(1, Total(await ReadDashboard(admin, "tickets?view=Inside&customerType=Visitor&search=TEST123")));
        Assert.Equal(1, Total(await ReadDashboard(admin, $"tickets?view=Inside&membershipId={subscriber.Id}")));
        var trend = Data(await ReadDashboard(admin, "traffic/trends?from=2026-11-24&customerType=Subscriber"));
        var lastHour = trend.GetProperty("points").EnumerateArray().Last();
        Assert.Equal(1, lastHour.GetProperty("confirmedEntries").GetInt32());
        Assert.Equal(1, Total(await Follow(admin, lastHour.GetProperty("entryDrillDown"))));

        var settlement = new ConfirmParkingSettlement(Guid.NewGuid(), seed.EntryCashier, [new PaymentKey("Base", seed.TicketId)], 20);
        (await fixture.SendAsync(settlement, seed.EntryGate, seed.Supervisor, "Supervisor")).ThrowIfFailed();
        var settled = await changes.NextAsync(ct);
        Assert.Contains("Finance", settled);
        Assert.Contains("CashierBalances", settled);
        var broken = new BrokenDashboardHub();
        using var sender = ActivatorUtilities.CreateInstance<DashboardBroadcast>(fixture.Services, broken);
        await sender.StartAsync(ct);
        var payment = Ticket.Create(local, 37, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
        payment.ConfirmBasePayment(seed.EntryCashier, seed.EntryGate, fixture.Clock.UtcNow);
        db.Add(payment);
        await db.SaveChangesAsync(ct);
        await broken.Attempted.Task.WaitAsync(ct);
        await sender.StopAsync(ct);
        var report = await ReadDashboard(admin, "finance/summary");
        Assert.Equal(37, Data(report).GetProperty("totalConfirmedRevenue").GetDecimal());
        Assert.Equal(37, (await Follow(admin, report.GetProperty("navigation").GetProperty("baseRevenue")))
            .GetProperty("totalAmount").GetDecimal());
        Assert.Empty(publisher.Frames);
    }
}
