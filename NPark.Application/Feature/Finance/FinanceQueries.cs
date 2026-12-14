using System.Data;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;

namespace NPark.Application.Feature.Finance;

public record FinanceFilter
{
    public Guid? EmployeeUserId { get; init; }
    public Guid? GateId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 25;
    internal int Offset => (PageNumber - 1) * PageSize;
    internal bool Valid => EmployeeUserId != Guid.Empty && GateId != Guid.Empty && !(To < From) &&
        To != DateOnly.MaxValue && PageNumber > 0 && PageSize is > 0 and <= 100 && (long)PageNumber * PageSize <= int.MaxValue;
    internal static Error Invalid => Error.Validation("Finance.InvalidFilter", "Check the period, category, IDs and page bounds.");
}

public sealed record PaymentFilter : FinanceFilter
{
    public PaymentCategory? Category { get; init; }
}

public sealed record Revenue(int BaseCount, decimal BaseAmount, int SanctionCount, decimal SanctionAmount,
    int MembershipCount, decimal MembershipAmount, decimal SettledRevenue)
{
    public int TransactionCount => BaseCount + SanctionCount + MembershipCount;
    public decimal ConfirmedRevenue => BaseAmount + SanctionAmount + MembershipAmount;
    public decimal UnsettledRevenue => ConfirmedRevenue - SettledRevenue;
}

public sealed record EmployeeBalance(Guid? EmployeeUserId, Guid? GateId, int BaseCount, decimal BaseAmount,
    int SanctionCount, decimal SanctionAmount, int MembershipCount, decimal MembershipAmount)
{
    public decimal TotalAmount => BaseAmount + SanctionAmount + MembershipAmount;
    public int TransactionCount => BaseCount + SanctionCount + MembershipCount;
}

public sealed record FinancePage<T>(int PageNumber, int PageSize, int TotalItems, Revenue Totals, List<T> Data);
public sealed record GetFinancePayments(PaymentFilter Filter, bool UnsettledOnly) : IQuery<FinancePage<PaymentLine>>;
public sealed record GetEmployeeBalances(PaymentFilter Filter) : IQuery<FinancePage<EmployeeBalance>>;

internal sealed class FinanceQueries(FinancialSources sources, ParkingBusinessClock clock, FinanceAccess access,
    IUnitOfWork unit) : IQueryHandler<GetFinancePayments, FinancePage<PaymentLine>>,
    IQueryHandler<GetEmployeeBalances, FinancePage<EmployeeBalance>>
{
    public Task<Result<FinancePage<PaymentLine>>> Handle(GetFinancePayments request, CancellationToken ct) =>
        ReadAsync<PaymentLine>(request.Filter, request.UnsettledOnly, async (q, totals) =>
        {
            var f = request.Filter;
            var rows = await q.OrderByDescending(x => x.ConfirmedUtc).ThenBy(x => x.Category).ThenBy(x => x.SourceRecordId)
                .Skip(f.Offset).Take(f.PageSize).ToListAsync(ct);
            return new(f.PageNumber, f.PageSize, totals.TransactionCount, totals, rows.Select(x => x.Line(clock)).ToList());
        }, ct);

    public Task<Result<FinancePage<EmployeeBalance>>> Handle(GetEmployeeBalances request, CancellationToken ct) =>
        ReadAsync<EmployeeBalance>(request.Filter, true, async (q, totals) =>
        {
            var f = request.Filter;
            var groups = q.GroupBy(x => new { x.EmployeeUserId, x.GateId });
            var count = await groups.Select(g => g.Key).CountAsync(ct);
            var rows = await groups.OrderBy(g => g.Key.EmployeeUserId).ThenBy(g => g.Key.GateId)
                .Skip(f.Offset).Take(f.PageSize).Select(g => new EmployeeBalance(g.Key.EmployeeUserId, g.Key.GateId,
                    g.Count(x => x.Category == PaymentCategory.Base), g.Sum(x => x.Category == PaymentCategory.Base ? x.Amount : 0),
                    g.Count(x => x.Category == PaymentCategory.Sanction), g.Sum(x => x.Category == PaymentCategory.Sanction ? x.Amount : 0),
                    g.Count(x => x.Category == PaymentCategory.Membership), g.Sum(x => x.Category == PaymentCategory.Membership ? x.Amount : 0)))
                .ToListAsync(ct);
            return new(f.PageNumber, f.PageSize, count, totals, rows);
        }, ct);

    private async Task<Result<FinancePage<T>>> ReadAsync<T>(PaymentFilter f, bool unsettled,
        Func<IQueryable<FinancialSource>, Revenue, Task<FinancePage<T>>> page, CancellationToken ct)
    {
        var actor = await access.ReadAsync(ct);
        if (actor == null || !actor.Global && f.GateId.HasValue && f.GateId != actor.GateId ||
            f.Category == PaymentCategory.Membership && !actor.Membership ||
            f.Category is PaymentCategory.Base or PaymentCategory.Sanction && !actor.Parking)
            return Result<FinancePage<T>>.Fail(FinanceAccess.Denied);
        if (!f.Valid || f.Category.HasValue && !Enum.IsDefined(f.Category.Value))
            return Result<FinancePage<T>>.Fail(FinanceFilter.Invalid);

        var q = sources.Period(sources.Query(actor.Parking, actor.Membership), f.From, f.To);
        if (!actor.Global) q = q.Where(x => x.GateId == actor.GateId);
        if (f.GateId.HasValue) q = q.Where(x => x.GateId == f.GateId);
        if (f.EmployeeUserId.HasValue) q = q.Where(x => x.EmployeeUserId == f.EmployeeUserId);
        if (f.Category.HasValue) q = q.Where(x => x.Category == f.Category);
        if (unsettled) q = q.Where(x => !x.Settled);

        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var totals = await q.GroupBy(x => 1).Select(g => new Revenue(
            g.Count(x => x.Category == PaymentCategory.Base), g.Sum(x => x.Category == PaymentCategory.Base ? x.Amount : 0),
            g.Count(x => x.Category == PaymentCategory.Sanction), g.Sum(x => x.Category == PaymentCategory.Sanction ? x.Amount : 0),
            g.Count(x => x.Category == PaymentCategory.Membership), g.Sum(x => x.Category == PaymentCategory.Membership ? x.Amount : 0),
            g.Sum(x => x.Settled ? x.Amount : 0))).SingleOrDefaultAsync(ct) ?? new(0, 0, 0, 0, 0, 0, 0);
        var result = await page(q, totals);
        await read.CommitAsync(ct);
        return Result<FinancePage<T>>.Ok(result);
    }
}
