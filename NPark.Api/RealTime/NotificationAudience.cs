using BuildingBlock.Application.Repositories;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Application.Abstraction.Security;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;

namespace NPark.Api.RealTime;

// Group names contain the immutable grant, not just a reusable gate ID. Every send
// resolves current grants from SQL, including when logout happened on a different node.
public sealed class NotificationAudience(IServiceScopeFactory scopes)
{
    private static string Group(Guid gate, Guid user, Guid role, Guid? grant, Guid? session) =>
        $"gate:{gate:N}:{role:N}:{user:N}:{grant:N}:{session:N}";

    public async Task ConnectAsync(HubCallerContext context, IGroupManager groups, bool allowDashboard)
    {
        await using var scope = scopes.CreateAsyncScope();
        var access = scope.ServiceProvider.GetRequiredService<OperationalGateAccess>();
        var ct = context.ConnectionAborted;
        var actor = await access.ResolveAsync(context.User, GatePurpose.Read, ct);
        var dashboard = allowDashboard && await access.DashboardAsync(context.User, ct);
        if (actor == null && !dashboard)
        {
            context.Abort();
            return;
        }

        if (actor != null)
        {
            var gate = actor.Gate;
            var admin = context.User!.IsInRole("Admin");
            var cashier = !admin && !actor.Supervisor;
            var role = admin ? SystemRoles.AdminRoleId : actor.Supervisor ? SystemRoles.SupervisorRoleId :
                gate.GateType == GateType.Exit ? SystemRoles.ExitCashierRoleId : SystemRoles.EntranceCashierRoleId;
            await groups.AddToGroupAsync(context.ConnectionId, Group(gate.Id, actor.User, role,
                cashier ? gate.OccupancyId : null, cashier ? gate.OccupancySessionId : null), ct);
        }
        if (dashboard)
        {
            await groups.AddToGroupAsync(context.ConnectionId,
                $"dashboard:{Guid.Parse(context.User!.FindFirst("userId")!.Value):N}", ct);
            if (context.User.GetPermissions().Contains("GetTickets", StringComparer.OrdinalIgnoreCase) &&
                context.User.GetPermissions().Contains("ReadMembershipHistory", StringComparer.OrdinalIgnoreCase))
            {
                var group = $"dashboard-v2:{Guid.Parse(context.User.FindFirst("userId")!.Value):N}";
                if ((await DashboardV2GroupsAsync(ct)).Contains(group))
                    await groups.AddToGroupAsync(context.ConnectionId, group, ct);
            }
        }
    }

    public async Task<IReadOnlyList<string>> DashboardV2GroupsAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IDbContextProvider>().Context;
        var users = await db.Set<User>().AsNoTracking().Where(u => u.RoleId == SystemRoles.AdminRoleId &&
            u.Role.GetPermissions.Any(p => p.Permission.NameEn == "ViewMembershipFinance") &&
            u.Role.GetPermissions.Any(p => p.Permission.NameEn == "GetTickets") &&
            u.Role.GetPermissions.Any(p => p.Permission.NameEn == "ReadMembershipHistory"))
            .Select(u => u.Id).ToListAsync(ct);
        return users.Select(id => $"dashboard-v2:{id:N}").ToArray();
    }

    public async Task<IReadOnlyList<string>> ResolveAsync(Guid gateId, bool parking = false, bool dashboard = false,
        CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IDbContextProvider>().Context;
        var gates = db.Set<ParkingGate>().AsNoTracking().Where(g => g.Id == gateId);
        if (parking)
            gates = db.Set<ParkingGate>().AsNoTracking().Where(g => g.GateType == GateType.Exit &&
                db.Set<ParkingGate>().Any(origin => origin.Id == gateId &&
                    origin.ParkingSystemConfigurationId == g.ParkingSystemConfigurationId));
        var rows = await (from gate in gates
            from user in db.Set<User>()
            where user.Role.GetPermissions.Any(p => p.Permission.NameEn == "GetTickets") &&
                (gate.GateType == GateType.Entrance || gate.GateType == GateType.Exit) &&
                (user.RoleId == SystemRoles.SupervisorRoleId ||
                    (!gate.IsAssigned || gate.AssignedTo == null || gate.AssignedTo == user.Id) &&
                    (user.RoleId == SystemRoles.AdminRoleId || gate.IsOccupied == true && gate.OccupiedBy == user.Id &&
                        gate.OccupancyId != null && gate.OccupancySessionId != null &&
                        user.RoleId == (gate.GateType == GateType.Exit
                            ? SystemRoles.ExitCashierRoleId : SystemRoles.EntranceCashierRoleId)))
            select new { Gate = gate.Id, user.Id, user.RoleId, gate.OccupancyId, gate.OccupancySessionId }).ToListAsync(ct);
        var groups = rows.Select(row =>
        {
            var cashier = row.RoleId == SystemRoles.EntranceCashierRoleId || row.RoleId == SystemRoles.ExitCashierRoleId;
            return Group(row.Gate, row.Id, row.RoleId, cashier ? row.OccupancyId : null, cashier ? row.OccupancySessionId : null);
        }).ToList();
        if (dashboard)
        {
            var admins = await db.Set<User>().Where(u => u.RoleId == SystemRoles.AdminRoleId &&
                u.Role.GetPermissions.Any(p => p.Permission.NameEn == "ViewMembershipFinance")).Select(u => u.Id).ToListAsync(ct);
            groups.AddRange(admins.Select(id => $"dashboard:{id:N}"));
        }
        return groups;
    }

    public async Task<Guid?> ControllerGateAsync(string controller, CancellationToken ct)
    {
        if (!ushort.TryParse(controller, out var id) || id == 0 || controller != id.ToString()) return null;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IDbContextProvider>().Context;
        var gates = await db.Set<ParkingGate>().Where(g => g.ControlIp == controller).Select(g => g.Id).Take(2).ToListAsync(ct);
        return gates is [var gate] ? gate : null;
    }
}
