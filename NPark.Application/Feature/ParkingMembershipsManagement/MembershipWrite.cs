using System.Security.Cryptography;
using System.Text.Json;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using MediatR;
using LinqKit;
using NPark.Application.Feature.Finance;
using NPark.Application.Services;
using NPark.Application.Specifications;
using NPark.Domain.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction.Security;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;
using NPark.Domain.FileNames;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.ParkingMembershipsManagement;

public interface IMembershipWrite<TResponse>
{
    TResponse Failure(Error error);
}

public interface IMembershipCommand<T> : ITransactionalCommand<T>, IMembershipWrite<Result<T>>
{
    Result<T> IMembershipWrite<Result<T>>.Failure(Error error) => Result<T>.Fail(error);
}

internal sealed record MembershipActor(Guid Id, string Name, Guid? GateId);

public interface IMembershipRead<TResponse>
{
    TResponse Forbidden();
}

public interface IMembershipReadQuery<T> : IQuery<T>, IMembershipRead<Result<T>>
{
    Result<T> IMembershipRead<Result<T>>.Forbidden() => Result<T>.Fail(MembershipAccess.Denied);
}

internal sealed class MembershipReadBehavior<TRequest, TResponse>(MembershipAccess access)
    : IPipelineBehavior<TRequest, TResponse> where TRequest : IMembershipRead<TResponse>
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct) =>
        await access.ActorAsync("ReadMemberships", ct) is null ? request.Forbidden() : await next();
}

internal sealed class MembershipAccess(IDbContextProvider provider, IHttpContextAccessor http, OperationalGateAccess gates)
{
    public static Error Denied => Error.Security("Membership.Forbidden", WorkflowMessages.Get("Membership.Forbidden"));

    public async Task<MembershipActor?> ActorAsync(string permission, CancellationToken ct, bool supervisor = false)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !principal.GetPermissions().Contains(permission, StringComparer.OrdinalIgnoreCase) ||
            !Guid.TryParse(principal.FindFirst(JwtClaimTypesCustom.UserId)?.Value, out var userId) ||
            userId == Guid.Empty)
            return null;

        var role = principal.GetRole();
        var cashier = role == "EntranceCashier";
        var allowed = role switch
        {
            "Supervisor" => supervisor,
            "Admin" => !supervisor,
            "EntranceCashier" => !supervisor && permission is "CreateMemberships" or "ReadMemberships" or
                "UpdateMemberships" or "ReadMembershipHistory" or "RenewMemberships",
            _ => false
        };
        if (!allowed) return null;
        var roleId = supervisor ? SystemRoles.SupervisorRoleId :
            cashier ? SystemRoles.EntranceCashierRoleId : SystemRoles.AdminRoleId;
        Guid? gateId = null;
        if (cashier)
        {
            if (await gates.CurrentAsync(GatePurpose.Entry, ct) is not { } actor ||
                actor.Gate.IsAssigned && actor.Gate.AssignedTo != userId)
                return null;
            gateId = actor.Gate.Id;
        }
        else if (principal.FindFirst(JwtClaimTypesCustom.GateId) is { } claim)
        {
            if (!Guid.TryParse(claim.Value, out var id) || id == Guid.Empty ||
                !await provider.Context.Set<ParkingGate>().AnyAsync(x => x.Id == id, ct))
                return null;
            gateId = id;
        }
        return await provider.Context.Set<User>().AsNoTracking()
            .Where(x => x.Id == userId && x.RoleId == roleId &&
                x.Role.GetPermissions.Any(p => p.Permission.NameEn == permission))
            .Select(x => new MembershipActor(x.Id, x.Name, gateId)).SingleOrDefaultAsync(ct);
    }
}

public interface IMembershipLock
{
    Task LockAsync(string key, CancellationToken ct);
}

