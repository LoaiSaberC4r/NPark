using System.Data;
using System.Globalization;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Domain.Entities;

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

    public async Task<Result<AddTicketCommandResponse>> ReadAsync(Guid id, (Guid GateId, Guid UserId) actor, CancellationToken ct)
    {
        // Both state machines commit together. Hold the read locks through the lookup so a
        // concurrent completion or retry cannot mix request and attempt versions in the response.
        await using var read = await db.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var snapshot = await (from request in provider.Context.Set<PendingEntryRequest>().AsNoTracking()
            join attempt in provider.Context.Set<GateOperation>().AsNoTracking() on request.CurrentOperationId equals (Guid?)attempt.Id
            where request.Id == id && request.GateId == actor.GateId && (request.UserId == actor.UserId || request.HardwareEventId != null)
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
