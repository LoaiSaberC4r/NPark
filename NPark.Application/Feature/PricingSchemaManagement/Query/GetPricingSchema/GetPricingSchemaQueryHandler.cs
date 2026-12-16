using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Specifications.PricingSchemaSpecification;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetPricingSchema;

internal sealed class GetPricingSchemaQueryHandler(IGenericRepository<PricingScheme> schemes)
    : IQueryHandler<GetPricingSchemaQuery, IReadOnlyList<PricingSelectionRow<GetPricingSchemaQueryResponse>>>
{
    public async Task<Result<IReadOnlyList<PricingSelectionRow<GetPricingSchemaQueryResponse>>>> Handle(
        GetPricingSchemaQuery request, CancellationToken ct)
    {
        var rows = await schemes.ListWithSpecAsync(new GetPricingSchemaQuerySpecification(request.Tree), ct);
        return Result<IReadOnlyList<PricingSelectionRow<GetPricingSchemaQueryResponse>>>.Ok(rows);
    }
}
