using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.SharedDto;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetAll
{
    public sealed class GetAllPricingSchemaQuery : SearchParameters, IQuery<Pagination<GetAllPricingSchemaQueryResponse>>
    {
        public Guid? CategoryId { get; init; }
        public bool StandaloneOnly { get; init; }
        public PricingSchemeType? PricingSchemeType { get; init; }
    }
}