using System.Security.Cryptography;
using System.Text.Json;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Abstraction.Media;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using MediatR;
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

internal sealed class MembershipAccess(IDbContextProvider provider, IHttpContextAccessor http)
{
    public static readonly Error Denied = Error.Security("Membership.Forbidden", "Membership access denied.");

    public async Task<MembershipActor?> ActorAsync(string permission, CancellationToken ct, bool supervisor = false)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !principal.GetPermissions().Contains(permission, StringComparer.OrdinalIgnoreCase) ||
            !Guid.TryParse(principal.FindFirst(JwtClaimTypesCustom.UserId)?.Value, out var userId) ||
            (supervisor && !principal.IsInRole("Supervisor")))
            return null;

        Guid? gateId = null;
        if (principal.FindFirst(JwtClaimTypesCustom.GateId) is { } claim)
        {
            if (!Guid.TryParse(claim.Value, out var id) ||
                !await provider.Context.Set<ParkingGate>().AnyAsync(x => x.Id == id, ct))
                return null;
            gateId = id;
        }
        return await provider.Context.Set<User>().AsNoTracking()
            .Where(x => x.Id == userId && (!supervisor || x.RoleId == SystemRoles.SupervisorRoleId))
            .Select(x => new MembershipActor(x.Id, x.Name, gateId)).SingleOrDefaultAsync(ct);
    }
}

public interface IMembershipLock
{
    Task LockAsync(string key, CancellationToken ct);
}

internal sealed class MembershipWrite(IDbContextProvider provider, IMediaService media, IMembershipLock locks,
    IServiceScopeFactory scopes, ILogger<MembershipWrite> logger)
{
    public DbContext Db => provider.Context;
    private readonly List<string> uploaded = [];
    private readonly List<string> removed = [];
    private AuditLogEntry? audit;

    public Task LockAsync(string key, CancellationToken ct) => locks.LockAsync(key, ct);

    public static string Hash(object payload) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(payload)));

    public static readonly Error RequestConflict = Error.Conflict("Membership.RequestIdConflict",
        "The request ID was already used for another operation.");

    public async Task<Error?> CheckIdentityAsync(Guid id, string phone, string nationalId, CancellationToken ct)
    {
        if (await Db.Set<ParkingMemberships>().AnyAsync(x => x.Id != id && x.Phone == phone, ct))
            return Error.Conflict("Membership.Phone.Exists", ErrorMessage.MembershipPhoneExists);
        if (await Db.Set<ParkingMemberships>().AnyAsync(x => x.Id != id && x.NationalId == nationalId, ct))
            return Error.Conflict("Membership.NationalId.Exists", ErrorMessage.Unique_NationalId);
        return null;
    }

    public async Task AttachAsync(ParkingMemberships member, List<IFormFile>? files, CancellationToken ct)
    {
        foreach (var file in files ?? [])
        {
            ct.ThrowIfCancellationRequested();
            var path = await media.SaveAsync(file, FileNames.ParkingMemberships);
            uploaded.Add(path);
            member.AddAttachment(path);
        }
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
            logger.LogError(error, "Membership write failed for {Command}", typeof(TRequest).Name);
            var sql = error.GetBaseException() as SqlException;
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
