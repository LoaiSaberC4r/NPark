using System.Data;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.ParkingMembershipsManagement;

public record MembershipPeriod
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public Guid? EmployeeUserId { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 25;

    internal int Offset => (PageNumber - 1) * PageSize;
    internal bool Valid => PageNumber > 0 && PageSize is >= 1 and <= 100 &&
        (long)PageNumber * PageSize <= int.MaxValue && !(To < From);
    internal static Error Invalid => Error.Validation("Membership.InvalidFilter", "Check date range, page number, size and type.");
}

public sealed record PaymentFilter : MembershipPeriod
{
    public MembershipAction? TransactionType { get; init; }
    public Guid? MembershipId { get; init; }
}

public sealed record SettlementFilter : MembershipPeriod
{
    public Guid? SupervisorUserId { get; init; }
}

public sealed record GetMembershipPayments(PaymentFilter Filter, bool UnsettledOnly = false) : IQuery<PaymentReport>;
public sealed record GetMembershipSettlements(SettlementFilter Filter, bool FinancialReport = false) : IQuery<SettlementReport>;
public sealed record GetMembershipSettlement(Guid Id) : IQuery<SettlementResult>;

public sealed record SettlementReport(DateOnly? From, DateOnly? To, int PageNumber, int PageSize,
    int TotalItems, decimal TotalAmount, int TransactionCount, List<SettlementResult> Data);

public sealed record PaymentReport(DateOnly? From, DateOnly? To, Guid? EmployeeUserId, string? EmployeeName,
    int PageNumber, int PageSize, int TotalItems, MembershipTotals Totals, List<PaymentLine> Data);

public sealed record MembershipTotals(decimal NewMembershipRevenue, decimal MembershipRenewalRevenue,
    decimal SettledMembershipRevenue, int NewMembershipTransactionsCount, int RenewalTransactionsCount,
    int SettledMembershipTransactionsCount)
{
    public decimal TotalMembershipRevenue => NewMembershipRevenue + MembershipRenewalRevenue;
    public decimal UnsettledMembershipRevenue => TotalMembershipRevenue - SettledMembershipRevenue;
    public int TransactionCount => NewMembershipTransactionsCount + RenewalTransactionsCount;
    public int UnsettledMembershipTransactionsCount => TransactionCount - SettledMembershipTransactionsCount;

    public static async Task<MembershipTotals> CalculateAsync(IQueryable<MembershipTransaction> query, CancellationToken ct) =>
        await query.GroupBy(x => 1).Select(g => new MembershipTotals(
            g.Sum(x => x.TransactionType == MembershipAction.Creation ? x.Amount : 0m),
            g.Sum(x => x.TransactionType == MembershipAction.Renewal ? x.Amount : 0m),
            g.Sum(x => x.SettlementId != null ? x.Amount : 0m),
            g.Count(x => x.TransactionType == MembershipAction.Creation),
            g.Count(x => x.TransactionType == MembershipAction.Renewal),
            g.Count(x => x.SettlementId != null))).SingleOrDefaultAsync(ct) ?? new(0, 0, 0, 0, 0, 0);
}

