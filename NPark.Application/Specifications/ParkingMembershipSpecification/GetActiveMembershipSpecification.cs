using BuildingBlock.Domain.Specification;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.GetActiveMembership;
using NPark.Domain.Entities;

namespace NPark.Application.Specifications.ParkingMembershipSpecification
{
    public sealed class GetActiveMembershipSpecification : Specification<ParkingMemberships, GetActiveMembershipQueryResponse>
    {
        public GetActiveMembershipSpecification(DateTime now)
        {
            AddCriteria(p => p.CreatedAt <= now && p.EndDate > now);
            Select(p => new GetActiveMembershipQueryResponse
            {
                Id = p.Id,
                CardNumber = p.CardNumber,
                CreatedAt = p.CreatedAt,
                EndDate = p.EndDate,
                Name = p.Name,
                NationalId = p.NationalId,
                Phone = p.Phone,
                VehicleNumber = p.VehicleNumber,
                PricingSchemeId = p.PricingSchemeId,
                PricingSchemeName = p.PricingScheme.Name,
                PricingCategoryId = p.PricingScheme.CategoryId,
                PricingCategoryName = p.PricingScheme.Category == null ? null : p.PricingScheme.Category.Name
            });
        }
    }
}