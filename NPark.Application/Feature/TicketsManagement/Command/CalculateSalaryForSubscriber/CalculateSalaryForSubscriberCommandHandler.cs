using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.TicketsManagement.Command.CalculateSalary;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.TicketsManagement.Command.CalculateSalaryForSubscriber;

public sealed class CalculateSalaryForSubscriberCommandHandler(IUnitOfWork db, ExitPricingAccess access,
    SanctionCatalogSelection catalog, ITicketExitEligibilityService eligibility)
    : ICommandHandler<CalculateSalaryForSubscriberCommand, CalculateSalaryCommandResponse>
{
    public async Task<Result<CalculateSalaryCommandResponse>> Handle(CalculateSalaryForSubscriberCommand request,
        CancellationToken ct)
    {
        var gate = await access.GateAsync(ct);
        if (gate == null) return Result<CalculateSalaryCommandResponse>.Fail(FinanceAccess.Denied);

        // Membership dates govern admission. The issued ticket owns the card snapshot and exit obligations.
        var card = request.CardNumber.Trim();
        var matches = await db.ListWithSpecAsync(new Matching<Ticket>(t => t.IsSubscriber &&
            t.CardNumber == card && t.EndDate == null &&
            t.ParkingGate.ParkingSystemConfigurationId == gate.ParkingSystemConfigurationId, 2), ct);
        if (matches.Count != 1)
            return Result<CalculateSalaryCommandResponse>.Fail(TicketExitEligibilityService.AsError(
                matches.Count == 0 ? "TicketNotFound" : "AmbiguousTicket"));
        var ticket = matches.Single();
        if (ticket.EntryConfirmationStatus == EntryConfirmationStatus.Pending)
            return Result<CalculateSalaryCommandResponse>.Fail(TicketExitEligibilityService.AsError("EntryNotConfirmed"));
        var selection = await catalog.LoadAsync(request.SanctionIds, ct);
        if (selection.IsFailure) return Result<CalculateSalaryCommandResponse>.Fail(selection.Errors);
        var assessment = await eligibility.EvaluateAsync(ticket, gate.Id, ct);
        return Result<CalculateSalaryCommandResponse>.Ok(
            CalculateSalaryCommandResponse.From(ticket, assessment, selection.Value.Sum(x => x.Amount)));
    }
}
