using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private async Task<DashboardResponse?> Employee(Guid id)
    {
        var user = await Rows<User>().Where(x => x.Id == id)
            .Select(x => new { x.Id, x.Name, x.RoleId, role = x.Role.NameEn }).SingleOrDefaultAsync(ct);
        if (user == null) return null;
        nav["payments"] = Link("Payments", new MoneyFilters(CashierId: id));
        nav["outstanding"] = Link("Payments", new MoneyFilters(CashierId: id, SettlementStatus: SettlementState.Unsettled));
        nav["balances"] = Link("EmployeeBalances", new MoneyFilters(CashierId: id));
        nav["supervised"] = Link("Settlements", new MoneyFilters(SupervisorId: id));
        var payments = Payments().Where(x => x.CashierId == id);
        quality = await Quality(payments);
        var groups = await payments.GroupBy(x => x.SettlementStatus)
            .Select(g => new { g.Key, N = g.Count(), Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var open = groups.SingleOrDefault(x => x.Key == SettlementState.Unsettled);
        var receipts = await SettlementLines().Where(x => x.SupervisorId == id).SumAsync(x => x.Amount, ct);
        nav["confirmedRevenue"] = nav["transactionCount"] = nav["payments"];
        nav["outstandingCount"] = nav["outstandingAmount"] = nav["outstanding"];
        nav["supervisorReceipts"] = nav["supervised"];
        nav["settledAmount"] = nav["settled"] = Link("Payments", new MoneyFilters(CashierId: id, SettlementStatus: SettlementState.Settled));
        nav["unresolvedAmount"] = nav["unresolved"] = Link("Payments", new MoneyFilters(CashierId: id, SettlementStatus: SettlementState.Unresolved));
        scope = "AllDates";
        return Reply(new FinancialProfile(user.Id, user.Name, user.RoleId, user.role, groups.Sum(x => x.N),
            groups.Sum(x => x.Amount), open?.N ?? 0, open?.Amount ?? 0,
            groups.Where(x => x.Key == SettlementState.Settled).Sum(x => x.Amount),
            groups.Where(x => x.Key == SettlementState.Unresolved).Sum(x => x.Amount), receipts));
    }

    // Do not derive receipts from current ticket prices or classify a supervisor as the cashier.
    private IQueryable<Money> Payments()
    {
        var canonical = sources.Query(parking: financeActor?.Parking ?? true, membership: financeActor?.Membership ?? true,
            paymentGate: financeActor?.GateId ?? f.PaymentGateId);
        return from p in canonical
               join b in Rows<TicketCollectionTransaction>() on p.SettlementId equals b.Id into batches
               from batch in batches.DefaultIfEmpty()
               join s in Rows<MembershipSettlement>() on p.SettlementId equals s.Id into receipts
               from receipt in receipts.DefaultIfEmpty()
               join m in Rows<MembershipTransaction>() on p.SourceRecordId equals m.Id into fees
               from fee in fees.DefaultIfEmpty()
               join r in Rows<PendingEntryRequest>() on p.ReferenceId equals r.TicketId into entries
               from entry in entries.DefaultIfEmpty()
               select new Money
               {
                   SourceRecordId = p.SourceRecordId,
                   Category = p.Category,
                   Source = p.Source,
                   ReferenceId = p.ReferenceId,
                   CashierId = p.EmployeeUserId,
                   PaymentGateId = p.GateId,
                   SupervisorId = p.Category == PaymentCategory.Membership ? (Guid?)receipt.SupervisorUserId :
                       (Guid?)batch.CollectedBy ?? p.SupervisorId,
                   SettlementId = p.SettlementId,
                   SettlementStatus = !p.Settled ? SettlementState.Unsettled :
                       p.SettlementId == null ? SettlementState.Unresolved : SettlementState.Settled,
                   ConfirmedAtUtc = p.ConfirmedUtc,
                   SettledAtUtc = p.Category == PaymentCategory.Membership ? (DateTime?)receipt.SettledAtUtc : batch.SettledAtUtc,
                   Amount = p.Amount,
                   Ambiguous = p.Ambiguous,
                   Unattributed = p.EmployeeUserId == null || p.GateId == null && p.Category != PaymentCategory.Membership,
                   Office = p.Category == PaymentCategory.Membership && p.GateId == null,
                   CustomerType = p.Subscriber ? CustomerKind.Subscriber : CustomerKind.Visitor,
                   Action = p.Category == PaymentCategory.Membership ? fee.TransactionType : null,
                   PricingSchemeId = p.Category == PaymentCategory.Membership ? fee.History.PricingSchemeId : null,
                   EntryRequestId = p.Category == PaymentCategory.Membership ? null : (Guid?)entry.Id
               };
    }

    // Use the immutable receipt lines, even if a legacy source is no longer present.
    private IQueryable<Money> SettlementLines() => db.Database.SqlQueryRaw<Money>("""
        SELECT d.SourceRecordId, d.TicketIdSnapshot ReferenceId, d.FinancialItemType Category,
            CASE WHEN r.Status<>4 THEN 0 ELSE NULL END Source,
            d.ResponsibleUserId CashierId, b.GateId PaymentGateId, b.CollectedBy SupervisorId,
            b.Id SettlementId, 0 SettlementStatus, d.PaymentConfirmedAtUtc ConfirmedAtUtc,
            COALESCE(b.SettledAtUtc, CAST(b.CollectedAt AT TIME ZONE 'Egypt Standard Time' AT TIME ZONE 'UTC' AS datetime2)) SettledAtUtc,
            d.AmountCollected Amount, CAST(0 AS bit) Ambiguous,
            CAST(IIF(d.ResponsibleUserId IS NULL,1,0) AS bit) Unattributed, CAST(0 AS bit) Office,
            IIF(d.IsSubscriber=1,1,0) CustomerType, NULL [Action], NULL PricingSchemeId, r.Id EntryRequestId
        FROM TicketCollectionTransactionTickets d
        JOIN TicketCollectionTransactions b ON b.Id=d.TicketCollectionTransactionId
        LEFT JOIN PendingEntryRequests r ON r.TicketId=d.TicketIdSnapshot
        UNION ALL
        SELECT m.Id,m.MembershipId,3,4,m.ReceivedByUserId,m.GateId,s.SupervisorUserId,s.Id,0,m.PaymentConfirmedAtUtc,
            s.SettledAtUtc,m.Amount,CAST(0 AS bit),CAST(0 AS bit),CAST(IIF(m.GateId IS NULL,1,0) AS bit),1,
            m.TransactionType,h.PricingSchemeId,NULL
        FROM MembershipTransactions m JOIN MembershipSettlements s ON s.Id=m.SettlementId
        JOIN MembershipHistory h ON h.Id=m.MembershipHistoryId
        """);

    private IQueryable<Money> MoneyRows(bool settlements, DateTime? a, DateTime? b)
    {
        var q = settlements ? SettlementLines() : Payments();
        if (financeActor is { Global: false } actor)
        {
            // Apply scope before identifier filters, aggregation, receipt grouping and paging.
            q = q.Where(x => x.PaymentGateId == actor.GateId &&
                (x.Category == PaymentCategory.Membership ? actor.Membership : actor.Parking));
            if (settlements) q = q.Where(x => x.Category == PaymentCategory.Membership || x.SupervisorId == actor.Id);
        }
        if (f.MissingCashier != null) q = q.Where(x => (x.CashierId == null) == f.MissingCashier);
        if (f.MissingPaymentGate != null) q = q.Where(x => (x.PaymentGateId == null) == f.MissingPaymentGate);
        if (f.MissingSupervisor != null) q = q.Where(x => (x.SupervisorId == null) == f.MissingSupervisor);
        if (a.HasValue) q = settlements ? q.Where(x => x.SettledAtUtc >= a && x.SettledAtUtc < b)
            : q.Where(x => x.ConfirmedAtUtc >= a && x.ConfirmedAtUtc < b);
        if (f.PaymentCategory != null) q = q.Where(x => x.Category == f.PaymentCategory);
        if (f.CustomerType != null) q = q.Where(x => x.CustomerType == f.CustomerType);
        if (f.PaymentGateId != null) q = q.Where(x => x.PaymentGateId == f.PaymentGateId);
        if (f.CashierId != null) q = q.Where(x => x.CashierId == f.CashierId);
        if (f.SupervisorId != null) q = q.Where(x => x.SupervisorId == f.SupervisorId);
        if (f.SettlementStatus != null) q = q.Where(x => x.SettlementStatus == f.SettlementStatus);
        if (f.SettlementId != null) q = q.Where(x => x.SettlementId == f.SettlementId);
        if (f.SourceRecordId != null) q = q.Where(x => x.SourceRecordId == f.SourceRecordId);
        if (f.MembershipId != null) q = q.Where(x => x.Category == PaymentCategory.Membership && x.ReferenceId == f.MembershipId);
        if (f.TicketId != null) q = q.Where(x => x.Category != PaymentCategory.Membership && x.ReferenceId == f.TicketId);
        if (f.PricingSchemeId != null) q = q.Where(x => x.PricingSchemeId == f.PricingSchemeId);
        if (f.Action != null) q = q.Where(x => x.Action == f.Action);
        if (f.Office != null) q = q.Where(x => x.Office == f.Office);
        if (f.ParkingOnly == true) q = q.Where(x => x.Category != PaymentCategory.Membership);
        if (f.Ambiguous != null) q = q.Where(x => x.Ambiguous == f.Ambiguous);
        if (f.Undated != null) q = q.Where(x => (x.ConfirmedAtUtc == null) == f.Undated);
        if (f.Unattributed != null) q = q.Where(x => x.Unattributed == f.Unattributed);
        return q;
    }

    private async Task<DashboardResponse> MoneyPage(bool settlements)
    {
        Sort("date", "amount");
        Check(!Dated || f.Undated != true, "Undated evidence requires an all-date query.");
        Check(f.View is null or "Receipts" or "Lines", "Unknown settlement view.");
        var q = MoneyRows(settlements, Dated ? start : null, Dated ? end : null);
        var totals = await q.GroupBy(x => 1).Select(g => new { N = g.Count(), Total = g.Sum(x => x.Amount) }).SingleOrDefaultAsync(ct);
        quality = await Quality(q, !settlements && Dated ? MoneyRows(false, null, null) : null);
        if (settlements && f.View == "Receipts")
        {
            var receipts = q.GroupBy(x => x.SettlementId).Select(g => new
            {
                SettlementId = g.Key,
                SettledAtUtc = g.Max(x => x.SettledAtUtc),
                SupervisorId = g.Max(x => x.SupervisorId),
                LineCount = g.Count(),
                Amount = g.Sum(x => x.Amount)
            });
            var order = f.SortBy?.ToLowerInvariant() == "amount"
                ? Asc ? receipts.OrderBy(x => x.Amount) : receipts.OrderByDescending(x => x.Amount)
                : Asc ? receipts.OrderBy(x => x.SettledAtUtc) : receipts.OrderByDescending(x => x.SettledAtUtc);
            var batch = await order.ThenBy(x => x.SettlementId).Skip(f.Offset()).Take(f.PageSize).ToArrayAsync(ct);
            var match = Dimensions() with
            {
                FromUtc = Dated ? start : null, ToUtc = Dated ? end : null, TicketId = f.TicketId, MembershipId = f.MembershipId,
                SourceRecordId = f.SourceRecordId, Unattributed = f.Unattributed, PricingSchemeId = f.PricingSchemeId, Action = f.Action
            };
            return Reply(batch.Select(x => new ReceiptRow(x.SettlementId, x.SettledAtUtc, x.SupervisorId, x.LineCount, x.Amount,
                Link("Settlements", match with { SettlementId = x.SettlementId }),
                financeActor?.Global == true && x.SupervisorId is Guid supervisor ? Detail("Employee", supervisor) : null,
                Link("Payments", new MoneyFilters(SettlementId: x.SettlementId)),
                Link("Settlements", new MoneyFilters(SettlementId: x.SettlementId)))).ToArray(), await receipts.CountAsync(ct), totals?.Total ?? 0);
        }
        var sorted = f.SortBy?.ToLowerInvariant() == "amount"
            ? Asc ? q.OrderBy(x => x.Amount) : q.OrderByDescending(x => x.Amount)
            : Asc ? q.OrderBy(x => settlements ? x.SettledAtUtc : x.ConfirmedAtUtc)
                : q.OrderByDescending(x => settlements ? x.SettledAtUtc : x.ConfirmedAtUtc);
        var lines = await sorted.ThenBy(x => x.Category).ThenBy(x => x.SourceRecordId)
            .Skip(f.Offset()).Take(f.PageSize).ToListAsync(ct);
        if (financeActor is { Global: false } actor)
            foreach (var line in lines)
            {
                line.ShowDetails = false;
                line.ShowReceipt = line.Category == PaymentCategory.Membership || line.SupervisorId == actor.Id;
            }
        return Reply(lines, totals?.N ?? 0, totals?.Total ?? 0);
    }

    private MoneyFilters Dimensions() => new(PaymentCategory: f.PaymentCategory, PaymentGateId: f.PaymentGateId,
        CashierId: f.CashierId, SupervisorId: f.SupervisorId, CustomerType: f.CustomerType, Office: f.Office,
        ParkingOnly: f.ParkingOnly, MissingCashier: f.MissingCashier, MissingPaymentGate: f.MissingPaymentGate,
        MissingSupervisor: f.MissingSupervisor);

    private DrillDown MoneyLink(bool settlements, DateTime fromUtc, DateTime toUtc, PaymentCategory? category = null,
        CustomerKind? customer = null, SettlementState? settlementStatus = null, bool? ambiguous = null,
        bool? unattributed = null, bool? office = null, MembershipAction? action = null,
        bool? parkingOnly = null, string? view = null) =>
        Link(settlements ? "Settlements" : "Payments", Dimensions() with
        {
            FromUtc = fromUtc, ToUtc = toUtc, View = view, PaymentCategory = category ?? f.PaymentCategory,
            CustomerType = customer ?? f.CustomerType, SettlementStatus = settlementStatus, Ambiguous = ambiguous,
            Unattributed = unattributed, Office = office, Action = action, ParkingOnly = parkingOnly
        });

    private async Task<FinancialQuality> Quality(IQueryable<Money> selected, IQueryable<Money>? allDates = null)
    {
        var missing = await (allDates ?? selected).Where(x => x.ConfirmedAtUtc == null).GroupBy(x => 1)
            .Select(g => new { Count = g.Count(), Amount = g.Sum(x => x.Amount) }).SingleOrDefaultAsync(ct);
        var ambiguous = await selected.Where(x => x.Ambiguous).GroupBy(x => 1)
            .Select(g => new { Count = g.Count(), Amount = g.Sum(x => x.Amount) }).SingleOrDefaultAsync(ct);
        if (missing != null) warnings.Add(allDates == null ? "UndatedPaymentsIncluded" : "UndatedPaymentsExcluded");
        if (ambiguous != null) warnings.Add("AmbiguousPayments");
        return new(missing?.Count ?? 0, missing?.Amount ?? 0, ambiguous?.Count ?? 0, ambiguous?.Amount ?? 0);
    }

    private async Task<DashboardResponse> Balances()
    {
        Sort("amount");
        var open = MoneyRows(false, null, null).Where(x => x.SettlementStatus == SettlementState.Unsettled);
        quality = await Quality(open);
        var groups = open.GroupBy(x => new { x.CashierId, x.PaymentGateId }).Select(g => new
        {
            g.Key.CashierId, g.Key.PaymentGateId, Amount = g.Sum(x => x.Amount),
            Bases = g.Count(x => x.Category == PaymentCategory.Base),
            BaseAmount = g.Sum(x => x.Category == PaymentCategory.Base ? x.Amount : 0),
            Fines = g.Count(x => x.Category == PaymentCategory.Sanction),
            SanctionAmount = g.Sum(x => x.Category == PaymentCategory.Sanction ? x.Amount : 0),
            Fees = g.Count(x => x.Category == PaymentCategory.Membership),
            MembershipAmount = g.Sum(x => x.Category == PaymentCategory.Membership ? x.Amount : 0)
        });
        var rows = await (Asc ? groups.OrderBy(x => x.Amount) : groups.OrderByDescending(x => x.Amount))
            .ThenBy(x => x.CashierId).ThenBy(x => x.PaymentGateId).Skip(f.Offset()).Take(f.PageSize).ToListAsync(ct);
        var filter = Dimensions() with { SettlementStatus = SettlementState.Unsettled };
        nav["payments"] = Link("Payments", filter);
        return Reply(rows.Select(x => new BalanceRow(x.CashierId, x.PaymentGateId, x.Bases, x.BaseAmount,
            x.Fines, x.SanctionAmount, x.Fees, x.MembershipAmount, Link("Payments", filter with
            {
                CashierId = x.CashierId, PaymentGateId = x.PaymentGateId,
                MissingCashier = x.CashierId == null ? true : null, MissingPaymentGate = x.PaymentGateId == null ? true : null
            }))).ToArray(), await groups.CountAsync(ct), await open.SumAsync(x => x.Amount, ct));
    }

    private sealed record Aggregate(PaymentCategory Category, CustomerKind Customer, Guid? Cashier, Guid? Gate,
        Guid? Supervisor, SettlementState State, bool Office, MembershipAction? Action, bool Unattributed, int Count, decimal Amount);

    private async Task<List<Aggregate>> AggregateAsync(IQueryable<Money> lines) =>
        await lines.GroupBy(x => new { x.Category, x.CustomerType, x.CashierId, x.PaymentGateId, x.SupervisorId,
            x.SettlementStatus, x.Office, x.Action, x.Unattributed })
            .Select(g => new Aggregate(g.Key.Category, g.Key.CustomerType, g.Key.CashierId, g.Key.PaymentGateId,
                g.Key.SupervisorId, g.Key.SettlementStatus, g.Key.Office, g.Key.Action, g.Key.Unattributed,
                g.Count(), g.Sum(x => x.Amount))).ToListAsync(ct);

    private FinanceBreakdown Breakdown(List<Aggregate> rows, bool receipts)
    {
        var filter = Dimensions() with { FromUtc = start, ToUtc = end };
        FinanceGroup<T>[] Group<T>(Func<Aggregate, T> key, Func<T, MoneyFilters> select) =>
            rows.GroupBy(key).OrderBy(g => g.Key).Select(g => new FinanceGroup<T>(g.Key, g.Sum(x => x.Count),
                g.Sum(x => x.Amount), Link(receipts ? "Settlements" : "Payments", select(g.Key)))).ToArray();
        return new(
            Group(x => x.Category, key => filter with { PaymentCategory = key }),
            Group(x => x.Customer, key => filter with { CustomerType = key }),
            Group(x => x.Cashier, key => filter with { CashierId = key, MissingCashier = key == null ? true : null }),
            Group(x => x.Gate, key => filter with { PaymentGateId = key, MissingPaymentGate = key == null ? true : null }),
            Group(x => x.Office, key => filter with { Office = key }),
            Group(x => x.Supervisor, key => filter with { SupervisorId = key, MissingSupervisor = key == null ? true : null }),
            Group(x => x.State, key => filter with { SettlementStatus = key }));
    }

    private async Task<DashboardResponse> Finance()
    {
        scope = "Mixed";
        var q = MoneyRows(false, start, end);
        var s = MoneyRows(true, start, end);
        var groups = await AggregateAsync(q);
        var activity = await AggregateAsync(s);
        var allDates = MoneyRows(false, null, null);
        quality = await Quality(q, allDates);
        var open = await allDates.Where(x => x.SettlementStatus == SettlementState.Unsettled).GroupBy(x => 1)
            .Select(g => new { Count = g.Count(), Amount = g.Sum(x => x.Amount) }).SingleOrDefaultAsync(ct);
        decimal Sum(Func<Aggregate, bool> predicate) => groups.Where(predicate).Sum(x => x.Amount);
        var cohort = Enum.GetValues<SettlementState>().Select(state => new PaymentCohort(state,
            Sum(x => x.State == state), groups.Where(x => x.State == state).Sum(x => x.Count),
            MoneyLink(false, start, end, settlementStatus: state))).ToArray();
        if (groups.Any(x => x.State == SettlementState.Unresolved)) warnings.Add("UnresolvedSettlement");
        var count = await s.Select(x => x.SettlementId).Distinct().CountAsync(ct);
        nav["totalConfirmedRevenue"] = nav["transactionCount"] = MoneyLink(false, start, end);
        nav["settlementActivity.amount"] = nav["settlementActivity.lineCount"] = nav["settlementActivity"] = MoneyLink(true, start, end);
        nav["settlementActivity.settlementCount"] = nav["settlementCount"] = MoneyLink(true, start, end, view: "Receipts");
        nav["excludedUndatedAllDates"] = nav["excludedUndatedAmount"] = Link("Payments", Dimensions() with { Undated = true });
        nav["outstandingCount"] = nav["outstandingAmount"] = Link("Payments", Dimensions() with { SettlementStatus = SettlementState.Unsettled });
        nav["currentCashierBalances"] = Link("EmployeeBalances", Dimensions());
        foreach (var c in Enum.GetValues<PaymentCategory>().Where(Supports))
            nav[c.ToString().ToLowerInvariant() + "Revenue"] = MoneyLink(false, start, end, c);
        nav["ambiguousCount"] = MoneyLink(false, start, end, ambiguous: true);
        nav["unattributedRevenue"] = MoneyLink(false, start, end, unattributed: true);
        if (Supports(PaymentCategory.Membership))
        {
            if (f.PaymentGateId == null && f.MissingPaymentGate != false) nav["officePayments"] = MoneyLink(false, start, end, office: true);
            nav["newMembershipPayments"] = MoneyLink(false, start, end, action: MembershipAction.Creation);
            nav["renewalPayments"] = MoneyLink(false, start, end, action: MembershipAction.Renewal);
        }
        if (f.CustomerType is null or CustomerKind.Visitor && f.PaymentCategory != PaymentCategory.Membership)
            nav["visitorRevenue"] = MoneyLink(false, start, end, customer: CustomerKind.Visitor);
        if (f.CustomerType is null or CustomerKind.Subscriber && f.PaymentCategory != PaymentCategory.Membership)
            nav["subscriberParkingRevenue"] = MoneyLink(false, start, end, customer: CustomerKind.Subscriber, parkingOnly: true);

        return Reply(new FinanceSummary(Sum(x => x.Category == PaymentCategory.Base), Sum(x => x.Category == PaymentCategory.Sanction),
            Sum(x => x.Category == PaymentCategory.Membership), groups.Sum(x => x.Amount), groups.Sum(x => x.Count),
            quality.AmbiguousCount, quality.UndatedCount, quality.UndatedAmount, Sum(x => x.Customer == CustomerKind.Visitor),
            Sum(x => x.Customer == CustomerKind.Subscriber && x.Category != PaymentCategory.Membership),
            Sum(x => x.Office), Sum(x => x.Action == MembershipAction.Creation), Sum(x => x.Action == MembershipAction.Renewal),
            Sum(x => x.Unattributed), cohort, Breakdown(groups, false),
            new(activity.Sum(x => x.Amount), count, activity.Sum(x => x.Count), Breakdown(activity, true)),
            open?.Count ?? 0, open?.Amount ?? 0));
    }

    private bool Supports(PaymentCategory category) => (f.PaymentCategory == null || f.PaymentCategory == category) &&
        (category != PaymentCategory.Membership || f.CustomerType != CustomerKind.Visitor);
}
