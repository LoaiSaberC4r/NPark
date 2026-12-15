using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Abstraction.Security;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;

namespace NPark.Application.Feature.ParkingSystemConfigurationManagement.Query.GetOperationalConfiguration;

public sealed record GetOperationalConfigurationQuery : IQuery<OperationalConfiguration>;
public sealed record OperationalConfiguration(Guid GateId, int PriceType);

internal sealed class GetOperationalConfigurationQueryHandler(IDbContextProvider provider, IHttpContextAccessor http)
    : IQueryHandler<GetOperationalConfigurationQuery, OperationalConfiguration>
{
    private static readonly Error Forbidden = Error.Security("Configuration.GateForbidden",
        "An authorized gate session is required.");

    public async Task<Result<OperationalConfiguration>> Handle(GetOperationalConfigurationQuery request, CancellationToken ct)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !principal.GetPermissions().Contains("GetTickets", StringComparer.OrdinalIgnoreCase) ||
            !Guid.TryParse(principal.FindFirst(JwtClaimTypesCustom.UserId)?.Value, out var userId) || userId == Guid.Empty ||
            !Guid.TryParse(principal.FindFirst(JwtClaimTypesCustom.GateId)?.Value, out var gateId) || gateId == Guid.Empty)
            return Result<OperationalConfiguration>.Fail(Forbidden);

        var db = provider.Context;
        var scope = await (from gate in db.Set<ParkingGate>()
                           from user in db.Set<User>()
                           where gate.Id == gateId && user.Id == userId
                           select new
                           {
                               gate.GateType, user.RoleId,
                               // Preserve a missing row as null. Zero is a real entrance price mode.
                               Mode = db.Set<ParkingSystemConfiguration>()
                                   .Where(c => c.Id == gate.ParkingSystemConfigurationId)
                                   .Select(c => (PriceType?)c.PriceType).SingleOrDefault()
                           }).SingleOrDefaultAsync(ct);

        if (scope == null || scope.GateType is not (GateType.Entrance or GateType.Exit))
            return Result<OperationalConfiguration>.Fail(Forbidden);

        var authorized = scope.RoleId == SystemRoles.SupervisorRoleId && principal.IsInRole("Supervisor") ||
            scope.GateType == GateType.Entrance && scope.RoleId == SystemRoles.EntranceCashierRoleId && principal.IsInRole("EntranceCashier") ||
            scope.GateType == GateType.Exit && scope.RoleId == SystemRoles.ExitCashierRoleId && principal.IsInRole("ExitCashier");
        if (!authorized) return Result<OperationalConfiguration>.Fail(Forbidden);

        if (scope.Mode is not (PriceType.Enter or PriceType.Exit))
            return Result<OperationalConfiguration>.Fail(Error.Conflict("Configuration.OperationalUnavailable",
                "The gate has no valid pricing configuration."));

        return Result<OperationalConfiguration>.Ok(new(gateId, (int)scope.Mode.Value));
    }
}
