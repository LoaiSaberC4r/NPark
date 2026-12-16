using BuildingBlock.Domain.Specification;
using NPark.Application.Feature.PricingSchemaManagement.Query;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetRepeatedPricingSchema;
using NPark.Domain.Entities;

namespace NPark.Application.Specifications.PricingSchemaSpecification
{
    public sealed class GetRepeatedPricingSchemaSpecification : Specification<PricingScheme, PricingSelectionRow<GetRepeatedPricingSchemaQueryResponse>>
    {
        public GetRepeatedPricingSchemaSpecification(bool tree)
        {
            AddCriteria(PricingScheme.EligibleForExit);

            UseNoTracking();
            AddOrderBy(x => x.Name);
            AddOrderBy(x => x.Id);
            Select(x => new PricingSelectionRow<GetRepeatedPricingSchemaQueryResponse>(
                tree ? x.CategoryId : null,
                tree && x.Category != null ? x.Category.Name : null,
                new GetRepeatedPricingSchemaQueryResponse
                {
                    PricingSchemeType = x.Type,
                    Id = x.Id,
                    Name = x.Name,
                    DurationType = x.DurationType,
                    Price = x.Salary,
                    TotalHours = x.TotalHours,
                    IsRepeated = x.IsRepeated
                }));
        }
    }
}