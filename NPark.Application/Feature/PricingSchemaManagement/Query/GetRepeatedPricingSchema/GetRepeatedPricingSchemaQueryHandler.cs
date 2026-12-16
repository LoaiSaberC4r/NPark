using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Specifications.PricingSchemaSpecification;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetRepeatedPricingSchema;

internal sealed class GetRepeatedPricingSchemaQueryHandler(IGenericRepository<PricingScheme> schemes)
    : IQueryHandler<GetRepeatedPricingSchemaQuery, IReadOnlyList<PricingSelectionRow<GetRepeatedPricingSchemaQueryResponse>>>
{
    public async Task<Result<IReadOnlyList<PricingSelectionRow<GetRepeatedPricingSchemaQueryResponse>>>> Handle(
        GetRepeatedPricingSchemaQuery request, CancellationToken ct)
    {
        var rows = await schemes.ListWithSpecAsync(new GetRepeatedPricingSchemaSpecification(request.Tree), ct);
        return Result<IReadOnlyList<PricingSelectionRow<GetRepeatedPricingSchemaQueryResponse>>>.Ok(rows);
    }
}
