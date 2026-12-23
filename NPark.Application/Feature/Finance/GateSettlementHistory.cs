using System.Data;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.Finance;

public sealed record GetGateReceipt(Guid Id, bool ByRequest) : IQuery<GateSettlementReceipt>;
public sealed record GetGateSettlements : IQuery<GateSettlementPage>
{
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public int PageNumber { get; init; } = 1;
    public int PageSize { get; init; } = 25;
}

public sealed record GateSettlementSummary(Guid GateSettlementId, Guid RequestId, Guid GateId, Guid SupervisorUserId,
    DateTime SettledAtUtc, DateOnly BusinessDate, decimal TotalAmount, int TransactionCount);
public sealed record GateSettlementPage(int PageNumber, int PageSize, int TotalItems, decimal TotalAmount,
    int TransactionCount, List<GateSettlementSummary> Data);

internal sealed class GateSettlementHistory(IDbContextProvider provider, IUnitOfWork unit, FinanceAccess access,
    ParkingBusinessClock clock) : IQueryHandler<GetGateReceipt, GateSettlementReceipt>,
    IQueryHandler<GetGateSettlements, GateSettlementPage>
{
    private IQueryable<GateSettlement> Authorized(FinanceActor actor) => provider.Context.Set<GateSettlement>()
        .AsNoTracking().Where(x => x.SupervisorUserId == actor.Id && x.GateId == actor.GateId);

    public async Task<Result<GateSettlementReceipt>> Handle(GetGateReceipt request, CancellationToken ct)
    {
        if (await access.ReadAsync(ct, settlement: true) is not { Membership: true } actor)
            return Result<GateSettlementReceipt>.Fail(FinanceAccess.Denied);
        var json = await Authorized(actor).Where(x => request.ByRequest ? x.RequestId == request.Id : x.Id == request.Id)
            .Select(x => x.ReceiptJson).SingleOrDefaultAsync(ct);
        return json is null ? Result<GateSettlementReceipt>.Fail(Error.NotFound("Finance.NotFound",
            WorkflowMessages.Get("Finance.NotFound"))) : Result<GateSettlementReceipt>.Ok(GateSettlementReceipt.From(json));
    }

    public async Task<Result<GateSettlementPage>> Handle(GetGateSettlements request, CancellationToken ct)
    {
        if (await access.ReadAsync(ct, settlement: true) is not { Membership: true } actor)
            return Result<GateSettlementPage>.Fail(FinanceAccess.Denied);
        var filter = new FinanceFilter { From = request.From, To = request.To,
            PageNumber = request.PageNumber, PageSize = request.PageSize };
        if (!filter.Valid) return Result<GateSettlementPage>.Fail(FinanceFilter.Invalid);
        var q = Authorized(actor);
        if (request.From is DateOnly from)
        {
            var start = clock.StartOfDayUtc(from);
            q = q.Where(x => x.SettledAtUtc >= start);
        }
        if (request.To is DateOnly to)
        {
            var end = clock.StartOfDayUtc(to.AddDays(1));
            q = q.Where(x => x.SettledAtUtc < end);
        }
        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var totals = await q.GroupBy(x => 1).Select(g => new
            { Count = g.Count(), Amount = g.Sum(x => x.TotalAmount), Items = g.Sum(x => x.TransactionCount) })
            .SingleOrDefaultAsync(ct);
        var page = await q.OrderByDescending(x => x.SettledAtUtc).ThenBy(x => x.Id)
            .Skip(filter.Offset).Take(filter.PageSize).Select(x => new GateSettlementSummary(x.Id, x.RequestId, x.GateId,
                x.SupervisorUserId, x.SettledAtUtc, x.BusinessDate, x.TotalAmount, x.TransactionCount)).ToListAsync(ct);
        await read.CommitAsync(ct);
        return Result<GateSettlementPage>.Ok(new(filter.PageNumber, filter.PageSize, totals?.Count ?? 0,
            totals?.Amount ?? 0, totals?.Items ?? 0, page));
    }
}
