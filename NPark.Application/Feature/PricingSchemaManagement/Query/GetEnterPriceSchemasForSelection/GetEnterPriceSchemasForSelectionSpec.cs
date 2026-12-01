using BuildingBlock.Domain.Specification;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetEnterPriceSchemasForSelection
{
    internal sealed class GetEnterPriceSchemasForSelectionSpec
       : Specification<PricingScheme, GetEnterPriceSchemasForSelectionResponse>
    {
        public GetEnterPriceSchemasForSelectionSpec()
        {
            AddCriteria(x => x.Type == PricingSchemeType.Entrance);

            Select(x => new GetEnterPriceSchemasForSelectionResponse
            {
                PricingSchemeType = x.Type,
                Id = x.Id,
                Name = x.Name,
                Salary = x.Salary
            });
        }
    }
}