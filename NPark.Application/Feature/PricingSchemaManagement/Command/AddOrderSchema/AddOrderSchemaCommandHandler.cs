using System.Data;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NPark.Domain.Entities;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.PricingSchemaManagement.Command.AddOrderSchema;

public sealed class AddOrderSchemaCommandHandler(IDbContextProvider provider, IUnitOfWork unitOfWork,
    ILogger<AddOrderSchemaCommandHandler> logger)
    : ICommandHandler<AddOrderSchemaCommand>
{
    public async Task<Result> Handle(AddOrderSchemaCommand request, CancellationToken ct)
    {
        try
        {
            return await ReplaceOrderAsync(request, ct);
        }
        catch (Exception error) when ((error is SqlException or DbUpdateException)
            && (error as SqlException ?? error.InnerException as SqlException)?.Number != 1205)
        {
            logger.LogError(error, "Exit pricing order replacement failed.");
            return Result.Fail(Error.Infra("PricingScheme.Exit.OrderSaveFailed",
                PricingSchemeRules.Message("PricingScheme.Exit.OrderSaveFailed")));
        }
    }

    private async Task<Result> ReplaceOrderAsync(AddOrderSchemaCommand request, CancellationToken ct)
    {
        var db = provider.Context;
        var lockStatus = new SqlParameter("@status", SqlDbType.Int) { Direction = ParameterDirection.Output };
        // Lock even when the order is empty. A transaction-owned lock is released at commit or rollback.
        await unitOfWork.ExecuteSqlRawAsync("""
            EXEC @status = sys.sp_getapplock @Resource = N'NPark.ExitPricingOrder',
                @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 5000;
            """, lockStatus);
        ct.ThrowIfCancellationRequested();
        if ((int)lockStatus.Value < 0)
            return Result.Fail(new Error("PricingScheme.Exit.OrderBusy",
                PricingSchemeRules.Message("PricingScheme.Exit.OrderBusy"), ErrorType.Conflict));

        var ids = request.OrderSchema.Select(item => item.PricingSchemaId).Distinct().ToArray();
        var schemes = await db.Set<PricingScheme>().Where(scheme => ids.Contains(scheme.Id))
            .ToDictionaryAsync(scheme => scheme.Id, ct);
        if (schemes.Count != ids.Length)
            return Result.Fail(new Error("PricingScheme.NotFound", ErrorMessage.PricingSchema_NotFound, ErrorType.NotFound));
        if (schemes.Values.Any(scheme => !scheme.CanPriceExit()))
            return Result.Fail(Error.Validation("PricingScheme.Exit.Required",
                PricingSchemeRules.Message("PricingScheme.Exit.Required")));

        var repository = unitOfWork.Repository<OrderPricingSchema>();
        var previous = await db.Set<OrderPricingSchema>().ToListAsync(ct);
        if (previous.Count > 0)
        {
            repository.DeleteRange(previous);
            await unitOfWork.SaveChangesAsync(ct);
        }

        var replacement = request.OrderSchema.OrderBy(item => item.Count)
            .Select((item, index) => OrderPricingSchema.Create(schemes[item.PricingSchemaId], index + 1)).ToList();
        await repository.AddRangeAsync(replacement, ct);
        await unitOfWork.SaveChangesAsync(ct);
        return Result.Ok();
    }
}
