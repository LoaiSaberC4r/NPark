using NPark.Domain.Enums;

using BuildingBlock.Application.Abstraction;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetEnterPriceSchemasForSelection
{
    public sealed record GetEnterPriceSchemasForSelectionQuery(bool Tree = false)
        : IQuery<IReadOnlyList<PricingSelectionRow<GetEnterPriceSchemasForSelectionResponse>>>;

    public sealed record GetEnterPriceSchemasForSelectionResponse
    {
        public PricingSchemeType PricingSchemeType { get; init; }
        public Guid Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public decimal Salary { get; init; }
    }
}