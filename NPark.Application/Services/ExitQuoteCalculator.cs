using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Feature.PricingSchemaManagement;
using NPark.Application.Specifications.OrderPriceSchemaSpecification;
using NPark.Domain.Entities;
using NPark.Domain.Resource;

namespace NPark.Application.Services;

public sealed class ExitQuoteCalculator(IGenericRepository<OrderPricingSchema> schemas, ParkingBusinessClock clock)
{
    public async Task<Result<decimal>> QuoteAsync(Ticket ticket, ParkingSystemConfiguration configuration, CancellationToken ct)
    {
        var order = await schemas.ListWithSpecAsync(new OrderPriceSchemaSpec(), ct);
        if (order.Any(item => item.Count <= 0 || item.PricingScheme?.CanPriceExit() != true)
            || order.Select(item => item.Count).Distinct().Count() != order.Count)
            return Result<decimal>.Fail(Error.Conflict("PricingScheme.Exit.InvalidConfiguration",
                PricingSchemeRules.Message("PricingScheme.Exit.InvalidConfiguration")));

        var duration = clock.LocalNow - ticket.StartDate;
        if (duration <= TimeSpan.Zero || IsWithinGracePeriod(duration, configuration.GracePeriod))
            return Result<decimal>.Ok(0);
        if (order.Count == 0)
            return Result<decimal>.Fail(Error.Conflict("PricingSchema.NotConfigured", ErrorMessage.PricingSchema_NotFound));
        return Result<decimal>.Ok(CalculateTotalSalary(duration, order));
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
