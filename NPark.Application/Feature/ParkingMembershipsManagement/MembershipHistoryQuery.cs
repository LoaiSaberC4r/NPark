using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.ParkingMembershipsManagement;

public sealed record GetMembershipHistory(Guid? MembershipId, MembershipPeriod Filter) : IQuery<HistoryReport>;
public sealed record HistoryReport(DateOnly? From, DateOnly? To, int PageNumber, int PageSize, int TotalItems,
    List<HistoryLine> Data);
public sealed record HistoryLine(Guid HistoryId, Guid MembershipId, string MemberName, Guid RequestId, MembershipAction Action,
    Guid? PreviousPricingSchemeId, string? PreviousPricingSchemeName, Guid PricingSchemeId, string PricingSchemeName,
    decimal PricingSchemePrice, DurationType DurationType, int DurationValue, TimeSpan? StartTime, TimeSpan? EndTime,
    DateTime? PreviousEndDate, DateTime PeriodStartDate, DateTime NewEndDate, Guid PerformedByUserId, string PerformedByName,
    DateTime PerformedAtUtc, DateOnly BusinessDate, Guid? TransactionId);

internal sealed class MembershipHistoryQueryHandler(IDbContextProvider provider, MembershipAccess access)
    : IQueryHandler<GetMembershipHistory, HistoryReport>
{
    public async Task<Result<HistoryReport>> Handle(GetMembershipHistory request, CancellationToken ct)
    {
        var permission = request.MembershipId.HasValue ? "ReadMembershipHistory" : "ViewMembershipFinance";
        if (await access.ActorAsync(permission, ct) is null)
            return Result<HistoryReport>.Fail(MembershipAccess.Denied);
        var f = request.Filter;
        if (!f.Valid)
            return Result<HistoryReport>.Fail(MembershipPeriod.Invalid);

        var db = provider.Context;
        var q = db.Set<MembershipHistory>().AsNoTracking();
        if (request.MembershipId is Guid id)
        {
            if (!await db.Set<ParkingMemberships>().AnyAsync(x => x.Id == id, ct))
                return Result<HistoryReport>.Fail(Error.NotFound("Membership.NotFound", ErrorMessage.Membership_NotFound));
            q = q.Where(x => x.MembershipId == id);
        }
        if (f.EmployeeUserId.HasValue) q = q.Where(x => x.PerformedByUserId == f.EmployeeUserId);
        if (f.From.HasValue) q = q.Where(x => x.BusinessDate >= f.From);
        if (f.To.HasValue) q = q.Where(x => x.BusinessDate <= f.To);
        var count = await q.CountAsync(ct);
        var data = await q.OrderByDescending(x => x.PerformedAtUtc).ThenByDescending(x => x.Id)
            .Skip(f.Offset).Take(f.PageSize)
            .Select(x => new HistoryLine(x.Id, x.MembershipId, x.MemberName, x.RequestId, x.Action,
                x.PreviousPricingSchemeId, x.PreviousPricingSchemeName, x.PricingSchemeId, x.PricingSchemeName,
                x.PricingSchemePrice, x.DurationType, x.DurationValue, x.StartTime, x.EndTime, x.PreviousEndDate,
                x.PeriodStartDate, x.NewEndDate, x.PerformedByUserId, x.PerformedByName, x.PerformedAtUtc, x.BusinessDate,
                x.Payment == null ? null : x.Payment.Id)).ToListAsync(ct);
        return Result<HistoryReport>.Ok(new(f.From, f.To, f.PageNumber, f.PageSize, count, data));
    }
}
