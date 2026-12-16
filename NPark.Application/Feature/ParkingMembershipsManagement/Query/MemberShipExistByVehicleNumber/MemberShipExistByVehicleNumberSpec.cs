using BuildingBlock.Domain.Specification;

using NPark.Application.Specifications;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.ParkingMembershipsManagement.Query.MemberShipExistByVehicleNumber
{
    internal sealed class MemberShipExistByVehicleNumberSpec : Specification<ParkingMemberships, SubscriberSummary>
    {
        public MemberShipExistByVehicleNumberSpec(string vehicleNumber)
        {
            UseNoTracking();
            ApplyPaging(1, 2);
            Select(x => new SubscriberSummary(x.Name, x.CardNumber, x.VehicleNumber, x.EndDate));
            AddCriteria(VehicleNumberComparison.Exact<ParkingMemberships>(x => x.VehicleNumber, vehicleNumber));
        }
    }
}
