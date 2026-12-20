using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.Finance;

public sealed record GetParkingHistory(FinanceFilter Filter) : IQuery<ParkingHistoryPage>;
public sealed record GetParkingReceipt(Guid Id, bool ByRequest) : IQuery<ParkingReceipt>;
public sealed record ParkingHistoryPage(int PageNumber, int PageSize, int TotalItems, decimal TotalAmount,
    int TransactionCount, List<ParkingReceipt> Data);

internal sealed class ParkingHistory(IDbContextProvider provider, IUnitOfWork unit, FinanceAccess access, Services.ParkingBusinessClock clock)
    : IQueryHandler<GetParkingHistory, ParkingHistoryPage>, IQueryHandler<GetParkingReceipt, ParkingReceipt>
{
    internal static IQueryable<TicketCollectionTransaction> WithItems(DbContext db) =>
        db.Set<TicketCollectionTransaction>().AsNoTracking().Where(x => x.RequestId != null)
            .Include(x => x.Tickets).Include(x => x.Lines);

    private IQueryable<TicketCollectionTransaction> Authorized(FinanceActor actor) =>
        WithItems(provider.Context).Where(x => x.CollectedBy == actor.Id && x.GateId == actor.GateId);

    public async Task<Result<ParkingReceipt>> Handle(GetParkingReceipt request, CancellationToken ct)
    {
        var actor = await access.ReadAsync(ct, settlement: true);
        if (actor == null) return Result<ParkingReceipt>.Fail(FinanceAccess.Denied);
        var row = await Authorized(actor).SingleOrDefaultAsync(x =>
            request.ByRequest ? x.RequestId == request.Id : x.Id == request.Id, ct);
        return row == null ? Result<ParkingReceipt>.Fail(Error.NotFound("Finance.NotFound", "Settlement not found."))
            : Result<ParkingReceipt>.Ok(ParkingReceipt.From(row));
    }

    public async Task<Result<ParkingHistoryPage>> Handle(GetParkingHistory request, CancellationToken ct)
    {
        var actor = await access.ReadAsync(ct, settlement: true);
        var f = request.Filter;
        if (actor == null || f.GateId.HasValue && f.GateId != actor.GateId)
            return Result<ParkingHistoryPage>.Fail(FinanceAccess.Denied);
        if (!f.Valid) return Result<ParkingHistoryPage>.Fail(FinanceFilter.Invalid);

        var q = Authorized(actor);
        if (f.EmployeeUserId.HasValue) q = q.Where(x => x.Lines.Any(l => l.ResponsibleUserId == f.EmployeeUserId));
        if (f.From is DateOnly from)
        {
            var start = clock.StartOfDayUtc(from);
            q = q.Where(x => x.SettledAtUtc >= start);
        }
        if (f.To is DateOnly to)
        {
            var end = clock.StartOfDayUtc(to.AddDays(1));
            q = q.Where(x => x.SettledAtUtc < end);
        }
        await using var read = await unit.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var totals = await q.GroupBy(x => 1).Select(g => new
            { Count = g.Count(), Amount = g.Sum(x => x.TotalAmountCollected), Items = g.Sum(x => x.TotalItemsCollected) })
            .SingleOrDefaultAsync(ct);
        var rows = await q.OrderByDescending(x => x.SettledAtUtc).ThenBy(x => x.Id)
            .Skip(f.Offset).Take(f.PageSize).ToListAsync(ct);
        await read.CommitAsync(ct);
        return Result<ParkingHistoryPage>.Ok(new(f.PageNumber, f.PageSize, totals?.Count ?? 0,
            totals?.Amount ?? 0, totals?.Items ?? 0, rows.Select(ParkingReceipt.From).ToList()));
    }
}
