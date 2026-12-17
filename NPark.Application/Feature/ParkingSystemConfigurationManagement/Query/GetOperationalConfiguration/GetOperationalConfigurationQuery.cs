using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Services;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.ParkingSystemConfigurationManagement.Query.GetOperationalConfiguration;

public sealed record GetOperationalConfigurationQuery : IQuery<OperationalConfiguration>;
public sealed record OperationalConfiguration(Guid GateId, int PriceType);

internal sealed class GetOperationalConfigurationQueryHandler(IDbContextProvider provider, OperationalGateAccess access)
    : IQueryHandler<GetOperationalConfigurationQuery, OperationalConfiguration>
{
    private static readonly Error Forbidden = Error.Security("Configuration.GateForbidden",
        "An authorized gate session is required.");

    public async Task<Result<OperationalConfiguration>> Handle(GetOperationalConfigurationQuery request, CancellationToken ct)
    {
        if (await access.CurrentAsync(GatePurpose.Configuration, ct) is not { Gate: var gate })
            return Result<OperationalConfiguration>.Fail(Forbidden);

        // Zero is a real entrance price mode. A missing row must remain null.
        var mode = await provider.Context.Set<ParkingSystemConfiguration>()
            .Where(c => c.Id == gate.ParkingSystemConfigurationId)
            .Select(c => (PriceType?)c.PriceType).SingleOrDefaultAsync(ct);
        if (mode is not (PriceType.Enter or PriceType.Exit))
            return Result<OperationalConfiguration>.Fail(Error.Conflict("Configuration.OperationalUnavailable",
                "The gate has no valid pricing configuration."));

        return Result<OperationalConfiguration>.Ok(new(gate.Id, (int)mode.Value));
    }
}
