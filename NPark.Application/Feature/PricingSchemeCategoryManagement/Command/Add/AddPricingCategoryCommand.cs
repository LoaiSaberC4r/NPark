using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using FluentValidation;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using static NPark.Application.Feature.PricingSchemaManagement.PricingSchemeRules;

namespace NPark.Application.Feature.PricingSchemeCategoryManagement.Command.Add;

public sealed record AddPricingCategoryCommand(string? Name, PricingSchemeType PricingSchemeType)
    : ITransactionalCommand<PricingCategoryResponse>;

internal sealed class AddPricingCategoryValidator : AbstractValidator<AddPricingCategoryCommand>
{
    public AddPricingCategoryValidator()
    {
        RuleFor(x => x.Name).ValidName();
        RuleFor(x => x.PricingSchemeType).IsInEnum()
            .WithErrorCode("PricingCategory.Type.Invalid").WithMessage(Message("PricingCategory.Type.Invalid"));
    }
}

internal sealed class AddPricingCategoryHandler(IUnitOfWork db)
    : ICommandHandler<AddPricingCategoryCommand, PricingCategoryResponse>
{
    public async Task<Result<PricingCategoryResponse>> Handle(AddPricingCategoryCommand request, CancellationToken ct)
    {
        var categories = db.Repository<PricingSchemeCategory>();
        var category = PricingSchemeCategory.Create(request.Name!, request.PricingSchemeType);
        if (await PricingCategoryRules.NameExistsAsync(categories, category.Type, category.Name, null, ct))
            return Result<PricingCategoryResponse>.Fail(PricingCategoryRules.Duplicate());

        await categories.AddAsync(category, ct);
        var error = await PricingCategoryRules.SaveAsync(db, ct);
        return error is null
            ? Result<PricingCategoryResponse>.Ok(new(category.Id, category.Name, category.Type, 0))
            : Result<PricingCategoryResponse>.Fail(error);
    }
}
