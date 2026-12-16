using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Abstraction.Security;
using NPark.Domain.Entities;
using NPark.Application.Services;
using NPark.Domain.FileNames;

namespace NPark.Application.Feature.Finance;

internal sealed record FinanceActor(Guid Id, Guid? GateId, bool Global, bool Parking, bool Membership);

internal sealed class FinanceAccess(IDbContextProvider provider, IHttpContextAccessor http)
{
    internal static readonly Error Denied = Error.Security("Finance.Forbidden", "Financial access denied.");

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
        var parking = gate.HasValue && Has("CollectTickets") &&
            await db.Set<User>().AnyAsync(u => u.Id == userId && u.Role.GetPermissions
                .Any(p => p.Permission.NameEn == "CollectTickets"), ct);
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

public sealed class ExitPricingAccess(IDbContextProvider provider, OperationalGateAccess access)
{
    public async Task<ParkingGate?> GateAsync(CancellationToken ct) =>
        (await access.CurrentAsync(GatePurpose.Exit, ct))?.Gate;

    public async Task<bool> CanAccessAsync(Ticket ticket, ParkingGate gate, CancellationToken ct) =>
        await provider.Context.Set<ParkingGate>().AnyAsync(x => x.Id == ticket.GateId &&
            x.ParkingSystemConfigurationId == gate.ParkingSystemConfigurationId, ct) &&
        !await provider.Context.Set<TicketArchive>().AnyAsync(x => x.Id == ticket.Id, ct);
}
