using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.PricingSchemaManagement;
using NPark.Application.Services;
using NPark.Application.Specifications.OrderPriceSchemaSpecification;
using NPark.Application.Specifications.ParkingSystemConfigurationSpec;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.CalculateSalary
{
    public sealed class CalculateSalaryCommandHandler(IUnitOfWork db, IGenericRepository<OrderPricingSchema> schemas,
        ILogger<CalculateSalaryCommandHandler> logger, ParkingBusinessClock clock, SanctionCatalogSelection catalog,
        ITicketExitEligibilityService eligibility, IHttpContextAccessor http, ITokenReader tokens)
        : ICommandHandler<CalculateSalaryCommand, CalculateSalaryCommandResponse>
    {
        public async Task<Result<CalculateSalaryCommandResponse>> Handle(CalculateSalaryCommand request, CancellationToken ct)
        {
            var ticket = await db.Repository<Ticket>().GetByIdAsync(request.TicketId, ct);
            if (ticket is null)
                return Result<CalculateSalaryCommandResponse>.Fail(TicketExitEligibilityService.AsError("TicketNotFound"));
            if (ticket.EndDate.HasValue)
                return Result<CalculateSalaryCommandResponse>.Fail(TicketExitEligibilityService.AsError("TicketAlreadyExited"));

            if (!ticket.IsSubscriber && !ticket.IsCashierCollected)
            {
                if (await TicketExitEligibilityService.FindReservationAsync(db, ticket.Id, ct) is { })
                    return Result<CalculateSalaryCommandResponse>.Fail(TicketExitEligibilityService.AsError("GateOperationPending"));

                var configuration = await db.FirstOrDefaultWithSpecAsync(
                    new GetParkingSystemConfigurationForUpdateSpecification(), ct);
                if (configuration is null)
                    return Result<CalculateSalaryCommandResponse>.Fail(
                        new Error("Configuration.NotFound", ErrorMessage.Configuration_NotFound, ErrorType.NotFound));
                if ((ticket.PricingModeSnapshot ?? configuration.PriceType) == PriceType.Exit)
                {
                    var order = await schemas.ListWithSpecAsync(new OrderPriceSchemaSpec(), ct);
                    if (order.Any(item => item.Count <= 0 || item.PricingScheme?.CanPriceExit() != true)
                        || order.Select(item => item.Count).Distinct().Count() != order.Count)
                    {
                        logger.LogWarning("The configured exit pricing order contains invalid tiers.");
                        return Result<CalculateSalaryCommandResponse>.Fail(new Error("PricingScheme.Exit.InvalidConfiguration",
                            PricingSchemeRules.Message("PricingScheme.Exit.InvalidConfiguration"), ErrorType.Conflict));
                    }

                    var duration = clock.LocalNow - ticket.StartDate;
                    if (duration <= TimeSpan.Zero || IsWithinGracePeriod(duration, configuration.GracePeriod))
                        ticket.SetPrice(0m);
                    else if (order.Count == 0)
                        return Result<CalculateSalaryCommandResponse>.Fail(new Error("PricingSchema.NotConfigured",
                            ErrorMessage.PricingSchema_NotFound, ErrorType.Conflict));
                    else
                        ticket.SetPrice(CalculateTotalSalary(duration, order));
                }
            }

            var selection = await catalog.LoadAsync(request.SanctionIds, ct);
            if (selection.IsFailure)
                return Result<CalculateSalaryCommandResponse>.Fail(selection.Errors);

            var assessment = await eligibility.EvaluateAsync(ticket, http.HttpContext?.User.GetGateId(tokens), ct);
            return Result<CalculateSalaryCommandResponse>.Ok(
                CalculateSalaryCommandResponse.From(ticket, assessment, selection.Value.Sum(x => x.Amount)));
        }

        private static decimal CalculateTotalSalary(TimeSpan remaining, IReadOnlyList<OrderPricingSchema> order)
        {
            decimal totalSalary = 0m;
            for (var i = 0; i < order.Count - 1 && remaining > TimeSpan.Zero; i++)
            {
                var scheme = order[i].PricingScheme;
                remaining -= TimeSpan.FromHours(scheme.TotalHours!.Value);
                totalSalary += scheme.Salary;
            }

            if (remaining <= TimeSpan.Zero)
                return totalSalary;

            var final = order[^1].PricingScheme;
            var finalSlots = (int)Math.Ceiling(remaining.TotalHours / final.TotalHours!.Value);
            return totalSalary + finalSlots * final.Salary;
        }

        private static bool IsWithinGracePeriod(TimeSpan duration, TimeSpan? gracePeriod) =>
            gracePeriod is { } grace && duration <= grace;
    }
}
