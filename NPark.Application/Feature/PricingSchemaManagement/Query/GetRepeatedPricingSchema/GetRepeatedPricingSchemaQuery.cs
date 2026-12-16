using BuildingBlock.Application.Abstraction;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetRepeatedPricingSchema
{
    public sealed record GetRepeatedPricingSchemaQuery(bool Tree = false)
        : IQuery<IReadOnlyList<PricingSelectionRow<GetRepeatedPricingSchemaQueryResponse>>>;
}