using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetEnterPriceSchemasForSelection;

internal sealed class GetEnterPriceSchemasForSelectionQueryHandler(IGenericRepository<PricingScheme> schemes)
    : IQueryHandler<GetEnterPriceSchemasForSelectionQuery, IReadOnlyList<PricingSelectionRow<GetEnterPriceSchemasForSelectionResponse>>>
{
    public async Task<Result<IReadOnlyList<PricingSelectionRow<GetEnterPriceSchemasForSelectionResponse>>>> Handle(
        GetEnterPriceSchemasForSelectionQuery request, CancellationToken ct)
    {
        var rows = await schemes.ListWithSpecAsync(new GetEnterPriceSchemasForSelectionSpec(request.Tree), ct);
        return Result<IReadOnlyList<PricingSelectionRow<GetEnterPriceSchemasForSelectionResponse>>>.Ok(rows);
    }
}
