using BuildingBlock.Domain.Specification;
using NPark.Application.Feature.PricingSchemaManagement.Query;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetPricingSchema;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Specifications.PricingSchemaSpecification
{
    public class GetPricingSchemaQuerySpecification : Specification<PricingScheme, PricingSelectionRow<GetPricingSchemaQueryResponse>>
    {
        public GetPricingSchemaQuerySpecification(bool tree)
        {
            AddCriteria(x => x.Type == PricingSchemeType.Subscription);

            UseNoTracking();
            AddOrderBy(x => x.Name);
            AddOrderBy(x => x.Id);
            Select(x => new PricingSelectionRow<GetPricingSchemaQueryResponse>(
                tree ? x.CategoryId : null,
                tree && x.Category != null ? x.Category.Name : null,
                new GetPricingSchemaQueryResponse
                {
                    PricingSchemeType = x.Type,
                    Id = x.Id,
                    Name = x.Name,
                    Price = x.Salary,
                    DurationType = x.DurationType,
                    DurationValue = x.DurationType == DurationType.Years ? 1 :
                        x.DurationType == DurationType.Days ? x.TotalDays ?? 0 : x.TotalHours ?? 0,
                }));
        }
    }
}