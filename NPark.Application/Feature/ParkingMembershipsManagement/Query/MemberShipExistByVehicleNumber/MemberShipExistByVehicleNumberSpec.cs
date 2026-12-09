using BuildingBlock.Domain.Specification;

using NPark.Application.Specifications;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.ParkingMembershipsManagement.Query.MemberShipExistByVehicleNumber
{
    internal sealed class MemberShipExistByVehicleNumberSpec : Specification<ParkingMemberships>
    {
        public MemberShipExistByVehicleNumberSpec(string vehicleNumber)
        {
            AddCriteria(VehicleNumberComparison.Exact<ParkingMemberships>(x => x.VehicleNumber, vehicleNumber));
        }
    }
}
