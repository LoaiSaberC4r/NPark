using BuildingBlock.Domain.Specification;
using NPark.Application.Feature.PricingSchemaManagement.Query.GetOrderSchema;
using NPark.Domain.Entities;

namespace NPark.Application.Specifications.PricingSchemaSpecification
{
    public sealed class GetOrderSchemaSpecificaiton : Specification<OrderPricingSchema, GetOrderSchemaQueryResponse>
    {
        public GetOrderSchemaSpecificaiton()
        {
            Include(x => x.PricingScheme);
            AddOrderBy(x => x.Count);
            Select(x => new GetOrderSchemaQueryResponse
            {
                PricingSchemeType = x.PricingScheme.Type,
                Id = x.PricingSchemaId,
                Name = x.PricingScheme.Name,
                DurationType = x.PricingScheme.DurationType,
                Price = x.PricingScheme.Salary,
                IsRepeated = x.PricingScheme.IsRepeated,
                TotalHours = x.PricingScheme.TotalHours,
                Count = x.Count
            });
            UseNoTracking();
        }
    }
}
