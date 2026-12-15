using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Services;
using NPark.Application.Feature.TicketsManagement.Command.ColletByCachier;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.CalculateSalary
{
    public sealed class CalculateSalaryCommandHandler(IUnitOfWork db, ExitQuoteCalculator calculator,
        ExitPricingAccess access, IParkingFinanceLock locks, SanctionCatalogSelection catalog,
        ITicketExitEligibilityService eligibility)
        : ICommandHandler<CalculateSalaryCommand, CalculateSalaryCommandResponse>
    {
        public async Task<Result<CalculateSalaryCommandResponse>> Handle(CalculateSalaryCommand request, CancellationToken ct)
        {
            var gate = await access.GateAsync(ct);
            if (gate == null) return Result<CalculateSalaryCommandResponse>.Fail(FinanceAccess.Denied);
            await locks.TicketAsync(request.TicketId, ct);
            var ticket = await db.Repository<Ticket>().GetByIdAsync(request.TicketId, ct);
            if (ticket is null)
                return Result<CalculateSalaryCommandResponse>.Fail(TicketExitEligibilityService.AsError("TicketNotFound"));
            if (!await access.CanAccessAsync(ticket, gate, ct))
                return Result<CalculateSalaryCommandResponse>.Fail(FinanceAccess.Denied);
            if (ticket.EntryConfirmationStatus == EntryConfirmationStatus.Pending)
                return Result<CalculateSalaryCommandResponse>.Fail(TicketExitEligibilityService.AsError("EntryNotConfirmed"));
            if (ticket.EndDate.HasValue)
                return Result<CalculateSalaryCommandResponse>.Fail(TicketExitEligibilityService.AsError("TicketAlreadyExited"));

            if (!ticket.IsSubscriber && !ticket.IsCashierCollected)
            {
                if (ticket.HasBasePaymentEvidence() || await BasePaymentChecks.HasPriorEvidenceAsync(db, ticket.Id, ct))
                    return Result<CalculateSalaryCommandResponse>.Fail(BasePaymentChecks.Unverified);
                if (await TicketExitEligibilityService.FindReservationAsync(db, ticket.Id, ct) is { })
                    return Result<CalculateSalaryCommandResponse>.Fail(TicketExitEligibilityService.AsError("GateOperationPending"));

                var configuration = await db.Repository<ParkingSystemConfiguration>().GetByIdAsync(gate.ParkingSystemConfigurationId, ct);
                if (configuration is null)
                    return Result<CalculateSalaryCommandResponse>.Fail(Error.NotFound("Configuration.NotFound", ErrorMessage.Configuration_NotFound));
                if ((ticket.PricingModeSnapshot ?? configuration.PriceType) == PriceType.Exit)
                {
                    var quote = await calculator.QuoteAsync(ticket, configuration, ct);
                    if (quote.IsFailure) return Result<CalculateSalaryCommandResponse>.Fail(quote.Errors);
                    ticket.SetPrice(quote.Value);
                }
            }

            var selection = await catalog.LoadAsync(request.SanctionIds, ct);
            if (selection.IsFailure)
                return Result<CalculateSalaryCommandResponse>.Fail(selection.Errors);

            var assessment = await eligibility.EvaluateAsync(ticket, gate.Id, ct);
            return Result<CalculateSalaryCommandResponse>.Ok(
                CalculateSalaryCommandResponse.From(ticket, assessment, selection.Value.Sum(x => x.Amount)));
        }
    }
}
