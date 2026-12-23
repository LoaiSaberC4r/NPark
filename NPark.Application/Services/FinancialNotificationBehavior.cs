using IResult = BuildingBlock.Domain.Results.IResult;
using MediatR;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.ParkingMembershipsManagement;
using NPark.Application.Feature.ParkingMembershipsManagement.Command.Add;
using NPark.Application.Feature.TicketExceedTransactionsManagement.Command.Create;
using NPark.Application.Feature.TicketsManagement.Command.ColletByCachier;
using NPark.Application.Feature.TicketsManagement.Command.Add;

namespace NPark.Application.Services;

// Registered outside TransactionBehavior. A replay may invalidate again without changing any financial record.
internal sealed class FinancialNotificationBehavior<TRequest, TResponse>(IHttpContextAccessor http,
    IRealtimeNotifier notifier, ILogger<FinancialNotificationBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : notnull
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var response = await next();
        if (response is IResult { IsSuccess: true } &&
            (request is ColletByCachierCommand or CreateTicketExceedTransactionCommand or ConfirmParkingSettlement or
                VerifyBasePayment or SettleFinancialRecords or ConfirmGateSettlement or ConfirmMembershipSettlement ||
                request is AddParkingMembershipCommand or RenewParkingMembershipCommand &&
                    response is BuildingBlock.Domain.Results.Result<MembershipReceipt> { Value.PaymentConfirmed: true } ||
                request is AddTicketCommand &&
                response is BuildingBlock.Domain.Results.Result<AddTicketCommandResponse> { Value.PaymentConfirmed: true }) &&
            Guid.TryParse(http.HttpContext?.User.FindFirst(JwtClaimTypesCustom.GateId)?.Value, out var gate))
        {
            try
            {
                await notifier.InvalidateAsync(gate, true, request is ColletByCachierCommand or CreateTicketExceedTransactionCommand or VerifyBasePayment)
                    .WaitAsync(TimeSpan.FromSeconds(1));
            }
            catch (Exception e) { logger.LogWarning(e, "Financial refresh failed for gate {GateId}", gate); }
        }
        return response;
    }
}
