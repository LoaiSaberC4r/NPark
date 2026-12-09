using BuildingBlock.Domain.Specification;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.GetSummaryById;
using NPark.Domain.Entities;
using LinqKit;

namespace NPark.Application.Specifications.ParkingMembershipSpecification
{
    public sealed class GetCardSummaryByIdSpec : Specification<ParkingMemberships, GetCardSummaryByIdQueryResponse>
    {
        public GetCardSummaryByIdSpec(string cardNumber, string vehicleNumber)
        {
            var plateMatches = VehicleNumberComparison.Exact<ParkingMemberships>(x => x.VehicleNumber, vehicleNumber);
            AddCriteria(plateMatches.Or(x => x.CardNumber == cardNumber));
            Include(x => x.PricingScheme);
            Select(x => new GetCardSummaryByIdQueryResponse
            {
                CardNumber = x.CardNumber,
                CreatedAt = x.CreatedAt,
                EndDate = x.EndDate,
                Name = x.Name,
                NationalId = x.NationalId,
                Phone = x.Phone,
                VehicleNumber = x.VehicleNumber
                ,
                Price = x.PricingScheme.Salary
            });
            UseNoTracking();
        }
    }
}
