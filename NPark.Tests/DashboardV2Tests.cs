using System.Net;
using NPark.Application.Feature.Finance;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const string Dashboard = "/api/Dashboard/v2/";
    private static async Task<HttpClient> DashboardAdmin(Fixture fixture)
    {
        await using var db = fixture.OpenDb();
        var user = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        return await fixture.CreateHttpClientAsync(null, user.Id);
    }

    private static async Task<JsonElement> ReadDashboard(HttpClient client, string path)
    {
        var response = await client.GetAsync(path.StartsWith('/') ? path : Dashboard + path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{path} {response.StatusCode} {body[..Math.Min(1200, body.Length)]}");
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.Clone();
    }

    [SqlFact]
    public async Task DashboardV2EndpointsAndPermissions()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync();
        using var admin = await DashboardAdmin(fixture);
        using var anon = fixture.AnonymousClient();
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync(Dashboard + "overview")).StatusCode);
        foreach (var path in new[] { "finance/summary", $"gates/{seed.ExitGate}", $"tickets/{seed.TicketId}", "activity" })
            Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(Dashboard + path)).StatusCode);
        var errors = new List<string>();
        foreach (var path in new[]
        {
            "overview", "traffic/summary", "finance/summary", "memberships/summary", "gates/summary",
            "traffic/trends", "traffic/heatmap", "occupancy/history", "finance/trends", "memberships/analytics",
            "tickets?view=Inside", "entry-requests", "gate-operations", "memberships", "alerts", "activity",
            $"tickets/{seed.TicketId}", $"tickets/{seed.TicketId}/timeline", $"gates/{seed.ExitGate}",
            "/api/Finance/payments/explorer", "/api/Finance/settlements/explorer", "memberships?view=Renewal",
            "tickets?view=ConfirmedEntries&hourOfDay=10&weekday=Monday",
            $"/api/User/{seed.EntryCashier}/financial-profile"
        })
        {
            try
            {
                var json = await ReadDashboard(admin, path);
                Assert.Equal("Africa/Cairo", json.GetProperty("metadata").GetProperty("businessTimeZone").GetString());
            }
            catch (Exception error) { errors.Add(path + " " + error.Message); }
        }
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
        foreach (var path in new[] { "tickets?pageSize=101", "tickets?view=Active&from=2026-01-01",
            "tickets?sortBy=bad", "entry-requests?status=No", "traffic/summary?from=2026-01-01&to=2028-01-01" })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(Dashboard + path)).StatusCode);
        foreach (var filter in new[] { "missingCashier=true&cashierId=" + seed.EntryCashier,
            "missingPaymentGate=true&paymentGateId=" + seed.EntryGate, "office=true&paymentCategory=Base",
            "undated=true&from=2026-11-24", "badFilter=true", "pageSize=0", "cashierId=&cashierId=" })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync("/api/Finance/payments/explorer?" + filter)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(Dashboard + "tickets/" + Guid.NewGuid())).StatusCode);
        foreach (var path in new[] { "/api/Dashboard", "/api/Finance/employees", "/api/Finance/payments", "/api/Finance/unsettled" })
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(path)).StatusCode);
        Assert.Equal(20, (await ReadDashboard(admin, "/api/Finance/balances")).GetProperty("data")[0].GetProperty("totalAmount").GetDecimal());
    }

    private static int Total(JsonElement page) => page.GetProperty("pagination").GetProperty("totalItems").GetInt32();
    private static JsonElement Data(JsonElement response) => response.GetProperty("data");

    private static Task<JsonElement> Follow(HttpClient client, JsonElement link)
    {
        var path = link.GetProperty("resource").GetString() switch
        {
            "Tickets" => "tickets",
            "EntryRequests" => "entry-requests",
            "GateOperations" => "gate-operations",
            "Memberships" => "memberships",
            "EmployeeBalances" => "/api/Finance/balances",
            "Payments" => "/api/Finance/payments/explorer",
            "Settlements" => "/api/Finance/settlements/explorer",
            _ => throw new InvalidOperationException(link.ToString())
        };
        var query = link.GetProperty("filters").EnumerateObject()
            .Where(p => p.Value.ValueKind != JsonValueKind.Null)
            .Select(p => p.Name + "=" + Uri.EscapeDataString(p.Value.ToString()));
        return ReadDashboard(client, path + "?" + string.Join("&", query));
    }

    [SqlFact]
    public async Task DashboardV2LastSlotIsEnforcedAcrossEntrances()
    {
        var actor = Guid.NewGuid();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120,
            entranceSettings: EntranceSettings(actor));
        var seed = await fixture.SeedAsync(true);
        var other = await AnotherEntranceAsync(fixture);
        await ConfigureEntranceAsync(fixture, seed, actor, PriceType.Exit);
        await using var db = fixture.OpenDb();
        var config = await db.Set<ParkingSystemConfiguration>().SingleAsync();
        db.Entry(config).Property(x => x.AllowedParkingSlots).CurrentValue = 2;
        await db.SaveChangesAsync();
        async Task<string> Admit(Guid gateId, Guid cashier, string plate)
        {
            var command = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), VehicleNumber = plate };
            var result = await fixture.SendAsync(command, gateId, cashier, "EntranceCashier");
            return result.IsSuccess ? "Admitted" : result.Errors.Single().Code;
        }
        var results = await Task.WhenAll(Admit(seed.EntryGate, seed.EntryCashier, "A 991"),
            Admit(other.Gate, other.Cashier, "B 992"));
        Assert.Contains("Admitted", results);
        Assert.Contains("ParkingFull", results);
        Assert.Equal(1, await db.PendingEntryRequests.CountAsync(x => x.ResourcesReserved));
        using var admin = await DashboardAdmin(fixture);
        var overview = await ReadDashboard(admin, "overview");
        var capacity = Data(overview).GetProperty("capacity");
        Assert.Equal(1, capacity.GetProperty("availablePhysicalSpaces").GetInt32());
        Assert.Equal(1, capacity.GetProperty("reservedEntrySlots").GetInt32());
        Assert.Equal(2, capacity.GetProperty("occupiedAndReservedSlots").GetInt32());
        Assert.Equal(0, capacity.GetProperty("availableAdmissionSlots").GetInt32());
        Assert.Equal(1, Total(await Follow(admin, overview.GetProperty("navigation").GetProperty("reservedEntrySlots"))));
    }

    [SqlFact]
    public async Task DashboardV2LifecycleAndPaymentContinuity()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync();
        using var client = await DashboardAdmin(fixture);
        await using var db = fixture.OpenDb();
        var now = fixture.Clock.UtcNow;
        var gate = seed.EntryGate;
        var user = seed.EntryCashier;
        var request = new PendingEntryRequest(Guid.NewGuid(), gate, user, 54320, PriceType.Enter, 15, null,
            fixture.Clock.LocalNow.AddHours(-5), now.AddMinutes(-3), Guid.NewGuid(), "test", "AA 99", null, null);
        GateOperation Attempt(byte code)
        {
            var op = new GateOperation(Guid.NewGuid(), request.TicketId, gate, user, 54320, GateOperationType.Entry,
                now.AddMinutes(-2), entryRequestId: request.Id);
            request.BeginAttempt(op.Id);
            op.BeginDispatch(now.AddMinutes(-1));
            op.MarkPublished(now.AddSeconds(-59));
            Assert.True(op.Acknowledge(code, now.AddSeconds(-58)));
            request.RecordAttemptOutcome(op);
            db.Add(op);
            return op;
        }
        db.Add(request);
        var failed = Attempt(1);
        await db.SaveChangesAsync();
        async Task CheckState(int inside, int paid, int active)
        {
            var overview = Data(await ReadDashboard(client, "overview?from=2022-01-01"));
            Assert.Equal(0, overview.GetProperty("capacity").GetProperty("reservedEntrySlots").GetInt32());
            Assert.Equal(inside, overview.GetProperty("capacity").GetProperty("vehiclesInside").GetInt32());
            Assert.Equal(inside, Total(await ReadDashboard(client, "tickets?view=Inside&pageSize=1")));
            Assert.Equal(active, Total(await ReadDashboard(client, "tickets?view=Active")));
            Assert.Equal(paid, Total(await ReadDashboard(client, "entry-requests?view=PaidUnissued")));
            Assert.Equal(paid, overview.GetProperty("operations").GetProperty("paidUnissuedEntries").GetInt32());
            var finance = Data(await ReadDashboard(client, "finance/summary"));
            Assert.Equal(15, finance.GetProperty("totalConfirmedRevenue").GetDecimal());
            Assert.Equal(15, (await ReadDashboard(client, "/api/Finance/payments/explorer?from=2026-11-25")).GetProperty("totalAmount").GetDecimal());
        }
        await CheckState(1, 1, 1);
        Assert.Equal("Failed", Data(await ReadDashboard(client, $"gate-operations/{failed.Id}")).GetProperty("status").GetString());
        Assert.Equal("AttemptFailed", Data(await ReadDashboard(client, $"entry-requests/{request.Id}")).GetProperty("status").GetString());
        var entry = Attempt(0);
        await db.SaveChangesAsync();
        await CheckState(2, 1, 1);
        Assert.Equal(1, Total(await ReadDashboard(client, "tickets?view=Inside&search=aA99")));
        Assert.Equal(1, Total(await ReadDashboard(client, "entry-requests?view=AcknowledgedAwaitingIssuance")));
        var ticket = request.Issue(entry, now);
        entry.Complete(now);
        db.Add(ticket);
        async Task VerifyTransition(int expectedInside)
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await db.SaveChangesAsync();
            var vehicleRead = ReadDashboard(client, "tickets?view=Inside");
            var moneyRead = ReadDashboard(client, "finance/summary");
            await Task.Delay(75);
            await transaction.CommitAsync();
            Assert.Equal(expectedInside, Total(await vehicleRead));
            Assert.Equal(15, Data(await moneyRead).GetProperty("totalConfirmedRevenue").GetDecimal());
        }
        await VerifyTransition(2);
        await CheckState(2, 0, 2);
        Assert.Equal(1, Total(await ReadDashboard(client, "tickets?view=Issued")));
        var exit = new GateOperation(Guid.NewGuid(), ticket.Id, seed.ExitGate, seed.ExitCashier, 54321, GateOperationType.Exit, now);
        exit.BeginDispatch(now);
        db.Add(exit);
        async Task CheckExitLink(string key)
        {
            var summary = await ReadDashboard(client, "overview");
            var operations = await Follow(client, summary.GetProperty("navigation").GetProperty(key));
            Assert.Equal(Data(summary).GetProperty("operations").GetProperty(key).GetInt32(), Total(operations));
            Assert.Equal(exit.Id, Assert.Single(Data(operations).EnumerateArray()).GetProperty("id").GetGuid());
        }
        await db.SaveChangesAsync();
        await CheckExitLink("pendingExits");
        exit.Acknowledge(0, now.AddSeconds(2));
        time.Advance(TimeSpan.FromMinutes(1));
        await db.SaveChangesAsync();
        await CheckExitLink("exitsAwaitingArchive");
        var waiting = await ReadDashboard(client, "overview");
        Assert.Equal(1, Data(waiting).GetProperty("operations").GetProperty("awaitingPersistence").GetInt32());
        Assert.Equal(1, Total(await Follow(client, waiting.GetProperty("navigation").GetProperty("awaitingPersistence"))));
        await CheckState(1, 0, 2);
        Assert.Equal(1, Total(await ReadDashboard(client, "tickets?view=ExitAwaitingArchive")));
        ticket.CompleteExit(seed.ExitGate, fixture.Clock.ToBusinessTime(exit.AcknowledgedAtUtc!.Value));
        exit.Complete(fixture.Clock.UtcNow);
        db.Add(TicketArchive.CreateFromTicket(ticket, exit.Id));
        db.Remove(ticket);
        await VerifyTransition(1);
        await CheckState(1, 0, 1);
        var detail = Data(await ReadDashboard(client, $"tickets/{request.TicketId}"));
        Assert.Equal("ArchivedTicket", detail.GetProperty("ticket").GetProperty("recordType").GetString());
        var receipt = Success(await fixture.SendAsync(new ConfirmParkingSettlement(Guid.NewGuid(), user,
            [new("Base", request.TicketId)], 15), gate, seed.Supervisor, "Supervisor"));
        Assert.Equal("Enter", Assert.Single(receipt.Items).PricingMode);
        var line = Assert.Single(Data(await ReadDashboard(client, SettlementExplorer + "?settlementId=" + receipt.SettlementId)).EnumerateArray());
        Assert.Equal("Archive", line.GetProperty("source").GetString());
        Assert.Equal(request.Id, line.GetProperty("entryRequest").GetProperty("id").GetGuid());
        Assert.Equal(request.TicketId, line.GetProperty("related").GetProperty("id").GetGuid());
        var timeline = Data(await ReadDashboard(client, $"tickets/{request.TicketId}/timeline")).EnumerateArray().ToArray();
        Assert.Contains(timeline, x => x.GetProperty("eventType").GetString() == "GateFailed");
        Assert.Contains(timeline, x => x.GetProperty("eventType").GetString() == "TicketArchived");
        var traffic = Data(await ReadDashboard(client, "traffic/summary"));
        Assert.Equal(1, traffic.GetProperty("duration").GetProperty("averageMinutes").GetDouble(), 4);
        var historyPage = await ReadDashboard(client, "occupancy/history");
        var history = Data(historyPage);
        foreach (var key in new[] { "opening", "peak", "closing" })
            Assert.Equal(history.GetProperty(key).GetInt32(), Total(await Follow(client, historyPage.GetProperty("navigation").GetProperty(key))));
        Assert.Equal(1, history.GetProperty("opening").GetInt32());
        Assert.Equal(2, history.GetProperty("peak").GetInt32());
        Assert.Equal(1, history.GetProperty("closing").GetInt32());
        Assert.Equal(JsonValueKind.Null, history.GetProperty("historicalCapacity").ValueKind);
        Assert.Equal(2, Total(await ReadDashboard(client, $"tickets?view=Inside&asOfUtc={now:O}")));
        var gates = Data(await ReadDashboard(client, "gates/summary")).GetProperty("gates")[0];
        Assert.Equal(50, gates.GetProperty("hardware").GetProperty("successRate").GetDecimal());
        Assert.Equal(2000, gates.GetProperty("latency").GetProperty("averageMs").GetDouble());
        var links = Data(await ReadDashboard(client, "alerts")).EnumerateArray().ToList();
        var failure = links.Single(x => x.GetProperty("alertType").GetString() == "GateFailed");
        Assert.Equal("Historical", failure.GetProperty("classification").GetString());
        Assert.Equal(failed.Id, failure.GetProperty("drillDown").GetProperty("id").GetGuid());
        Assert.Equal(1, Total(await ReadDashboard(client, "gate-operations?dateBasis=Outcome&status=Failed&from=2026-11-25")));
    }

    [SqlFact]
    public async Task DashboardV2SettlementAndMembershipCohorts()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync();
        using var admin = await DashboardAdmin(fixture);
        await using var db = fixture.OpenDb();
        var command = new ConfirmParkingSettlement(Guid.NewGuid(), seed.EntryCashier, [new PaymentKey("Base", seed.TicketId)], 20);
        (await fixture.SendAsync(command, seed.EntryGate, seed.Supervisor, "Supervisor")).ThrowIfFailed();
        (await fixture.SendAsync(command, seed.EntryGate, seed.Supervisor, "Supervisor")).ThrowIfFailed();
        var paid = PricingScheme.CreateSubscription("Daily", DurationType.Days, null, null, 25, 1, null);
        var free = PricingScheme.CreateSubscription("Free", DurationType.Days, null, null, 0, 1, null);
        var local = fixture.Clock.LocalNow;
        var member = ParkingMemberships.Create("Member", "123", "private", "AA 12", "secret", paid, local, local.AddDays(1));
        db.AddRange(paid, free, member);
        await db.SaveChangesAsync();
        foreach (var plan in new[] { null, paid, free })
        {
            db.Add(MembershipHistory.Record(member, Guid.NewGuid(), "test", seed.EntryCashier, "Cashier", null,
                fixture.Clock.UtcNow, local, plan));
            await db.SaveChangesAsync();
        }
        var report = Data(await ReadDashboard(admin, "finance/summary"));
        Assert.Equal(50, report.GetProperty("totalConfirmedRevenue").GetDecimal());
        Assert.Equal(50, report.GetProperty("officePayments").GetDecimal());
        Assert.Equal(20, report.GetProperty("settlementActivity").GetProperty("amount").GetDecimal());
        Assert.Equal(20, (await ReadDashboard(admin, "/api/Finance/settlements/explorer?from=2026-11-25")).GetProperty("totalAmount").GetDecimal());
        var prior = Data(await ReadDashboard(admin, "finance/summary?from=2026-11-24"));
        Assert.Equal(20, prior.GetProperty("paymentCohort")[0].GetProperty("amount").GetDecimal());
        Assert.Equal(0, prior.GetProperty("settlementActivity").GetProperty("amount").GetDecimal());
        Assert.Equal(1, Total(await ReadDashboard(admin, "memberships?view=ExpiringWithin7Days")));
        Assert.Equal(2, Total(await ReadDashboard(admin, "memberships?view=Renewal&pageSize=1")));
        var summary = Data(await ReadDashboard(admin, "memberships/summary"));
        Assert.Equal(2, summary.GetProperty("period").GetProperty("lifecycle")[1].GetProperty("count").GetInt32());
        Assert.Equal(1, summary.GetProperty("period").GetProperty("lifecycle")[1].GetProperty("paymentCount").GetInt32());
        Assert.Equal(1, report.GetProperty("membershipPayments").GetProperty("creationCount").GetInt32());
        Assert.Equal(1, report.GetProperty("membershipPayments").GetProperty("renewalCount").GetInt32());
        using var office = await fixture.CreateHttpClientAsync(null, seed.Supervisor);
        var officeReport = await ReadDashboard(office, BalanceExplorer + "?view=Period&from=2026-11-25");
        Assert.Equal("Office", officeReport.GetProperty("metadata").GetProperty("accessScope").GetString());
        Assert.Equal(2, officeReport.GetProperty("totals").GetProperty("membershipCount").GetInt32());
        Assert.Equal(2, Total(await Follow(office, Data(officeReport)[0].GetProperty("drillDown"))));
        var employee = await db.Set<User>().SingleAsync(x => x.Id == seed.EntryCashier);
        var creation = await db.Set<MembershipTransaction>().SingleAsync(x => x.TransactionType == MembershipAction.Creation);
        db.Add(MembershipSettlement.Confirm(Guid.NewGuid(), new string('a', 64), seed.Supervisor, "Supervisor",
            null, employee, fixture.Clock.UtcNow, fixture.Clock.BusinessDate, [creation]));
        await db.SaveChangesAsync();
        var states = Data(await ReadDashboard(admin, "finance/summary")).GetProperty("membershipPayments").GetProperty("bySettlementState");
        foreach (var state in states.EnumerateArray())
            Assert.Equal(state.GetProperty("amount").GetDecimal(), (await Follow(admin, state.GetProperty("drillDown"))).GetProperty("totalAmount").GetDecimal());
        Assert.Equal(25, states[0].GetProperty("amount").GetDecimal());
        Assert.Equal(25, states[1].GetProperty("amount").GetDecimal());
        var fee = Data(await ReadDashboard(admin, SettlementExplorer + "?paymentCategory=Membership"))[0];
        Assert.Equal(member.Id, fee.GetProperty("related").GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, fee.GetProperty("pricingMode").ValueKind);
        var detail = await ReadDashboard(admin, $"memberships/{member.Id}");
        Assert.DoesNotContain("secret", detail.ToString());
        Assert.DoesNotContain("private", detail.ToString());
        var planRows = Data(await ReadDashboard(admin, "memberships/analytics")).GetProperty("breakdown").EnumerateArray();
        Assert.Equal(50, planRows.Single(x => x.GetProperty("pricingSchemeId").GetGuid() == paid.Id).GetProperty("confirmedRevenue").GetDecimal());
        await ReadDashboard(admin, "activity");
        await ReadDashboard(admin, "finance/trends");
    }
}
