using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using FluentValidation;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using static NPark.Application.Feature.PricingSchemaManagement.PricingSchemeRules;

namespace NPark.Application.Feature.PricingSchemeCategoryManagement.Query.GetAll;

public sealed record GetPricingCategoriesQuery(int? PricingSchemeType = null) : IQuery<IReadOnlyList<PricingCategoryResponse>>;

internal sealed class GetPricingCategoriesValidator : AbstractValidator<GetPricingCategoriesQuery>
{
    public GetPricingCategoriesValidator() =>
        RuleFor(x => x.PricingSchemeType).Must(type => type is null || Enum.IsDefined((PricingSchemeType)type.Value))
            .WithErrorCode("PricingCategory.Type.Invalid").WithMessage(Message("PricingCategory.Type.Invalid"));
}

internal sealed class PricingCategoriesSpec : Specification<PricingSchemeCategory, PricingCategoryResponse>
{
    public PricingCategoriesSpec(PricingSchemeType? type)
    {
        if (type.HasValue)
            AddCriteria(x => x.Type == type);
        UseNoTracking();
        AddOrderBy(x => x.Type);
        AddOrderBy(x => x.Name);
        AddOrderBy(x => x.Id);
        Select(x => new PricingCategoryResponse(x.Id, x.Name, x.Type, x.PricingSchemes.Count));
    }
}

internal sealed class GetPricingCategoriesHandler(IGenericRepository<PricingSchemeCategory> categories)
    : IQueryHandler<GetPricingCategoriesQuery, IReadOnlyList<PricingCategoryResponse>>
{
    public async Task<Result<IReadOnlyList<PricingCategoryResponse>>> Handle(GetPricingCategoriesQuery request, CancellationToken ct)
    {
        var spec = new PricingCategoriesSpec((PricingSchemeType?)request.PricingSchemeType);
        return Result<IReadOnlyList<PricingCategoryResponse>>.Ok(await categories.ListWithSpecAsync(spec, ct));
    }
}
