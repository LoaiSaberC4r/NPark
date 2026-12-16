using System.Data;
using System.Globalization;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;

namespace NPark.Application.Services;

internal sealed class EntryRequestReader(IDbContextProvider provider, IUnitOfWork db, TicketIssuanceService issuance,
    IHttpContextAccessor http, ITokenReader tokens)
{
    public (Guid GateId, Guid UserId)? Actor()
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true || principal.GetGateId(tokens) is not Guid gate ||
            principal.GetUserId(tokens) is not Guid user || gate == Guid.Empty || user == Guid.Empty)
            return null;
        return (gate, user);
    }

    public async Task<PendingEntryRequest?> FindReplayAsync(Guid clientRequestId, CancellationToken ct) =>
        await provider.Context.Set<PendingEntryRequest>().AsNoTracking().SingleOrDefaultAsync(x => x.ClientRequestId == clientRequestId, ct);

    public async Task<Result<AddTicketCommandResponse>> ReadAsync(Guid id, (Guid GateId, Guid UserId) actor, CancellationToken ct,
        bool byClientId = false)
    {
        // Both state machines commit together. Hold the read locks through the lookup so a
        // concurrent completion or retry cannot mix request and attempt versions in the response.
        await using var read = await db.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var context = provider.Context;
        var requests = context.Set<PendingEntryRequest>().AsNoTracking().Where(x => x.GateId == actor.GateId);
        requests = byClientId
            ? requests.Where(x => x.ClientRequestId == id && x.UserId == actor.UserId && x.HardwareEventId == null &&
                context.Set<ParkingGate>().Any(g => g.Id == x.GateId && g.GateType == GateType.Entrance) &&
                context.Set<User>().Any(u => u.Id == actor.UserId &&
                    (u.RoleId == SystemRoles.EntranceCashierRoleId || u.RoleId == SystemRoles.AdminRoleId) &&
                    u.Role.GetPermissions.Any(p => p.Permission.NameEn == "GenerateTicket")))
            : requests.Where(x => x.Id == id && (x.UserId == actor.UserId || x.HardwareEventId != null));
        var snapshot = await (from request in requests
            join attempt in context.Set<GateOperation>().AsNoTracking() on request.CurrentOperationId equals (Guid?)attempt.Id
            where attempt.EntryRequestId == request.Id && attempt.GateId == request.GateId && attempt.UserId == request.UserId
            select new { Entry = request, Operation = attempt }).SingleOrDefaultAsync(ct);
        await read.CommitAsync(ct);
        if (snapshot is null)
            return Result<AddTicketCommandResponse>.Fail(Error("EntryRequestNotFound", ErrorType.NotFound));

        var (entry, operation) = (snapshot.Entry, snapshot.Operation);
        var response = new AddTicketCommandResponse
        {
            EntryRequestId = entry.Id,
            OperationId = operation.Id,
            CommandId = operation.CommandId.ToString(CultureInfo.InvariantCulture),
            Status = operation.Status.ToString(),
            EntryStatus = entry.Status.ToString(),
            IsAutomatic = entry.HardwareEventId.HasValue,
            IsSubscriber = entry.SubscriberId.HasValue,
            PaymentConfirmed = entry.BaseAmount > 0 && entry.PaymentConfirmedAtUtc.HasValue,
            PaidAmount = entry.PaymentConfirmedAtUtc.HasValue ? entry.BaseAmount : 0,
            RetryAllowed = entry.Status == EntryRequestStatus.AttemptFailed,
            ReasonCode = operation.ErrorCode,
            ReasonMessage = operation.ErrorCode is { } reason ? WorkflowMessages.Get(reason) : null
        };
        return Result<AddTicketCommandResponse>.Ok(entry.Status == EntryRequestStatus.Issued
            ? issuance.AddPrintableTicket(response, entry) : response);
    }

    public static bool IsReplay(PendingEntryRequest entry, (Guid GateId, Guid UserId) actor, string fingerprint) =>
        entry.GateId == actor.GateId && entry.UserId == actor.UserId && entry.Fingerprint == fingerprint;

    public static Error Error(string code, ErrorType type = ErrorType.Conflict) => new(code, WorkflowMessages.Get(code), type);
}
