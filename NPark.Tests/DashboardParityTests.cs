using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.TicketsManagement.Command.CollectDailyTicket;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const string PaymentExplorer = "/api/Finance/payments/explorer";
    private const string SettlementExplorer = "/api/Finance/settlements/explorer";
    private const string BalanceExplorer = "/api/Finance/balances";

    [SqlFact]
    public async Task DashboardParitySanctionsCountOriginalTicketsAndReconcileAfterArchive()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync(true);
        using var admin = await DashboardAdmin(fixture);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.Supervisor);
        using var outside = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        await using var db = fixture.OpenDb();
        var clock = fixture.Clock;
        var first = await db.Set<Ticket>().SingleAsync();
        var second = await fixture.CreateTicketAsync(seed, 15, true);
        var fine = await db.Set<Sanction>().SingleAsync(x => x.Id == seed.CatalogSanctionId);
        var payments = new List<TicketExceedTransaction>();
        for (var i = 0; i < 6; i++)
        {
            var row = TicketExceedTransaction.Create(i < 3 ? first : second, 0, 50, seed.ExitGate, seed.ExitCashier,
                [fine], clock.UtcNow, clock.LocalNow, "parity-" + i, SanctionClassification.Ordinary, null, null, "[]");
            db.Add(row);
            if (i == 4) row.SetSupervisorCollected(seed.Supervisor, clock.LocalNow);
            if (i == 5) db.Entry(row).Property(x => x.PaymentStatus).CurrentValue = SanctionPaymentStatus.Assessed;
            payments.Add(row);
        }
        await db.SaveChangesAsync();
        var batch = Success(await fixture.SendAsync(new ConfirmParkingSettlement(Guid.NewGuid(), seed.ExitCashier,
            [new("Sanction", payments[0].Id), new("Sanction", payments[3].Id)], 100), seed.ExitGate, seed.Supervisor, "Supervisor"));
        var period = $"from=2026-11-25&paymentGateId={seed.ExitGate}&cashierId={seed.ExitCashier}&customerType=Visitor";
        async Task<JsonElement> Summary()
        {
            var report = Data(await ReadDashboard(admin, "finance/summary?" + period));
            var sanctions = report.GetProperty("sanctions");
            Assert.Equal(2, sanctions.GetProperty("ticketsWithConfirmedSanctionsCount").GetInt32());
            Assert.Equal(5, sanctions.GetProperty("confirmedSanctionTransactionsCount").GetInt32());
            Assert.Equal(250, sanctions.GetProperty("totalConfirmedSanctionRevenue").GetDecimal());
            Assert.Equal(125, sanctions.GetProperty("averageSanctionRevenuePerTicket").GetDecimal());
            Assert.Equal(50, sanctions.GetProperty("averageSanctionRevenuePerTransaction").GetDecimal());
            return report;
        }
        await Summary();
        var exit = new GateOperation(Guid.NewGuid(), first.Id, seed.ExitGate, seed.ExitCashier, 54321,
            GateOperationType.Exit, clock.UtcNow, completionMode: GateOperationCompletionMode.Software);
        exit.CompleteSoftwareExit(clock.UtcNow);
        first.CompleteExit(seed.ExitGate, clock.LocalNow);
        db.AddRange(exit, TicketArchive.CreateFromTicket(first, exit.Id));
        db.Remove(first);
        await db.SaveChangesAsync();
        var report = await Summary();
        var sanctions = report.GetProperty("sanctions");
        var tickets = await Follow(admin, sanctions.GetProperty("tickets"));
        Assert.Equal(2, Total(tickets));
        Assert.Equal(5, Total(await Follow(admin, sanctions.GetProperty("transactions"))));
        foreach (var row in Data(tickets).EnumerateArray())
        {
            var page = await Follow(admin, row.GetProperty("payments"));
            Assert.Equal(row.GetProperty("transactionCount").GetInt32(), Total(page));
            Assert.Equal(row.GetProperty("amount").GetDecimal(), page.GetProperty("totalAmount").GetDecimal());
        }
        foreach (var state in sanctions.GetProperty("bySettlementState").EnumerateArray())
        {
            var page = await Follow(admin, state.GetProperty("drillDown"));
            Assert.Equal(state.GetProperty("transactionCount").GetInt32(), Total(page));
            Assert.Equal(state.GetProperty("amount").GetDecimal(), page.GetProperty("totalAmount").GetDecimal());
        }
        foreach (var key in new[] { "topSupervisor", "topSanctionSupervisor", "topCashier" })
        {
            var leader = report.GetProperty(key);
            var page = await Follow(admin, leader.GetProperty("drillDown"));
            Assert.Equal(leader.GetProperty("amount").GetDecimal(), page.GetProperty("totalAmount").GetDecimal());
            Assert.Equal(leader.GetProperty("transactionCount").GetInt32(), Total(page));
        }
        var path = PaymentExplorer + "?view=SanctionTickets&paymentCategory=Sanction&pageSize=1&sortBy=amount&" + period;
        Assert.Equal(first.Id, Data(await ReadDashboard(admin, path))[0].GetProperty("ticketId").GetGuid());
        Assert.Equal(second.Id, Data(await ReadDashboard(admin, path + "&pageNumber=2"))[0].GetProperty("ticketId").GetGuid());
        var empty = await ReadDashboard(supervisor, path + "&pageNumber=3");
        Assert.Empty(Data(empty).EnumerateArray());
        var totals = empty.GetProperty("totals");
        Assert.Equal(2, totals.GetProperty("groupCount").GetInt32());
        Assert.Equal(5, totals.GetProperty("sanctionCount").GetInt32());
        Assert.Equal(250, totals.GetProperty("confirmedRevenue").GetDecimal());
        Assert.Equal(100, totals.GetProperty("settledAmount").GetDecimal());
        Assert.Equal(100, totals.GetProperty("unsettledAmount").GetDecimal());
        Assert.Equal(50, totals.GetProperty("unresolvedAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, (await outside.GetAsync(path)).StatusCode);
        Assert.Equal(JsonValueKind.Null, Data(await ReadDashboard(supervisor, path))[0].GetProperty("ticket").ValueKind);

        var receipt = SettlementExplorer + "?settlementId=" + batch.SettlementId;
        var lines = await ReadDashboard(admin, receipt);
        Assert.Equal(2, Total(lines));
        Assert.Equal(JsonValueKind.Null, lines.GetProperty("totals").GetProperty("confirmedRevenue").ValueKind);
        Assert.Equal(100, lines.GetProperty("totals").GetProperty("receiptAmount").GetDecimal());
        foreach (var row in Data(lines).EnumerateArray())
        {
            Assert.Equal("Sanction", row.GetProperty("source").GetString());
            var id = row.GetProperty("referenceId").GetGuid();
            Assert.Equal(id, row.GetProperty("related").GetProperty("id").GetGuid());
            var ticket = await ReadDashboard(admin, $"tickets/{id}");
            Assert.Equal(id == first.Id ? "ArchivedTicket" : "Ticket", Data(ticket).GetProperty("ticket").GetProperty("recordType").GetString());
            Assert.Equal(1, Total(await Follow(admin, row.GetProperty("payment"))));
            Assert.Equal(seed.ExitCashier, row.GetProperty("cashier").GetProperty("id").GetGuid());
            Assert.Equal(seed.Supervisor, row.GetProperty("supervisor").GetProperty("id").GetGuid());
            Assert.Equal(seed.ExitGate, row.GetProperty("gate").GetProperty("id").GetGuid());
        }
        Assert.Equal(0, Total(await ReadDashboard(outside, receipt)));
        foreach (var row in Data(await ReadDashboard(supervisor, receipt)).EnumerateArray())
        {
            foreach (var key in new[] { "related", "gate", "cashier", "supervisor", "entryRequest" })
                Assert.Equal(JsonValueKind.Null, row.GetProperty(key).ValueKind);
            Assert.Equal(1, Total(await Follow(supervisor, row.GetProperty("payment"))));
        }
    }

    [SqlFact]
    public async Task DashboardParityDailyCollectionKeepsLegacyEligibilitySeparateFromRevenue()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync();
        using var admin = await DashboardAdmin(fixture);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        using var other = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.Supervisor);
        await using var db = fixture.OpenDb();
        var clock = fixture.Clock;
        var paid = await fixture.CreateTicketAsync(seed, 30, true);
        Ticket Historical(int days, Guid? cashier)
        {
            var t = Ticket.Create(clock.LocalNow.AddDays(days), 12, seed.EntryGate, seed.EntryCashier,
                clock.BusinessDate.AddDays(days), PriceType.Enter);
            var entry = db.Add(t);
            entry.Property(x => x.IsCashierCollected).CurrentValue = true;
            entry.Property(x => x.BasePaymentStatus).CurrentValue = BasePaymentStatus.Legacy;
            entry.Property(x => x.BasePaymentGateId).CurrentValue = seed.EntryGate;
            entry.Property(x => x.BasePaymentCashierId).CurrentValue = cashier;
            return t;
        }
        var eligible = Historical(0, seed.EntryCashier);
        Historical(-1, seed.EntryCashier);
        await db.SaveChangesAsync();
        var preview = Success(await fixture.SendAsync(new PreviewParkingSettlement(seed.EntryCashier, [new("Base", eligible.Id)]),
            seed.EntryGate, seed.Supervisor, "Supervisor"));
        var old = Assert.Single(preview.Items);
        Assert.True(preview.Eligible && old.LegacyDate);
        Assert.Null(old.PaymentConfirmedAtUtc);
        Assert.Null(old.BusinessDate);
        Assert.Equal("Enter", old.PricingMode);
        var current = await ReadDashboard(supervisor, BalanceExplorer);
        Assert.Equal(1, Total(current));
        Assert.Equal(4, current.GetProperty("totals").GetProperty("transactionCount").GetInt32());
        Assert.Equal(74, current.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.GetAsync(BalanceExplorer + "?from=2026-11-25")).StatusCode);
        const string day = BalanceExplorer + "?view=Period&from=2026-11-25";
        Assert.Equal(30, (await ReadDashboard(admin, day)).GetProperty("totalAmount").GetDecimal());
        const string collect = "/api/Ticket/CollectDailyTickets";
        Assert.Equal(HttpStatusCode.Conflict, (await other.PostAsJsonAsync(collect, new CollectDailyTicketCommand())).StatusCode);
        var response = await supervisor.PostAsJsonAsync(collect, new CollectDailyTicketCommand());
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<CollectDailyTicketResponse>();
        Assert.Equal(42, result!.TotalPriceCollected);
        Assert.Equal(2, result.TotalTicketsCollected);
        Assert.Equal(HttpStatusCode.Conflict, (await supervisor.PostAsJsonAsync(collect, new CollectDailyTicketCommand())).StatusCode);
        var lines = Data(await ReadDashboard(admin, SettlementExplorer + "?settlementId=" + result.TransactionId));
        var legacy = lines.EnumerateArray().Single(x => x.GetProperty("referenceId").GetGuid() == eligible.Id);
        Assert.Equal("MissingConfirmation", legacy.GetProperty("dateQuality").GetString());
        Assert.Equal("Enter", legacy.GetProperty("pricingMode").GetString());
        Assert.Equal(JsonValueKind.Null, legacy.GetProperty("businessDate").ValueKind);
        Assert.Null((await db.Set<Ticket>().AsNoTracking().SingleAsync(x => x.Id == eligible.Id)).BasePaymentConfirmedAtUtc);
        var dated = Data(await ReadDashboard(supervisor, PaymentExplorer + "?ticketId=" + paid.Id))[0];
        Assert.Equal("Enter", dated.GetProperty("pricingMode").GetString());
        Assert.Equal("2026-11-25", dated.GetProperty("businessDate").GetString());
        Assert.Equal("Confirmed", dated.GetProperty("dateQuality").GetString());
        var period = await ReadDashboard(supervisor, day);
        Assert.Equal(30, period.GetProperty("totals").GetProperty("settledAmount").GetDecimal());
        Assert.Equal(1, Total(await Follow(supervisor, Data(period)[0].GetProperty("drillDown"))));
        Assert.Equal(32, (await ReadDashboard(supervisor, BalanceExplorer)).GetProperty("totalAmount").GetDecimal());
        Historical(0, null);
        await db.SaveChangesAsync();
        var denied = await fixture.SendAsync(new CollectDailyTicketCommand(), seed.EntryGate, seed.Supervisor, "Supervisor");
        Assert.Equal("Ticket.DuplicateHistory", Assert.Single(denied.Errors).Code);
        var review = await ReadDashboard(supervisor, BalanceExplorer + "?missingCashier=true&ambiguous=true");
        Assert.Equal(12, (await Follow(supervisor, Data(review)[0].GetProperty("drillDown"))).GetProperty("totalAmount").GetDecimal());
        Assert.Equal(1, await db.Set<TicketCollectionTransaction>().CountAsync());

        // A historical exit-priced archive uses its local exit date even if it entered yesterday.
        var archiveTicket = Ticket.Create(clock.LocalNow.AddDays(-1), 19, seed.EntryGate, seed.EntryCashier,
            clock.BusinessDate, PriceType.Exit);
        archiveTicket.CompleteExit(seed.ExitGate, clock.LocalNow);
        var archive = TicketArchive.CreateFromTicket(archiveTicket, Guid.NewGuid());
        var saved = db.Add(archive);
        saved.Property(x => x.ExitOperationId).CurrentValue = null;
        saved.Property(x => x.IsCashierCollected).CurrentValue = true;
        saved.Property(x => x.BasePaymentStatus).CurrentValue = BasePaymentStatus.Legacy;
        saved.Property(x => x.BasePaymentGateId).CurrentValue = seed.ExitGate;
        saved.Property(x => x.BasePaymentCashierId).CurrentValue = seed.ExitCashier;
        await db.SaveChangesAsync();
        var archived = Success(await fixture.SendAsync(new CollectDailyTicketCommand(), seed.ExitGate, seed.Supervisor, "Supervisor"));
        Assert.Equal(19, archived.TotalPriceCollected);
        Assert.Equal(archive.Id, Assert.Single(archived.TicketCollectDetails).TicketNumber);
        Assert.Equal(0, Total(await ReadDashboard(other, day)));
    }

    [SqlFact]
    public async Task DashboardParityHistoricalReceiptsAndMissingGroupKeys()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync();
        using var admin = await DashboardAdmin(fixture);
        await using var db = fixture.OpenDb();
        var clock = fixture.Clock;
        var absent = Ticket.Create(clock.LocalNow, 12, seed.EntryGate, seed.EntryCashier, clock.BusinessDate, PriceType.Enter);
        absent.ConfirmBasePayment(seed.EntryCashier, seed.EntryGate, clock.UtcNow);
        var batch = TicketCollectionTransaction.Create(TicketCollectionTransactionType.EnterTickets,
            seed.EntryGate, seed.Supervisor, clock.LocalNow);
        batch.AddTicket(TicketCollectionTransactionTicket.CreateFromTicket(batch.Id, absent));
        batch.BuildLinesFromTickets();
        db.Add(batch);
        var missing = Ticket.Create(clock.LocalNow, 11, seed.EntryGate, seed.EntryCashier, clock.BusinessDate, PriceType.Enter);
        missing.ConfirmBasePayment(seed.EntryCashier, seed.EntryGate, clock.UtcNow);
        var entry = db.Add(missing);
        entry.Property(x => x.BasePaymentGateId).CurrentValue = null;
        entry.Property(x => x.BasePaymentCashierId).CurrentValue = null;
        await db.SaveChangesAsync();
        await fixture.CreateTicketAsync(seed, 18, true);
        await fixture.CreateTicketAsync(seed, 22, true);
        var receipts = await ReadDashboard(admin, SettlementExplorer + "?view=Receipts");
        var receipt = Assert.Single(Data(receipts).EnumerateArray());
        Assert.Equal(JsonValueKind.Null, receipt.GetProperty("includedPayments").ValueKind);
        var lines = await Follow(admin, receipt.GetProperty("drillDown"));
        Assert.Equal(12, lines.GetProperty("totalAmount").GetDecimal());
        var line = Assert.Single(Data(lines).EnumerateArray());
        Assert.Equal(JsonValueKind.Null, line.GetProperty("related").ValueKind);
        Assert.Equal(JsonValueKind.Null, line.GetProperty("payment").ValueKind);
        Assert.Contains("PaymentSourceUnavailable", lines.GetProperty("metadata").GetProperty("warnings").ToString());
        var summary = await ReadDashboard(admin, "finance/summary");
        var groups = await Follow(admin, summary.GetProperty("navigation").GetProperty("periodByCashier"));
        Assert.Equal(2, Total(groups));
        Assert.Equal(3, groups.GetProperty("totals").GetProperty("transactionCount").GetInt32());
        foreach (var group in Data(groups).EnumerateArray())
        {
            var page = await Follow(admin, group.GetProperty("drillDown"));
            Assert.Equal(group.GetProperty("transactionCount").GetInt32(), Total(page));
            Assert.Equal(group.GetProperty("totalAmount").GetDecimal(), page.GetProperty("totalAmount").GetDecimal());
        }
        var empty = await ReadDashboard(admin, BalanceExplorer + "?view=Period&from=2026-11-25&pageSize=1&pageNumber=3");
        Assert.Empty(Data(empty).EnumerateArray());
        Assert.Equal(51, empty.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(groups.GetProperty("totals").ToString(), empty.GetProperty("totals").ToString());
        Assert.Equal(71, (await ReadDashboard(admin, BalanceExplorer)).GetProperty("totalAmount").GetDecimal());
        var traffic = await ReadDashboard(admin, $"traffic/summary?gateId={seed.EntryGate}&customerType=Visitor");
        Assert.Equal(1, Data(traffic).GetProperty("insideBeforePeriod").GetInt32());
        Assert.Equal(1, Total(await Follow(admin, traffic.GetProperty("navigation").GetProperty("insideBeforePeriod"))));
        var gates = Data(await ReadDashboard(admin, "gates/summary"));
        var busiest = gates.GetProperty("busiestGate");
        Assert.Equal(busiest.GetProperty("movementCount").GetInt32(), Total(await Follow(admin, busiest.GetProperty("entries"))) +
            Total(await Follow(admin, busiest.GetProperty("exits"))));
        foreach (var gate in gates.GetProperty("gates").EnumerateArray())
            foreach (var revenue in gate.GetProperty("revenue").EnumerateArray())
            {
                var page = await Follow(admin, revenue.GetProperty("drillDown"));
                Assert.Equal(revenue.GetProperty("count").GetInt32(), Total(page));
                Assert.Equal(revenue.GetProperty("amount").GetDecimal(), page.GetProperty("totalAmount").GetDecimal());
                foreach (var collector in revenue.GetProperty("supervisors").EnumerateArray())
                    Assert.Equal(collector.GetProperty("amount").GetDecimal(),
                        (await Follow(admin, collector.GetProperty("drillDown"))).GetProperty("totalAmount").GetDecimal());
            }
    }
}
