using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.Update;

public sealed class UpdatePricingSchemaCommandHandler(IUnitOfWork db) : ICommandHandler<UpdatePricingSchemaCommand>
{
    public async Task<Result> Handle(UpdatePricingSchemaCommand request, CancellationToken ct)
    {
        var entity = await db.Repository<PricingScheme>().GetByIdAsync(request.Id, ct);
        if (entity is null)
            return Result.Fail(new Error("PricingScheme.NotFound", ErrorMessage.PricingSchema_NotFound, ErrorType.NotFound));

        if (request.PricingSchemeType is { } requestedType && requestedType != entity.Type)
            return Result.Fail(Error.Validation("PricingScheme.Type.Immutable", PricingSchemeRules.Message("PricingScheme.Type.Immutable")));

        var error = PricingSchemeRules.ValidateWrite(entity.Type, request.IsEnterPriceSchema, request.IsRepeated,
            request.DurationType, request.TotalDays, request.TotalHours, request.StartTime, request.EndTime, request.Price);
        if (error is not null)
            return Result.Fail(error);

        var target = request.CategoryIdSpecified ? request.CategoryId : entity.CategoryId;
        error = await PricingSchemeRules.ApplyCategoryAsync(db, entity, target, request.Name, false, ct);
        if (error is not null)
            return Result.Fail(error);

        switch (entity.Type)
        {
            case PricingSchemeType.Entrance:
                entity.UpdateEntrance(request.Name, request.Price);
                break;
            case PricingSchemeType.Subscription:
                entity.UpdateSubscription(request.Name, request.DurationType!.Value, request.StartTime, request.EndTime,
                    request.Price, request.TotalDays, request.TotalHours);
                break;
            case PricingSchemeType.Exit:
                entity.UpdateExit(request.Name, request.Price, request.TotalHours!.Value);
                break;
        }

        error = await PricingCategoryRules.SaveAsync(db, ct);
        return error is null ? Result.Ok() : Result.Fail(error);
    }
}
