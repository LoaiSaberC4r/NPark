using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using FluentValidation;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using static NPark.Application.Feature.PricingSchemaManagement.PricingSchemeRules;

namespace NPark.Application.Feature.PricingSchemeCategoryManagement.Command.Update;

public sealed record UpdatePricingCategoryCommand(Guid Id, string? Name, PricingSchemeType? PricingSchemeType = null)
    : ITransactionalCommand;

internal sealed class UpdatePricingCategoryValidator : AbstractValidator<UpdatePricingCategoryCommand>
{
    public UpdatePricingCategoryValidator()
    {
        RuleFor(x => x.Id).NotEmpty().WithErrorCode("PricingScheme.CategoryId.Invalid")
            .WithMessage(Message("PricingScheme.CategoryId.Invalid"));
        RuleFor(x => x.Name).ValidName();
    }
}

internal sealed class UpdatePricingCategoryHandler(IUnitOfWork db) : ICommandHandler<UpdatePricingCategoryCommand>
{
    public async Task<Result> Handle(UpdatePricingCategoryCommand request, CancellationToken ct)
    {
        var categories = db.Repository<PricingSchemeCategory>();
        var category = await categories.GetByIdAsync(request.Id, ct);
        if (category is null)
            return Result.Fail(PricingCategoryRules.NotFound());
        if (request.PricingSchemeType is { } type && type != category.Type)
            return Result.Fail(Error.Validation("PricingCategory.Type.Immutable", Message("PricingCategory.Type.Immutable")));
        if (await PricingCategoryRules.NameExistsAsync(categories, category.Type, request.Name!, category.Id, ct))
            return Result.Fail(PricingCategoryRules.Duplicate());

        category.Rename(request.Name!);
        var error = await PricingCategoryRules.SaveAsync(db, ct);
        return error is null ? Result.Ok() : Result.Fail(error);
    }
}
