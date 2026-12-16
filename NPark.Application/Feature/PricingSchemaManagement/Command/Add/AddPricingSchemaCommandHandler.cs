using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Feature.PricingSchemeCategoryManagement.Shared;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.Add;

public sealed class AddPricingSchemaCommandHandler(IUnitOfWork db) : ICommandHandler<AddPricingSchemaCommand>
{
    public async Task<Result> Handle(AddPricingSchemaCommand request, CancellationToken ct)
    {
        var scheme = request.ResolveType() switch
        {
            PricingSchemeType.Exit => PricingScheme.CreateExit(request.Name, request.Price, request.TotalHours!.Value),
            PricingSchemeType.Subscription => PricingScheme.CreateSubscription(request.Name, request.DurationType,
                request.StartTime, request.EndTime, request.Price, request.TotalDays, request.TotalHours),
            _ => throw new InvalidOperationException("Unsupported pricing type for this endpoint.")
        };
        var error = await PricingSchemeRules.ApplyCategoryAsync(db, scheme, request.CategoryId, scheme.Name, true, ct);
        if (error is not null)
            return Result.Fail(error);

        await db.Repository<PricingScheme>().AddAsync(scheme, ct);
        error = await PricingCategoryRules.SaveAsync(db, ct);
        return error is null ? Result.Ok() : Result.Fail(error);
    }
}
