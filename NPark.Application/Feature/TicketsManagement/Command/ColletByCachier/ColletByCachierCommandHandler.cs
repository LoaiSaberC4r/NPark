using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.Finance;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.ColletByCachier;

public sealed class ColletByCachierCommandHandler(IUnitOfWork db, IHttpContextAccessor http,
    ITokenReader tokens, ParkingBusinessClock clock, ExitQuoteCalculator calculator, IParkingFinanceLock locks) : ICommandHandler<ColletByCachierCommand>
{
    public async Task<Result> Handle(ColletByCachierCommand request, CancellationToken ct)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true || principal.GetGateId(tokens) is not Guid gateId ||
            principal.GetUserId(tokens) is not Guid cashierId)
            return Result.Fail(new Error("Token.Missing", ErrorMessage.TokenInfo_Missing, ErrorType.Security));

        if (request.RequireExpectedAmount && request.ExpectedBasePrice == null)
            return Result.Fail(Error.Validation("BaseQuoteRequired", "Provide the confirmed base amount."));
        var gate = await db.Repository<ParkingGate>().GetByIdAsync(gateId, ct);
        if (gate is null)
            return Result.Fail(new Error("Gate.NotFound", ErrorMessage.GateNotFound, ErrorType.NotFound));
        if (!await BasePaymentChecks.IsCashierAsync(db, principal, cashierId, gate, ct))
            return Result.Fail(FinanceAccess.Denied);
        await locks.TicketAsync(request.TicketId, ct);
        var ticket = await db.Repository<Ticket>().GetByIdAsync(request.TicketId, ct);
        if (ticket is null)
            return Result.Fail(TicketExitEligibilityService.AsError("TicketNotFound"));

        var configuration = await db.Repository<ParkingSystemConfiguration>().GetByIdAsync(gate.ParkingSystemConfigurationId, ct);
        var mode = ticket.PricingModeSnapshot ?? configuration?.PriceType;
        if (!mode.HasValue)
            return Result.Fail(new Error("Configuration.NotFound", ErrorMessage.Configuration_NotFound, ErrorType.NotFound));

        var isEntry = mode == PriceType.Enter;
        if (!BasePaymentChecks.MatchesMode(gate, mode.Value) ||
            !await BasePaymentChecks.InScopeAsync(db, gate, ticket.GateId, ct))
            return Result.Fail(new Error("Gate.InvalidForBasePayment", ErrorMessage.GateNotFound, ErrorType.Security));

        if (ticket.EntryConfirmationStatus == EntryConfirmationStatus.Pending)
            return Result.Fail(TicketExitEligibilityService.AsError("EntryNotConfirmed"));
        if (await db.AnyWithSpecAsync(new Matching<TicketArchive>(x => x.Id == ticket.Id), ct))
            return Result.Fail(TicketExitEligibilityService.AsError("TicketArchived"));
        if (ticket.EndDate.HasValue)
            return Result.Fail(TicketExitEligibilityService.AsError("TicketAlreadyExited"));
        if (ticket.IsCashierCollected && ticket.Price > 0 &&
            (ticket.BasePaymentCashierId != cashierId || ticket.BasePaymentGateId != gateId))
            return Result.Fail(Error.Conflict("BaseAlreadyPaid", "This payment was confirmed by another cashier or gate."));
        if (request.ExpectedBasePrice is decimal expected && expected != ticket.Price)
            return Result.Fail(Error.Conflict("BaseQuoteChanged", "The confirmed amount must match the current base quote."));
        if (ticket.IsCashierCollected)
        {
            if (ticket.Price == 0 && ticket.BasePaymentStatus == BasePaymentStatus.NoCharge)
                return Result.Ok();
            if (ticket.Price <= 0 || ticket.BasePaymentStatus != BasePaymentStatus.Paid ||
                ticket.BasePaymentConfirmedAtUtc is not DateTime paid || ticket.PricingModeSnapshot == null ||
                await BasePaymentChecks.ConflictsAsync(db, ticket.Id, cashierId, gateId, ticket.Price, paid, mode.Value, ct))
                return Result.Fail(BasePaymentChecks.Unverified);
            return Result.Ok();
        }
        if (ticket.HasBasePaymentEvidence() || await BasePaymentChecks.HasPriorEvidenceAsync(db, ticket.Id, ct))
            return Result.Fail(BasePaymentChecks.Unverified);
        if (await TicketExitEligibilityService.FindReservationAsync(db, ticket.Id, ct) is { })
            return Result.Fail(TicketExitEligibilityService.AsError("GateOperationPending"));
        if (!ticket.BasePriceCalculated && !isEntry)
            return Result.Fail(new Error("BaseQuoteRequired", "Calculate the base fee before confirming payment.", ErrorType.Conflict));

        if (!isEntry)
        {
            if (configuration == null)
                return Result.Fail(Error.NotFound("Configuration.NotFound", ErrorMessage.Configuration_NotFound));
            var current = await calculator.QuoteAsync(ticket, configuration, ct);
            if (current.IsFailure) return Result.Fail(current.Errors);
            if (current.Value != ticket.Price)
                return Result.Fail(Error.Conflict("BaseQuoteChanged", "Recalculate the base fee before accepting payment."));
        }
        ticket.ConfirmBasePayment(cashierId, gateId, clock.UtcNow, mode);
        return Result.Ok();
    }
}
