using System.Security.Claims;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Abstraction.Security;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;

namespace NPark.Application.Services;

public enum GatePurpose { Exit, Payment, Verify, Entry, Read, Manual, Balance, Configuration, Reconcile, ActiveTicketsRead }

public sealed record GateActor(Guid User, ParkingGate Gate, bool Supervisor);

// A signed token identifies the grant. Only the current database owner can use it.
public sealed class OperationalGateAccess(IDbContextProvider provider, IHttpContextAccessor http, IEntryLock locks)
{
    public static readonly Error Denied = Error.Security("Gate.Forbidden", "An authorized gate session is required.");

    public Task<GateActor?> CurrentAsync(GatePurpose purpose, CancellationToken ct, Guid? requestedGate = null) =>
        ResolveAsync(http.HttpContext?.User, purpose, ct, requestedGate);

    public async Task<GateActor?> ResolveAsync(ClaimsPrincipal? principal, GatePurpose purpose, CancellationToken ct,
        Guid? requestedGate = null)
    {
        if (principal?.Identity?.IsAuthenticated != true ||
            !Id(principal, JwtClaimTypesCustom.UserId, out var user) ||
            !Id(principal, JwtClaimTypesCustom.GateId, out var gateId) ||
            requestedGate.HasValue && requestedGate != gateId) return null;

        var role = principal.GetRole();
        var supervisor = role == "Supervisor";
        var admin = role == "Admin";
        var entrance = role == "EntranceCashier";
        var exit = role == "ExitCashier";
        if (purpose switch
        {
            GatePurpose.Exit => !exit,
            GatePurpose.ActiveTicketsRead => !exit && !supervisor,
            GatePurpose.Entry => !entrance && !admin,
            GatePurpose.Payment or GatePurpose.Verify => !entrance && !exit,
            GatePurpose.Balance or GatePurpose.Configuration => !entrance && !exit && !supervisor,
            GatePurpose.Reconcile => !supervisor,
            _ => !entrance && !exit && !supervisor && !admin
        }) return null;

        var roleId = entrance ? SystemRoles.EntranceCashierRoleId : exit ? SystemRoles.ExitCashierRoleId :
            supervisor ? SystemRoles.SupervisorRoleId : SystemRoles.AdminRoleId;
        var permission = supervisor && purpose is GatePurpose.Balance or GatePurpose.Reconcile ? "CollectTickets" :
            purpose == GatePurpose.Entry || entrance && purpose == GatePurpose.Payment ? "GenerateTicket" : "GetTickets";
        if (!principal.GetPermissions().Contains(permission, StringComparer.OrdinalIgnoreCase)) return null;

        var db = provider.Context;
        // Take the same cashier -> gate locks as selection/logout, before any ticket locks.
        if ((entrance || exit) && db.Database.CurrentTransaction != null &&
            !await locks.OccupancyAsync(user, gateId, ct)) return null;

        var gate = await db.Set<ParkingGate>().AsNoTracking().SingleOrDefaultAsync(g => g.Id == gateId &&
            db.Set<User>().Any(u => u.Id == user && u.RoleId == roleId &&
                u.Role.GetPermissions.Any(p => p.Permission.NameEn == permission)), ct);
        if (gate == null || gate.GateType is not (GateType.Entrance or GateType.Exit) ||
            purpose == GatePurpose.ActiveTicketsRead && gate.GateType != GateType.Exit ||
            !supervisor && gate.IsAssigned && gate.AssignedTo.HasValue && gate.AssignedTo != user) return null;

        if (entrance || exit)
        {
            if (gate.GateType != (entrance ? GateType.Entrance : GateType.Exit) ||
                !Id(principal, JwtClaimTypesCustom.OccupancyId, out var grant) ||
                !Id(principal, JwtClaimTypesCustom.SessionId, out var session) ||
                gate.IsOccupied != true || gate.OccupiedBy != user || gate.OccupancyId != grant ||
                gate.OccupancySessionId != session) return null;
        }
        return new(user, gate, supervisor);
    }

    public async Task<bool> DashboardAsync(ClaimsPrincipal? principal, CancellationToken ct) =>
        principal?.Identity?.IsAuthenticated == true && principal.GetRole() == "Admin" &&
        Id(principal, JwtClaimTypesCustom.UserId, out var user) &&
        principal.GetPermissions().Contains("ViewMembershipFinance", StringComparer.OrdinalIgnoreCase) &&
        await provider.Context.Set<User>().AnyAsync(u => u.Id == user && u.RoleId == SystemRoles.AdminRoleId &&
            u.Role.GetPermissions.Any(p => p.Permission.NameEn == "ViewMembershipFinance"), ct);

    private static bool Id(ClaimsPrincipal principal, string name, out Guid value) =>
        Guid.TryParse(principal.FindFirstValue(name), out value) && value != Guid.Empty;
}