internal sealed class MembershipLedgerQueries(IDbContextProvider provider, IUnitOfWork unit, MembershipAccess access,
    Services.ParkingBusinessClock clock)
    : IQueryHandler<GetMembershipPayments, PaymentReport>, IQueryHandler<GetMembershipSettlements, SettlementReport>,
      IQueryHandler<GetMembershipSettlement, SettlementResult>
{
    private DbContext Db => provider.Context;

    public async Task<Result<PaymentReport>> Handle(GetMembershipPayments request, CancellationToken ct)
    {
        var actor = await access.ActorAsync(request.UnsettledOnly ? "SettleMemberships" : "ViewMembershipFinance",
            ct, supervisor: request.UnsettledOnly);
        if (actor is null)
            return Result<PaymentReport>.Fail(MembershipAccess.Denied);
        var f = request.Filter;
        if (!f.Valid || f.TransactionType is { } type && !Enum.IsDefined(type))
            return Result<PaymentReport>.Fail(MembershipPeriod.Invalid);

        string? employeeName = null;
        var q = Db.Set<MembershipTransaction>().AsNoTracking();
        if (request.UnsettledOnly)
            q = q.Where(x => x.SettlementId == null && x.GateId == actor.GateId);
        if (f.EmployeeUserId.HasValue)
        {
            q = q.Where(x => x.ReceivedByUserId == f.EmployeeUserId);
            employeeName = await Db.Set<User>().Where(x => x.Id == f.EmployeeUserId).Select(x => x.Name).SingleOrDefaultAsync(ct);
        }
        if (f.MembershipId.HasValue) q = q.Where(x => x.MembershipId == f.MembershipId);
        if (f.TransactionType.HasValue) q = q.Where(x => x.TransactionType == f.TransactionType);
        if (f.From is DateOnly first)
        {
            var start = clock.StartOfDayUtc(first);
            q = q.Where(x => x.PaymentConfirmedAtUtc >= start);
        }
        if (f.To is DateOnly last)
        {
            var end = clock.StartOfDayUtc(last.AddDays(1));
            q = q.Where(x => x.PaymentConfirmedAtUtc < end);
        }

        // Keep totals and the requested page on the same side of a concurrent handover.
        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var totals = await MembershipTotals.CalculateAsync(q, ct);
        var data = await q.OrderByDescending(x => x.PaymentConfirmedAtUtc).ThenByDescending(x => x.Id)
            .Skip(f.Offset).Take(f.PageSize).Select(PaymentLine.Projection).ToListAsync(ct);
        var batches = data.Select(x => x.SettlementId).OfType<Guid>().Distinct().ToArray();
        if (batches.Length != 0)
        {
            var parents = await Db.Set<MembershipSettlement>().Where(x => batches.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.GateSettlementId, ct);
            data = data.Select(x => x.SettlementId is Guid id
                ? x with { GateSettlementId = parents.GetValueOrDefault(id) } : x).ToList();
        }
        await read.CommitAsync(ct);
        return Result<PaymentReport>.Ok(new(f.From, f.To, f.EmployeeUserId, employeeName, f.PageNumber, f.PageSize,
            totals.TransactionCount, totals, data));
    }

    public async Task<Result<SettlementReport>> Handle(GetMembershipSettlements request, CancellationToken ct)
    {
        var actor = await access.ActorAsync(request.FinancialReport ? "ViewMembershipFinance" : "SettleMemberships",
            ct, supervisor: !request.FinancialReport);
        if (actor is null)
            return Result<SettlementReport>.Fail(MembershipAccess.Denied);
        var f = request.Filter;
        if (!f.Valid)
            return Result<SettlementReport>.Fail(MembershipPeriod.Invalid);
        var q = Db.Set<MembershipSettlement>().AsNoTracking();
        if (!request.FinancialReport) q = q.Where(x => x.GateId == actor.GateId &&
            (x.GateSettlementId == null || x.SupervisorUserId == actor.Id));
        if (f.SupervisorUserId.HasValue) q = q.Where(x => x.SupervisorUserId == f.SupervisorUserId);
        if (f.EmployeeUserId.HasValue) q = q.Where(x => x.EmployeeUserId == f.EmployeeUserId);
        if (f.From is DateOnly first)
        {
            var start = clock.StartOfDayUtc(first);
            q = q.Where(x => x.SettledAtUtc >= start);
        }
        if (f.To is DateOnly last)
        {
            var end = clock.StartOfDayUtc(last.AddDays(1));
            q = q.Where(x => x.SettledAtUtc < end);
        }

        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var totals = await q.GroupBy(x => 1).Select(g => new
        {
            Count = g.Count(), Total = g.Sum(x => x.TotalAmount), Transactions = g.Sum(x => x.TransactionCount)
        }).SingleOrDefaultAsync(ct);
        var batches = await q.OrderByDescending(x => x.SettledAtUtc).ThenByDescending(x => x.Id)
            .Skip(f.Offset).Take(f.PageSize).Include(x => x.Transactions).ThenInclude(x => x.History).ToListAsync(ct);
        await read.CommitAsync(ct);
        return Result<SettlementReport>.Ok(new(f.From, f.To, f.PageNumber, f.PageSize,
            totals?.Count ?? 0, totals?.Total ?? 0, totals?.Transactions ?? 0, batches.Select(SettlementResult.From).ToList()));
    }

    public async Task<Result<SettlementResult>> Handle(GetMembershipSettlement request, CancellationToken ct)
    {
        var actor = await access.ActorAsync("SettleMemberships", ct, supervisor: true);
        if (actor is null)
            return Result<SettlementResult>.Fail(MembershipAccess.Denied);
        var batch = await Db.Set<MembershipSettlement>().AsNoTracking().Include(x => x.Transactions).ThenInclude(x => x.History)
            .SingleOrDefaultAsync(x => x.Id == request.Id && x.GateId == actor.GateId &&
                (x.GateSettlementId == null || x.SupervisorUserId == actor.Id), ct);
        return batch is null
            ? Result<SettlementResult>.Fail(Error.NotFound("Membership.SettlementNotFound", "Settlement not found."))
            : Result<SettlementResult>.Ok(SettlementResult.From(batch));
    }
}
