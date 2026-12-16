using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.CreateEnterPriceSchema;

internal sealed class CreateEnterPriceSchemaCommandHandler(IUnitOfWork db)
    : ICommandHandler<CreateEnterPriceSchemaCommand, CreateEnterPriceSchemaCommandResponse>
{
    public async Task<Result<CreateEnterPriceSchemaCommandResponse>> Handle(
        CreateEnterPriceSchemaCommand request, CancellationToken ct)
    {
        var scheme = PricingScheme.CreateEntrance(request.Name, request.Salary);
        var error = await PricingSchemeRules.ApplyCategoryAsync(db, scheme, request.CategoryId, scheme.Name, true, ct);
        if (error is not null)
            return Result<CreateEnterPriceSchemaCommandResponse>.Fail(error);

        await db.Repository<PricingScheme>().AddAsync(scheme, ct);
        error = await PricingCategoryRules.SaveAsync(db, ct);
        if (error is not null)
            return Result<CreateEnterPriceSchemaCommandResponse>.Fail(error);

        return Result<CreateEnterPriceSchemaCommandResponse>.Ok(new()
        {
            Id = scheme.Id,
            Name = scheme.Name,
            Salary = scheme.Salary,
            IsEnterPriceSchema = scheme.IsEnterPriceSchema,
            PricingSchemeType = scheme.Type,
            CategoryId = scheme.CategoryId,
            CategoryName = scheme.Category?.Name
        });
    }
}
