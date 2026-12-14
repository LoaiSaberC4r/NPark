using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.Finance;
using NPark.Application.Services;
using NPark.Domain.FileNames;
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
        await locks.TicketAsync(request.TicketId, ct);
        var ticket = await db.Repository<Ticket>().GetByIdAsync(request.TicketId, ct);
        if (ticket is null)
            return Result.Fail(TicketExitEligibilityService.AsError("TicketNotFound"));

        var gate = await db.Repository<ParkingGate>().GetByIdAsync(gateId, ct);
        if (gate is null)
            return Result.Fail(new Error("Gate.NotFound", ErrorMessage.GateNotFound, ErrorType.NotFound));
        var configuration = await db.Repository<ParkingSystemConfiguration>().GetByIdAsync(gate.ParkingSystemConfigurationId, ct);
        var mode = ticket.PricingModeSnapshot ?? configuration?.PriceType;
        if (!mode.HasValue)
            return Result.Fail(new Error("Configuration.NotFound", ErrorMessage.Configuration_NotFound, ErrorType.NotFound));

        var isEntry = mode == PriceType.Enter;
        if (gate.GateType != (isEntry ? GateType.Entrance : GateType.Exit) ||
            !principal.IsInRole(isEntry ? "EntranceCashier" : "ExitCashier") ||
            isEntry && ticket.GateId != gateId ||
            !await db.AnyWithSpecAsync(new Matching<User>(x => x.Id == cashierId &&
                x.RoleId == (isEntry ? SystemRoles.EntranceCashierRoleId : SystemRoles.ExitCashierRoleId)), ct) ||
            !await db.AnyWithSpecAsync(new Matching<ParkingGate>(g => g.Id == ticket.GateId &&
                g.ParkingSystemConfigurationId == gate.ParkingSystemConfigurationId), ct))
            return Result.Fail(new Error("Gate.InvalidForBasePayment", ErrorMessage.GateNotFound, ErrorType.Security));

        if (ticket.EntryConfirmationStatus == EntryConfirmationStatus.Pending)
            return Result.Fail(TicketExitEligibilityService.AsError("EntryNotConfirmed"));
        if (await db.AnyWithSpecAsync(new Matching<TicketArchive>(x => x.Id == ticket.Id), ct))
            return Result.Fail(TicketExitEligibilityService.AsError("TicketArchived"));
        if (ticket.EndDate.HasValue)
            return Result.Fail(TicketExitEligibilityService.AsError("TicketAlreadyExited"));
        if (request.ExpectedBasePrice is decimal expected && expected != ticket.Price)
            return Result.Fail(new Error("BaseQuoteChanged", "The confirmed amount must match the current base quote.", ErrorType.Conflict));
        if (ticket.IsCashierCollected)
            return ticket.Price == 0 || ticket.BasePaymentCashierId == cashierId && ticket.BasePaymentGateId == gateId
                ? Result.Ok() : Result.Fail(Error.Conflict("BaseAlreadyPaid", "This payment was confirmed by another cashier or gate."));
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
