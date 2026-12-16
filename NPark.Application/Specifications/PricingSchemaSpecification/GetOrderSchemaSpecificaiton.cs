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
                CategoryId = x.PricingScheme.CategoryId,
                CategoryName = x.PricingScheme.Category == null ? null : x.PricingScheme.Category.Name,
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
