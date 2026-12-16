using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Abstraction.Security;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;

namespace NPark.Application.Feature.Finance;

internal sealed record FinanceActor(Guid Id, Guid? GateId, bool Global, bool Parking, bool Membership);

internal sealed class FinanceAccess(IDbContextProvider provider, IHttpContextAccessor http)
{
    internal static readonly Error Denied = Error.Security("Finance.Forbidden", "Financial access denied.");

    // This authorization is deliberately separate from settlement and general finance access.
    public async Task<(Guid User, Guid Gate, bool Supervisor)?> EntranceBalanceAsync(Guid? requestedGate, CancellationToken ct)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(principal.FindFirst(JwtClaimTypesCustom.UserId)?.Value, out var user) ||
            !Guid.TryParse(principal.FindFirst(JwtClaimTypesCustom.GateId)?.Value, out var gate) ||
            requestedGate.HasValue && requestedGate != gate)
            return null;

        var supervisor = principal.IsInRole("Supervisor");
        var role = supervisor ? SystemRoles.SupervisorRoleId : SystemRoles.EntranceCashierRoleId;
        var permission = supervisor ? "CollectTickets" : "GetTickets";
        var hasGrant = Guid.TryParse(principal.FindFirst(JwtClaimTypesCustom.OccupancyId)?.Value, out var grant);
        if (!principal.GetPermissions().Contains(permission, StringComparer.OrdinalIgnoreCase) ||
            !supervisor && (!principal.IsInRole("EntranceCashier") || !hasGrant || grant == Guid.Empty))
            return null;

        var db = provider.Context;
        if (!await db.Set<User>().AsNoTracking().AnyAsync(u => u.Id == user && u.RoleId == role &&
                u.Role.GetPermissions.Any(p => p.Permission.NameEn == permission), ct) ||
            !await db.Set<ParkingGate>().AsNoTracking().AnyAsync(g => g.Id == gate && g.GateType == GateType.Entrance &&
                (supervisor || g.IsOccupied == true && g.OccupiedBy == user && g.OccupancyId == grant &&
                    (!g.IsAssigned || g.AssignedTo == null || g.AssignedTo == user)), ct))
            return null;
        return (user, gate, supervisor);
    }

    // A missing gate can mean a membership office. A malformed or deleted gate never does.
    public async Task<FinanceActor?> ReadAsync(CancellationToken ct, bool settlement = false)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !Guid.TryParse(principal.FindFirst(JwtClaimTypesCustom.UserId)?.Value, out var userId))
            return null;

        var db = provider.Context;
        Guid? gate = null;
        if (principal.FindFirst(JwtClaimTypesCustom.GateId) is { } claim)
        {
            if (!Guid.TryParse(claim.Value, out var id) || !await db.Set<ParkingGate>().AnyAsync(g => g.Id == id, ct))
                return null;
            gate = id;
        }

        bool Has(string permission) => principal.GetPermissions().Contains(permission, StringComparer.OrdinalIgnoreCase);
        var role = await db.Set<User>().Where(u => u.Id == userId).Select(u => u.RoleId).SingleOrDefaultAsync(ct);
        if (!settlement && role == SystemRoles.AdminRoleId && principal.IsInRole("Admin") && Has("ViewMembershipFinance"))
            return new(userId, null, true, true, true);

        if (role != SystemRoles.SupervisorRoleId || !principal.IsInRole("Supervisor"))
            return null;
        var parking = gate.HasValue && Has("CollectTickets");
        var membership = Has("SettleMemberships");
        return parking || (!settlement && membership) ? new(userId, gate, false, parking, membership) : null;
    }
}

public interface IParkingFinanceLock
{
    Task TicketAsync(Guid id, CancellationToken ct);
    Task GateAsync(Guid id, CancellationToken ct);
    Task RequestAsync(Guid id, CancellationToken ct);
}

public sealed class ExitPricingAccess(IDbContextProvider provider, IHttpContextAccessor http, ITokenReader tokens)
{
    public async Task<ParkingGate?> GateAsync(CancellationToken ct)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true || !principal.IsInRole("ExitCashier") ||
            principal.GetGateId(tokens) is not Guid gate || principal.GetUserId(tokens) is not Guid user ||
            !await provider.Context.Set<User>().AnyAsync(x => x.Id == user && x.RoleId == SystemRoles.ExitCashierRoleId, ct))
            return null;
        return await provider.Context.Set<ParkingGate>().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == gate && x.GateType == GateType.Exit, ct);
    }

    public async Task<bool> CanAccessAsync(Ticket ticket, ParkingGate gate, CancellationToken ct) =>
        await provider.Context.Set<ParkingGate>().AnyAsync(x => x.Id == ticket.GateId &&
            x.ParkingSystemConfigurationId == gate.ParkingSystemConfigurationId, ct) &&
        !await provider.Context.Set<TicketArchive>().AnyAsync(x => x.Id == ticket.Id, ct);
}
