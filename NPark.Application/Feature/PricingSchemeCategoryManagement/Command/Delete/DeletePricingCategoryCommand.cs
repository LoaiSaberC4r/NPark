using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using FluentValidation;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;
using NPark.Domain.Entities;
using static NPark.Application.Feature.PricingSchemaManagement.PricingSchemeRules;

namespace NPark.Application.Feature.PricingSchemeCategoryManagement.Command.Delete;

public sealed record DeletePricingCategoryCommand(Guid Id) : ITransactionalCommand;

internal sealed class DeletePricingCategoryValidator : AbstractValidator<DeletePricingCategoryCommand>
{
    public DeletePricingCategoryValidator() =>
        RuleFor(x => x.Id).NotEmpty().WithErrorCode("PricingScheme.CategoryId.Invalid")
            .WithMessage(Message("PricingScheme.CategoryId.Invalid"));
}

internal sealed class DeletePricingCategoryHandler(IUnitOfWork db) : ICommandHandler<DeletePricingCategoryCommand>
{
    public async Task<Result> Handle(DeletePricingCategoryCommand request, CancellationToken ct)
    {
        var categories = db.Repository<PricingSchemeCategory>();
        var category = await categories.GetByIdAsync(request.Id, ct);
        if (category is null)
            return Result.Fail(PricingCategoryRules.NotFound());
        if (await db.Repository<PricingScheme>().IsExistAsync(x => x.CategoryId == request.Id, ct))
            return Result.Fail(PricingCategoryRules.HasChildren());

        categories.Delete(category);
        var error = await PricingCategoryRules.SaveAsync(db, ct, deleting: true);
        return error is null ? Result.Ok() : Result.Fail(error);
    }
}
