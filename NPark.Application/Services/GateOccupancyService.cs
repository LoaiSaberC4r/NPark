using System.Data;
using System.Security.Claims;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction;
using NPark.Application.Abstraction.Security;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using NPark.Domain.Resource;

namespace NPark.Application.Services;

internal sealed class GateOccupancyService(IDbContextProvider provider, IUnitOfWork unit, IHttpContextAccessor http, IJwtProvider jwt,
    IEntryLock locks, IAuditLogger audit, ILogger<GateOccupancyService> logger)
{
    private DbContext Db => provider.Context;
    private ClaimsPrincipal? Principal => http.HttpContext?.User;
    private static Error Denied => Error.Security("Gate.RoleMismatch", ErrorMessage.GateRoleMismatch);
    private static Error Busy => Error.Conflict("Gate.ConcurrencyConflict", WorkflowMessages.Get("GateConcurrencyConflict"));

    private Guid? Claim(string name) => Principal?.Identity?.IsAuthenticated == true &&
        Guid.TryParse(Principal.FindFirstValue(name), out var id) && id != Guid.Empty ? id : null;

    private async Task<User?> ActorAsync(Guid id, CancellationToken ct)
    {
        var user = await Db.Set<User>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        var role = user?.RoleId;
        var expected = role == SystemRoles.EntranceCashierRoleId ? "EntranceCashier" :
            role == SystemRoles.ExitCashierRoleId ? "ExitCashier" :
            role == SystemRoles.SupervisorRoleId ? "Supervisor" :
            role == SystemRoles.AdminRoleId ? "Admin" : null;
        return expected != null && Principal!.GetRole() == expected ? user : null;
    }

    public async Task<Result<UserTokenDto>> SelectAsync(Guid gateId, CancellationToken ct)
    {
        if (Claim(JwtClaimTypesCustom.UserId) is not Guid userId)
            return Result<UserTokenDto>.Fail(Error.Security("Auth.Token.Invalid", ErrorMessage.AuthTokenInvalid));

        await using var tx = await unit.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (!await locks.OccupancyAsync(userId, gateId, ct)) return Result<UserTokenDto>.Fail(Busy);
        var user = await ActorAsync(userId, ct);
        if (user == null) return Result<UserTokenDto>.Fail(Denied);
        var gate = await Db.Set<ParkingGate>().SingleOrDefaultAsync(g => g.Id == gateId, ct);
        if (gate == null) return Result<UserTokenDto>.Fail(Error.NotFound("Gate.NotFound", ErrorMessage.GateNotFound));

        var entrance = user.RoleId == SystemRoles.EntranceCashierRoleId;
        var exit = user.RoleId == SystemRoles.ExitCashierRoleId;
        if (entrance && gate.GateType != GateType.Entrance || exit && gate.GateType != GateType.Exit)
            return Result<UserTokenDto>.Fail(Denied);
        if (gate.IsAssigned && gate.AssignedTo.HasValue && gate.AssignedTo != userId && user.RoleId != SystemRoles.SupervisorRoleId)
            return Result<UserTokenDto>.Fail(Error.Conflict("Gate.Assigned", ErrorMessage.GateAssignedToAnotherUser));

        if (gate.IsOccupied == true && gate.OccupiedBy != userId)
        {
            var owner = await Db.Set<User>().AsNoTracking().Where(x => x.Id == gate.OccupiedBy)
                .Select(x => new { userId = x.Id, displayName = x.Name }).SingleOrDefaultAsync(ct);
            logger.LogWarning("Gate occupied. UserId {UserId}, GateId {GateId}", userId, gate.Id);
            return Result<UserTokenDto>.Fail(Error.Conflict("Gate.Occupied", ErrorMessage.GateOccupied) with
            {
                PublicExtensions = new Dictionary<string, object?>
                {
                    ["gateId"] = gate.Id, ["gateNumber"] = gate.GateNumber, ["occupiedBy"] = owner,
                    ["occupiedSinceUtc"] = gate.OccupiedTime is DateTime time ? DateTime.SpecifyKind(time, DateTimeKind.Utc) : null
                }
            });
        }

        var session = Claim(JwtClaimTypesCustom.SessionId) ?? Guid.NewGuid();
        if (entrance || exit)
        {
            var other = await Db.Set<ParkingGate>().AsNoTracking().Where(g =>
                g.Id != gateId && g.IsOccupied == true && g.OccupiedBy == userId)
                .Select(g => new { g.Id, g.GateNumber }).FirstOrDefaultAsync(ct);
            if (other != null)
                return Result<UserTokenDto>.Fail(Error.Conflict("Gate.UserAlreadyOccupiesAnotherGate",
                    WorkflowMessages.Get("UserAlreadyOccupiesAnotherGate")) with
                {
                    PublicExtensions = new Dictionary<string, object?> { ["gateId"] = other.Id, ["gateNumber"] = other.GateNumber }
                });
            gate.Occupy(userId, session, DateTime.UtcNow);
        }

        // A failed token generation must never leave an occupied gate behind.
        UserTokenDto token;
        try
        {
            token = await jwt.Generate(user, gate, ct, session, entrance || exit ? gate.OccupancyId : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Gate token generation failed for {UserId} at {GateId}", userId, gateId);
            return Result<UserTokenDto>.Fail(Error.Infra("Gate.Select.Unexpected", ErrorMessage.GateSelectUnexpected));
        }
        token.GateDevicePeripheral = new GateDevicePeripheral
        {
            LprIp = gate.LprIp, PcIp = gate.PcIp, HasLpr = gate.HasLpr, HasPc = gate.HasPc,
            GateNumber = gate.GateNumber, GateType = gate.GateType
        };
        try
        {
            await Db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e is DbUpdateConcurrencyException || e.InnerException is SqlException { Number: 2601 or 2627 })
        {
            logger.LogWarning("Concurrent selection. UserId {UserId}, GateId {GateId}", userId, gate.Id);
            return Result<UserTokenDto>.Fail(Busy);
        }
        await AuditAsync("GateSelected", userId, gate, ct);
        return Result<UserTokenDto>.Ok(token);
    }

    public async Task<Result> LogoutAsync(CancellationToken ct)
    {
        if (Claim(JwtClaimTypesCustom.UserId) is not Guid userId) return Result.Fail(Denied);
        // Pre-selection, legacy, Admin and temporary Supervisor tokens have no release grant.
        if (Claim(JwtClaimTypesCustom.OccupancyId) is not Guid grant || Claim(JwtClaimTypesCustom.GateId) is not Guid gateId)
            return Result.Ok();

        await using var tx = await unit.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (!await locks.OccupancyAsync(userId, gateId, ct)) return Result.Fail(Busy);
        var user = await ActorAsync(userId, ct);
        if (user == null || user.RoleId != SystemRoles.EntranceCashierRoleId && user.RoleId != SystemRoles.ExitCashierRoleId)
            return Result.Fail(Denied);
        var gate = await Db.Set<ParkingGate>().SingleOrDefaultAsync(g => g.Id == gateId, ct);
        if (gate == null || !gate.Release(userId, grant))
        {
            logger.LogInformation("Ignored stale logout. UserId {UserId}, GateId {GateId}", userId, gateId);
            return Result.Ok();
        }
        await Db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await AuditAsync("LogoutSucceeded", userId, gate, ct);
        return Result.Ok();
    }

    private async Task AuditAsync(string name, Guid userId, ParkingGate gate, CancellationToken ct)
    {
        try
        {
            await audit.LogAsync(new AuditLogEntry(EventName: name, EventCategory: name == "GateSelected" ? "Gate" : "Auth",
                IsSuccess: true, StatusCode: name == "GateSelected" ? 200 : 204, UserId: userId, GateId: gate.Id,
                Extra: new { gate.GateNumber, gate.GateType, gate.OccupiedTime }), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not audit {Event} for {UserId} at {GateId}", name, userId, gate.Id);
        }
    }
}