internal sealed class MembershipWrite(IDbContextProvider provider, IMediaService media, IMembershipLock locks,
    IParkingFinanceLock finance, IServiceScopeFactory scopes, ILogger<MembershipWrite> logger)
{
    public DbContext Db => provider.Context;
    private readonly List<string> uploaded = [];
    private readonly List<string> removed = [];
    private AuditLogEntry? audit;

    public Task LockAsync(string key, CancellationToken ct) => locks.LockAsync(key, ct);

    public async Task RequestAsync(Guid requestId, CancellationToken ct)
    {
        await finance.RequestAsync(requestId, ct);
        await locks.LockAsync($"request:{requestId}", ct);
    }

    public Task GateAsync(Guid? gate, CancellationToken ct) =>
        gate.HasValue ? finance.GateAsync(gate.Value, ct) : Task.CompletedTask;

    public static string Hash(object payload) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload)));

    public static readonly Error RequestConflict = Error.Conflict("Membership.RequestIdConflict",
        "The request ID was already used for another operation.");

    internal static Error InvalidCard => Error.Validation("Membership.InvalidCardNumber",
        WorkflowMessages.Get("Membership.InvalidCardNumber"));

    internal static Error DuplicateCard => Error.Conflict("Membership.CardNumberAlreadyExists",
        WorkflowMessages.Get("Membership.CardNumberAlreadyExists"));

    public async Task<Error?> CheckIdentityAsync(ParkingMemberships? member, string phone, string nationalId,
        string vehicle, string? cardNumber, CancellationToken ct)
    {
        var id = member?.Id ?? Guid.Empty;
        var card = ParkingMemberships.NormalizeCard(cardNumber) ?? member?.CardNumber;
        if (await Db.Set<ParkingMemberships>().AnyAsync(x => x.Id != id && x.Phone == phone, ct))
            return Error.Conflict("Membership.Phone.Exists", ErrorMessage.MembershipPhoneExists);
        if (await Db.Set<ParkingMemberships>().AnyAsync(x => x.Id != id && x.NationalId == nationalId, ct))
            return Error.Conflict("Membership.NationalId.Exists", ErrorMessage.Unique_NationalId);
        if (card != null && await Db.Set<ParkingMemberships>().AnyAsync(x => x.Id != id && x.CardNumber == card, ct))
            return DuplicateCard;
        if (member != null && member.CardNumber == card && member.NationalId == nationalId &&
            VehicleNumberNormalizer.NormalizeForComparison(vehicle) ==
            VehicleNumberNormalizer.NormalizeForComparison(member.VehicleNumber))
            return null;

        // Both identities matter. Do not orphan the old reservation or acquire another visitor's card.
        var oldCard = member?.CardNumber;
        var oldNational = member?.NationalId;
        var active = VehicleNumberComparison.Exact<Ticket>(x => x.VehicleNumber, vehicle)
            .Or(VehicleNumberComparison.Exact<Ticket>(x => x.VehicleNumber, member?.VehicleNumber))
            .Or(x => oldCard != null && x.CardNumber == oldCard || card != null && x.CardNumber == card ||
                x.SubscriberNationalId == nationalId || oldNational != null && x.SubscriberNationalId == oldNational);
        var pending = VehicleNumberComparison.Exact<PendingEntryRequest>(x => x.VehicleNumber, vehicle)
            .Or(VehicleNumberComparison.Exact<PendingEntryRequest>(x => x.VehicleNumber, member?.VehicleNumber))
            .Or(x => x.SubscriberId == id || oldCard != null && x.CardReservationKey == oldCard.ToUpper() ||
                card != null && x.CardReservationKey == card.ToUpper() || x.SubscriberNationalId == nationalId ||
                oldNational != null && x.SubscriberNationalId == oldNational);
        if (await Db.Set<Ticket>().Where(active).AnyAsync(x => x.EndDate == null, ct) ||
            await Db.Set<PendingEntryRequest>().Where(pending).AnyAsync(x => x.ResourcesReserved, ct))
            return Error.Conflict("Membership.IdentityInUse", WorkflowMessages.Get("Membership.IdentityInUse"));
        return null;
    }

    public async Task UploadAsync(List<IFormFile>? files, CancellationToken ct)
    {
        foreach (var file in files ?? [])
        {
            ct.ThrowIfCancellationRequested();
            var path = await media.SaveAsync(file, FileNames.ParkingMemberships);
            uploaded.Add(path);
        }
    }

    public void AttachUploaded(ParkingMemberships member)
    {
        foreach (var path in uploaded)
            member.AddAttachment(path);
    }

    public void Detach(ParkingMemberships member, IReadOnlyCollection<Guid> ids)
    {
        foreach (var attachment in member.Attachments.Where(x => ids.Contains(x.Id)).ToList())
        {
            removed.Add(attachment.FilePath);
            member.RemoveAttachment(attachment.Id);
        }
    }

    public void Audit(string name, MembershipActor actor, object details) =>
        audit = new AuditLogEntry(name, "ParkingMembership", UserId: actor.Id, GateId: actor.GateId, Extra: details);

    public async Task FinishAsync(bool committed, bool uncertain)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            if (!uncertain)
            {
                var db = scope.ServiceProvider.GetRequiredService<IDbContextProvider>().Context;
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                foreach (var path in committed ? removed : uploaded)
                    if (!await db.Set<ParkingMembershipsAttachment>().AnyAsync(x => x.FilePath == path, timeout.Token))
                        media.RemoveFromFolder(path, FileNames.ParkingMemberships);
            }
            if (committed && audit is not null)
                await scope.ServiceProvider.GetRequiredService<IAuditLogger>().LogAsync(audit, CancellationToken.None);
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Could not finish membership media cleanup or audit");
        }
        finally
        {
            uploaded.Clear();
            removed.Clear();
            audit = null;
        }
    }
}

// Outside TransactionBehavior so cleanup and the auxiliary audit never precede a successful commit.
internal sealed class MembershipWriteBehavior<TRequest, TResponse>(MembershipWrite write,
    ILogger<MembershipWriteBehavior<TRequest, TResponse>> logger) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IMembershipWrite<TResponse>
{
    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken ct)
    {
        var committed = false;
        var uncertain = true;
        try
        {
            var response = await next();
            committed = response is BuildingBlock.Domain.Results.IResult { IsSuccess: true };
            uncertain = false;
            return response;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            var sql = error.GetBaseException() as SqlException;
            if (sql?.Number is 2601 or 2627 &&
                sql.Message.Contains("'IX_ParkingMemberships_CardNumber'", StringComparison.Ordinal))
            {
                uncertain = false;
                return request.Failure(MembershipWrite.DuplicateCard);
            }
            logger.LogError("Membership write failed for {Command}, SQL code {Code}", typeof(TRequest).Name, sql?.Number);
            if (error is DbUpdateConcurrencyException || sql?.Number is 1205 or 2601 or 2627 or 51001)
            {
                uncertain = false;
                return request.Failure(Error.Conflict("Membership.ConcurrencyConflict", "Retry with the same request ID."));
            }
            // A database rejection during SaveChanges precedes commit. Other outcomes may be ambiguous.
            uncertain = error is not DbUpdateException;
            return request.Failure(Error.Infra("Membership.WriteFailed", "Could not complete membership operation."));
        }
        finally
        {
            await write.FinishAsync(committed, uncertain);
        }
    }
}
