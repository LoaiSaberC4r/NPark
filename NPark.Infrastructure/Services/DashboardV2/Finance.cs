using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private sealed class Money
    {
        public Guid SourceRecordId { get; init; }
        public Guid ReferenceId { get; init; }
        public PaymentCategory Category { get; init; }
        public PaymentSource? Source { get; init; }
        public Guid? CashierId { get; init; }
        public Guid? PaymentGateId { get; init; }
        public Guid? SupervisorId { get; init; }
        public Guid? SettlementId { get; init; }
        public SettlementState SettlementStatus { get; init; }
        public DateTime? ConfirmedAtUtc { get; init; }
        public DateTime? SettledAtUtc { get; init; }
        public decimal Amount { get; init; }
        public bool Ambiguous { get; init; }
        public bool Unattributed { get; init; }
        public bool Office { get; init; }
        public CustomerKind CustomerType { get; init; }
        public MembershipAction? Action { get; init; }
        public Guid? PricingSchemeId { get; init; }
        public Guid? EntryRequestId { get; init; }
        public DrillDown Related => Category == PaymentCategory.Membership ? Detail("Membership", ReferenceId)
            : Source == PaymentSource.PendingEntry && EntryRequestId is Guid id ? Detail("EntryRequest", id)
            : Detail("Ticket", ReferenceId);
        public DrillDown Payment => Link("Payments", new { paymentCategory = Category, SourceRecordId });
        public DrillDown? Settlement => SettlementId == null ? null : Link("Settlements", new { SettlementId });
        public DrillDown? Cashier => CashierId is Guid id ? Detail("Employee", id) : null;
        public DrillDown? Supervisor => SupervisorId is Guid id ? Detail("Employee", id) : null;
        public DrillDown? Gate => PaymentGateId is Guid id ? Detail("Gate", id) : null;
    }

    private async Task<DashboardResponse?> Employee(Guid id)
    {
        var user = await Rows<User>().Where(x => x.Id == id)
            .Select(x => new { x.Id, x.Name, x.RoleId, role = x.Role.NameEn }).SingleOrDefaultAsync(ct);
        if (user == null) return null;
        nav["payments"] = Link("Payments", new { cashierId = id });
        nav["outstanding"] = Link("Payments", new { cashierId = id, settlementStatus = "Unsettled" });
        nav["balances"] = Link("EmployeeBalances", new { employeeUserId = id });
        nav["supervised"] = Link("Settlements", new { supervisorId = id });
        return Reply(user);
    }

    // Do not derive receipts from current ticket prices or classify a supervisor as the cashier.
    private IQueryable<Money> Payments()
    {
        var canonical = sources.Query();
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
            return Reply(batch.Select(x => new
            {
                x.SettlementId, x.SettledAtUtc, x.SupervisorId, x.LineCount, x.Amount,
                drillDown = Link("Settlements", new { x.SettlementId })
            }), await receipts.CountAsync(ct), totals?.Total ?? 0);
        }
        var sorted = f.SortBy?.ToLowerInvariant() == "amount"
            ? Asc ? q.OrderBy(x => x.Amount) : q.OrderByDescending(x => x.Amount)
            : Asc ? q.OrderBy(x => settlements ? x.SettledAtUtc : x.ConfirmedAtUtc)
                : q.OrderByDescending(x => settlements ? x.SettledAtUtc : x.ConfirmedAtUtc);
        var lines = await sorted.ThenBy(x => x.Category).ThenBy(x => x.SourceRecordId)
            .Skip(f.Offset()).Take(f.PageSize).ToListAsync(ct);
        if (lines.Any(x => x.Ambiguous || x.ConfirmedAtUtc == null)) warnings.Add("ReviewLegacyOrAmbiguousPayments");
        return Reply(lines, totals?.N ?? 0, totals?.Total ?? 0);
    }

    private DrillDown MoneyLink(bool settlements, DateTime fromUtc, DateTime toUtc, PaymentCategory? category = null,
        Guid? cashier = null, Guid? supervisor = null, CustomerKind? customer = null, SettlementState? settlementStatus = null,
        bool? ambiguous = null, bool? unattributed = null, bool? office = null, MembershipAction? action = null,
        bool? parkingOnly = null, string? view = null) =>
        Link(settlements ? "Settlements" : "Payments", new
        {
            fromUtc,
            toUtc,
            view,
            paymentCategory = category ?? f.PaymentCategory,
            f.PaymentGateId,
            cashierId = cashier ?? f.CashierId,
            supervisorId = supervisor ?? f.SupervisorId,
            customerType = customer ?? f.CustomerType,
            settlementStatus,
            ambiguous,
            unattributed,
            office,
            action,
            parkingOnly
        });

    private async Task<DashboardResponse> Finance()
    {
        var q = MoneyRows(false, start, end);
        var s = MoneyRows(true, start, end);
        var groups = await q.GroupBy(x => new { x.Category, x.SettlementStatus, x.CustomerType, x.Office, x.Action, x.Unattributed })
            .Select(g => new { g.Key, N = g.Count(), Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var ambiguous = await q.CountAsync(x => x.Ambiguous, ct);
        var undated = await MoneyRows(false, null, null).CountAsync(x => x.ConfirmedAtUtc == null, ct);
        if (undated > 0) warnings.Add("UndatedPaymentsExcluded");
        if (ambiguous > 0) warnings.Add("AmbiguousPayments");
        var payments = groups.Sum(x => x.Amount);
        decimal Category(PaymentCategory c) => groups.Where(x => x.Key.Category == c).Sum(x => x.Amount);
        var cohort = Enum.GetValues<SettlementState>().Select(state => new
        {
            state,
            amount = groups.Where(x => x.Key.SettlementStatus == state).Sum(x => x.Amount),
            transactionCount = groups.Where(x => x.Key.SettlementStatus == state).Sum(x => x.N),
            drillDown = MoneyLink(false, start, end, settlementStatus: state)
        }).ToArray();
        if (cohort.Any(x => x.state == SettlementState.Unresolved && x.transactionCount > 0)) warnings.Add("UnresolvedSettlement");
        var activity = await s.GroupBy(x => new { x.SupervisorId, x.CashierId, x.Category })
            .Select(g => new { g.Key, N = g.Count(), Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var count = await s.Select(x => x.SettlementId).Distinct().CountAsync(ct);
        nav["totalConfirmedRevenue"] = nav["transactionCount"] = MoneyLink(false, start, end);
        nav["settlementActivity"] = MoneyLink(true, start, end);
        nav["settlementCount"] = MoneyLink(true, start, end, view: "Receipts");
        nav["excludedUndatedAllDates"] = Link("Payments", new
        {
            f.PaymentGateId, f.PaymentCategory, f.CashierId, f.SupervisorId, f.CustomerType, undated = true
        });
        nav["currentCashierBalances"] = Link("EmployeeBalances", new { });
        foreach (var c in Enum.GetValues<PaymentCategory>().Where(c => f.PaymentCategory == null || f.PaymentCategory == c))
            nav[c.ToString().ToLowerInvariant() + "Revenue"] = MoneyLink(false, start, end, c);
        nav["ambiguousCount"] = MoneyLink(false, start, end, ambiguous: true);
        nav["unattributedRevenue"] = MoneyLink(false, start, end, unattributed: true);
        if (f.PaymentGateId == null) nav["officePayments"] = MoneyLink(false, start, end, office: true);
        nav["newMembershipPayments"] = MoneyLink(false, start, end, action: MembershipAction.Creation);
        nav["renewalPayments"] = MoneyLink(false, start, end, action: MembershipAction.Renewal);
        if (f.CustomerType is null or CustomerKind.Visitor) nav["visitorRevenue"] = MoneyLink(false, start, end, customer: CustomerKind.Visitor);
        if (f.CustomerType is null or CustomerKind.Subscriber) nav["subscriberParkingRevenue"] = MoneyLink(false, start, end, customer: CustomerKind.Subscriber, parkingOnly: true);
        return Reply(new
        {
            baseRevenue = Category(PaymentCategory.Base),
            sanctionRevenue = Category(PaymentCategory.Sanction),
            membershipRevenue = Category(PaymentCategory.Membership),
            totalConfirmedRevenue = payments,
            transactionCount = groups.Sum(x => x.N),
            ambiguousCount = ambiguous,
            excludedUndatedAllDates = undated,
            visitorRevenue = groups.Where(x => x.Key.CustomerType == CustomerKind.Visitor).Sum(x => x.Amount),
            subscriberParkingRevenue = groups.Where(x => x.Key.CustomerType == CustomerKind.Subscriber &&
                x.Key.Category != PaymentCategory.Membership).Sum(x => x.Amount),
            officePayments = groups.Where(x => x.Key.Office).Sum(x => x.Amount),
            newMembershipPayments = groups.Where(x => x.Key.Action == MembershipAction.Creation).Sum(x => x.Amount),
            renewalPayments = groups.Where(x => x.Key.Action == MembershipAction.Renewal).Sum(x => x.Amount),
            unattributedRevenue = groups.Where(x => x.Key.Unattributed).Sum(x => x.Amount),
            paymentCohort = cohort,
            settlementActivity = new
            {
                amount = activity.Sum(x => x.Amount),
                settlementCount = count,
                bySupervisor = activity.GroupBy(x => x.Key.SupervisorId).Select(g => new
                {
                    supervisorId = g.Key,
                    amount = g.Sum(x => x.Amount),
                    drillDown = MoneyLink(true, start, end, supervisor: g.Key)
                }),
                byCashier = activity.GroupBy(x => x.Key.CashierId).Select(g => new
                {
                    cashierId = g.Key,
                    amount = g.Sum(x => x.Amount),
                    drillDown = MoneyLink(true, start, end, cashier: g.Key, unattributed: g.Key == null ? true : null)
                }),
                byCategory = activity.GroupBy(x => x.Key.Category).Select(g => new
                {
                    category = g.Key,
                    amount = g.Sum(x => x.Amount),
                    drillDown = MoneyLink(true, start, end, g.Key)
                })
            }
        });
    }
}
