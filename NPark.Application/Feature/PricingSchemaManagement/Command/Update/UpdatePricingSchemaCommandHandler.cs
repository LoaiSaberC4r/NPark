using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.Update;

public sealed class UpdatePricingSchemaCommandHandler(IGenericRepository<PricingScheme> repository,
    ILogger<UpdatePricingSchemaCommandHandler> logger) : ICommandHandler<UpdatePricingSchemaCommand>
{
    public async Task<Result> Handle(UpdatePricingSchemaCommand request, CancellationToken ct)
    {
        var entity = await repository.GetByIdAsync(request.Id, ct);
        if (entity is null)
            return Result.Fail(new Error("PricingScheme.NotFound", ErrorMessage.PricingSchema_NotFound, ErrorType.NotFound));

        if (request.PricingSchemeType is { } requestedType && requestedType != entity.Type)
            return Result.Fail(Error.Validation("PricingScheme.Type.Immutable", PricingSchemeRules.Message("PricingScheme.Type.Immutable")));

        var error = PricingSchemeRules.ValidateWrite(entity.Type, request.IsEnterPriceSchema, request.IsRepeated,
            request.DurationType, request.TotalDays, request.TotalHours, request.StartTime, request.EndTime, request.Price);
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

        try
        {
            await repository.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception is not DbUpdateConcurrencyException
            && exception.InnerException is not SqlException { Number: 1205 })
        {
            logger.LogError(exception, "Could not update pricing scheme {PricingSchemeId}.", entity.Id);
            return Result.Fail(Error.Infra("PricingScheme.Update.Failed", PricingSchemeRules.Message("PricingScheme.Update.Failed")));
        }
        logger.LogInformation("Updated {PricingSchemeType} pricing scheme {PricingSchemeId}.", entity.Type, entity.Id);
        return Result.Ok();
    }
}
