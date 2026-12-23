using BuildingBlock.Domain.Results;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction.Security;
using NPark.Application.Services;
using NPark.Application.Shared.Dto;

namespace NPark.Application.Feature.Finance;

// Outside TransactionBehavior. Never publish a successful audit on a failed save or rollback.
internal sealed class GateSettlementBehavior(IAuditLogger audit, ILogger<GateSettlementBehavior> logger)
    : IPipelineBehavior<ConfirmGateSettlement, Result<GateSettlementReceipt>>
{
    public async Task<Result<GateSettlementReceipt>> Handle(ConfirmGateSettlement request,
        RequestHandlerDelegate<Result<GateSettlementReceipt>> next, CancellationToken ct)
    {
        Result<GateSettlementReceipt> result;
        try
        {
            result = await next();
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var code = (error.GetBaseException() as SqlException)?.Number;
            logger.LogWarning("Drawer confirmation {RequestId} failed with {ErrorType}, SQL code {Code}",
                request.RequestId, error.GetType().Name, code);
            return Result<GateSettlementReceipt>.Fail(
                error is DbUpdateConcurrencyException || code is 1205 or 1222 or 2601 or 2627 or 51001 or -2
                    ? DrawerErrors.Conflict("SettlementConcurrencyConflict")
                    : Error.Infra("Finance.SettlementFailed", WorkflowMessages.Get("Finance.SettlementFailed")));
        }
        if (result.IsSuccess)
        {
            var r = result.Value;
            try
            {
                await audit.LogAsync(new AuditLogEntry("GateSettlementConfirmed", "Finance", UserId: r.SupervisorUserId,
                    GateId: r.GateId, Extra: new { r.GateSettlementId, r.RequestId, r.TotalAmount, r.TransactionCount,
                        r.SettledAtUtc, r.ParkingSettlementIds, r.MembershipSettlementIds }), CancellationToken.None);
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Post-commit audit failed for gate settlement {Id}", r.GateSettlementId);
            }
        }
        return result;
    }
}
