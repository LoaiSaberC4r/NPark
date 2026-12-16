using BuildingBlock.Domain.Specification;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetEnterPriceSchemasForSelection
{
    internal sealed class GetEnterPriceSchemasForSelectionSpec
       : Specification<PricingScheme, PricingSelectionRow<GetEnterPriceSchemasForSelectionResponse>>
    {
        public GetEnterPriceSchemasForSelectionSpec(bool tree)
        {
            AddCriteria(x => x.Type == PricingSchemeType.Entrance);

            UseNoTracking();
            AddOrderBy(x => x.Name);
            AddOrderBy(x => x.Id);
            Select(x => new PricingSelectionRow<GetEnterPriceSchemasForSelectionResponse>(
                tree ? x.CategoryId : null,
                tree && x.Category != null ? x.Category.Name : null,
                new GetEnterPriceSchemasForSelectionResponse
                {
                    PricingSchemeType = x.Type,
                    Id = x.Id,
                    Name = x.Name,
                    Salary = x.Salary
                }));
        }
    }
}