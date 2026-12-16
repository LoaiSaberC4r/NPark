using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.SharedDto;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Specifications.PricingSchemaSpecification;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.PricingSchemaManagement.Query.GetAll
{
    public sealed class GetAllPricingSchemaQueryHandler : IQueryHandler<GetAllPricingSchemaQuery, Pagination<GetAllPricingSchemaQueryResponse>>
    {
        private readonly IGenericRepository<PricingScheme> _repo;

        public GetAllPricingSchemaQueryHandler(IGenericRepository<PricingScheme> repo)
        {
            _repo = repo;
        }

        public async Task<Result<Pagination<GetAllPricingSchemaQueryResponse>>> Handle(GetAllPricingSchemaQuery request, CancellationToken cancellationToken)
        {
            if (request.PricingSchemeType is { } type && !Enum.IsDefined(type))
                return Result<Pagination<GetAllPricingSchemaQueryResponse>>.Fail(Error.Validation(
                    "PricingScheme.Type.Invalid", PricingSchemeRules.Message("PricingScheme.Type.Invalid")));

            if (request.CategoryId.HasValue && request.StandaloneOnly)
                return Result<Pagination<GetAllPricingSchemaQueryResponse>>.Fail(Error.Validation(
                    "PricingScheme.CategoryFilter.Conflict", PricingSchemeRules.Message("PricingScheme.CategoryFilter.Conflict")));
            if (request.CategoryId == Guid.Empty)
                return Result<Pagination<GetAllPricingSchemaQueryResponse>>.Fail(Error.Validation(
                    "PricingScheme.CategoryId.Invalid", PricingSchemeRules.Message("PricingScheme.CategoryId.Invalid")));

            var spec = new GetAllPricingSchemaSpecification(request);
            var result = _repo.GetWithSpec(spec);
            var response = new Pagination<GetAllPricingSchemaQueryResponse>
                (request.PageNumber, request.PageSize, result.count, await result.data.ToListAsync(cancellationToken));
            return Result<Pagination<GetAllPricingSchemaQueryResponse>>.Ok(response);
        }
    }
}