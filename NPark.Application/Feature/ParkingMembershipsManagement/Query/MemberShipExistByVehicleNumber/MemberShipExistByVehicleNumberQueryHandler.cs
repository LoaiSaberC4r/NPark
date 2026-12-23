using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.ParkingMembershipsManagement.Query.MemberShipExistByVehicleNumber;

internal sealed class MemberShipExistByVehicleNumberQueryHandler(
    IGenericRepository<ParkingMemberships> repository, MembershipAccess access)
    : IQueryHandler<MemberShipExistByVehicleNumberQuery, MemberShipExistByVehicleNumberQueryResponse>
{
    public async Task<Result<MemberShipExistByVehicleNumberQueryResponse>> Handle(
        MemberShipExistByVehicleNumberQuery request, CancellationToken ct)
    {
        var spec = new MemberShipExistByVehicleNumberSpec(request.VehicleNumber);
        // Preserve the existing boolean for callers without ticket generation privileges.
        if (await access.ActorAsync("ReadMemberships", ct) is null)
            return Result<MemberShipExistByVehicleNumberQueryResponse>.Ok(new()
            {
                IsExist = await repository.AnyWithSpecAsync(spec, ct)
            });

        var matches = await repository.ListWithSpecAsync<SubscriberSummary>(spec, ct);
        return Result<MemberShipExistByVehicleNumberQueryResponse>.Ok(new()
        {
            IsExist = matches.Count != 0,
            Summary = matches.Count == 1 ? matches[0] : null
        });
    }
}
