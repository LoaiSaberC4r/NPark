using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{
    // One projection for whole populations and cashier/gate groups, before paging.
    private static IQueryable<Figures> FiguresFor(IQueryable<Money> rows, bool byCashier) =>
        rows.GroupBy(x => new
        {
            Population = 1,
            CashierId = byCashier ? x.CashierId : null,
            PaymentGateId = byCashier ? x.PaymentGateId : null
        }).Select(g => new Figures
        {
            CashierId = g.Key.CashierId,
            PaymentGateId = g.Key.PaymentGateId,
            Amount = g.Sum(x => x.Amount),
            BaseCount = g.Count(x => x.Category == PaymentCategory.Base),
            BaseAmount = g.Sum(x => x.Category == PaymentCategory.Base ? x.Amount : 0),
            SanctionCount = g.Count(x => x.Category == PaymentCategory.Sanction),
            SanctionAmount = g.Sum(x => x.Category == PaymentCategory.Sanction ? x.Amount : 0),
            MembershipCount = g.Count(x => x.Category == PaymentCategory.Membership),
            MembershipAmount = g.Sum(x => x.Category == PaymentCategory.Membership ? x.Amount : 0),
            SettledCount = g.Count(x => x.SettlementStatus == SettlementState.Settled),
            SettledAmount = g.Sum(x => x.SettlementStatus == SettlementState.Settled ? x.Amount : 0),
            UnsettledCount = g.Count(x => x.SettlementStatus == SettlementState.Unsettled),
            UnsettledAmount = g.Sum(x => x.SettlementStatus == SettlementState.Unsettled ? x.Amount : 0),
            UnresolvedCount = g.Count(x => x.SettlementStatus == SettlementState.Unresolved),
            UnresolvedAmount = g.Sum(x => x.SettlementStatus == SettlementState.Unresolved ? x.Amount : 0)
        });

    private sealed class Figures
    {
        public Guid? CashierId { get; init; }
        public Guid? PaymentGateId { get; init; }
        public decimal Amount { get; init; }
        public int BaseCount { get; init; }
        public decimal BaseAmount { get; init; }
        public int SanctionCount { get; init; }
        public decimal SanctionAmount { get; init; }
        public int MembershipCount { get; init; }
        public decimal MembershipAmount { get; init; }
        public int SettledCount { get; init; }
        public decimal SettledAmount { get; init; }
        public int UnsettledCount { get; init; }
        public decimal UnsettledAmount { get; init; }
        public int UnresolvedCount { get; init; }
        public decimal UnresolvedAmount { get; init; }
    }

    private async Task<FinancialTotals> PopulationTotals(IQueryable<Money> rows, bool receipts)
    {
        var x = await FiguresFor(rows, false).SingleOrDefaultAsync(ct) ?? new Figures();
        if (x.UnresolvedCount > 0) warnings.Add("UnresolvedSettlement");
        return new(x.BaseCount, x.BaseAmount, x.SanctionCount, x.SanctionAmount, x.MembershipCount, x.MembershipAmount,
            x.SettledCount, x.SettledAmount, x.UnsettledCount, x.UnsettledAmount, x.UnresolvedCount, x.UnresolvedAmount,
            IsSettlementActivity: receipts);
    }

    private async Task<DashboardResponse> Balances()
    {
        Sort("amount", "cashierId");
        var period = f.View == "Period";
        var payments = period ? MoneyRows(false, start, end)
            : MoneyRows(false, null, null).Where(x => x.SettlementStatus == SettlementState.Unsettled);
        quality = await Quality(payments, period ? MoneyRows(false, null, null) : null);
        var groups = FiguresFor(payments, true);
        totals = (await PopulationTotals(payments, false)) with { GroupCount = await groups.CountAsync(ct) };
        var sorted = f.SortBy?.ToLowerInvariant() == "cashierid"
            ? Asc ? groups.OrderBy(x => x.CashierId) : groups.OrderByDescending(x => x.CashierId)
            : Asc ? groups.OrderBy(x => x.Amount) : groups.OrderByDescending(x => x.Amount);
        var rows = await sorted.ThenBy(x => x.CashierId).ThenBy(x => x.PaymentGateId)
            .Skip(f.Offset()).Take(f.PageSize).ToListAsync(ct);
        var users = await UserNames(rows.Select(x => x.CashierId));
        var gateIds = rows.Select(x => x.PaymentGateId).OfType<Guid>().Distinct().ToArray();
        var gates = await Rows<ParkingGate>().Where(x => gateIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => (int?)x.GateNumber, ct);
        var filter = ExplorerFilters() with { SettlementStatus = period ? f.SettlementStatus : SettlementState.Unsettled };
        nav["payments"] = Link("Payments", filter);
        return Reply(rows.Select(x => new BalanceRow(x.CashierId, x.PaymentGateId,
            x.BaseCount, x.BaseAmount, x.SanctionCount, x.SanctionAmount, x.MembershipCount, x.MembershipAmount,
            Link("Payments", filter with
            {
                CashierId = x.CashierId, PaymentGateId = x.PaymentGateId,
                MissingCashier = x.CashierId == null ? true : null, MissingPaymentGate = x.PaymentGateId == null ? true : null
            }), x.SettledCount, x.SettledAmount, x.UnsettledCount, x.UnsettledAmount, x.UnresolvedCount, x.UnresolvedAmount,
            x.CashierId is Guid id ? users.GetValueOrDefault(id) : null,
            x.PaymentGateId is Guid gate ? gates.GetValueOrDefault(gate) : null)).ToArray(), totals.GroupCount, totals.TotalAmount);
    }

    private async Task<DashboardResponse> SanctionTickets(IQueryable<Money> q)
    {
        var tickets = q.GroupBy(x => x.ReferenceId).Select(g => new
        {
            TicketId = g.Key, N = g.Count(), Amount = g.Sum(x => x.Amount), Last = g.Max(x => x.ConfirmedAtUtc)
        });
        var order = f.SortBy?.ToLowerInvariant() == "amount"
            ? Asc ? tickets.OrderBy(x => x.Amount) : tickets.OrderByDescending(x => x.Amount)
            : Asc ? tickets.OrderBy(x => x.Last) : tickets.OrderByDescending(x => x.Last);
        var page = await order.ThenBy(x => x.TicketId).Skip(f.Offset()).Take(f.PageSize).ToArrayAsync(ct);
        var existing = await ExistingTickets(page.Select(x => x.TicketId).ToArray());
        totals = totals! with { GroupCount = await tickets.CountAsync(ct) };
        var filter = ExplorerFilters();
        nav["transactions"] = Link("Payments", filter);
        return Reply(page.Select(x => new SanctionTicketRow(x.TicketId, x.N, x.Amount, x.Last,
            Link("Payments", filter with { TicketId = x.TicketId }),
            existing.Contains(x.TicketId) ? Detail("Ticket", x.TicketId) : null)).ToArray(), totals.GroupCount, totals.TotalAmount);
    }
}
