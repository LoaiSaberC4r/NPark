using BuildingBlock.Domain.Specification;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.GetMembershipExpireNextSevenDays;
using NPark.Domain.Entities;

namespace NPark.Application.Specifications.ParkingMembershipSpecification
{
    public sealed class GetMembershipExpireNextSevenDaysSpecification : Specification<ParkingMemberships, GetMembershipExpireNextSevenDaysQueryResponse>
    {
        public GetMembershipExpireNextSevenDaysSpecification(DateTime now)
        {
            var sevenDaysLater = now.AddDays(7);
            AddCriteria(m => m.CreatedAt <= now && m.EndDate > now &&
                    m.EndDate <= sevenDaysLater);
            Select(m => new GetMembershipExpireNextSevenDaysQueryResponse
            {
                Id = m.Id,
                CardNumber = m.CardNumber,
                CreatedAt = m.CreatedAt,
                EndDate = m.EndDate,
                Name = m.Name,
                NationalId = m.NationalId,
                Phone = m.Phone,
                VehicleNumber = m.VehicleNumber
            ,
                PricingSchemeId = m.PricingSchemeId,
                PricingSchemeName = m.PricingScheme.Name,
                PricingCategoryId = m.PricingScheme.CategoryId,
                PricingCategoryName = m.PricingScheme.Category == null ? null : m.PricingScheme.Category.Name
            });
        }
    }
}