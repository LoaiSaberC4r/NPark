using System.Globalization;
using System.Linq.Expressions;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.ParkingMembershipsManagement;

public sealed record PaymentLine(Guid TransactionId, Guid MembershipId, Guid HistoryId, Guid RequestId,
    string MemberName, MembershipAction TransactionType, Guid PricingSchemeId, string PricingSchemeName,
    DurationType DurationType, int DurationValue, decimal Amount, Guid ReceivedByUserId, string ReceivedByName,
    Guid? GateId, DateTime PaymentConfirmedAtUtc, DateOnly BusinessDate, Guid? SettlementId, DateTime? SettledAtUtc)
{
    public Guid? GateSettlementId { get; init; }
    public string SettlementStatus => SettlementId.HasValue ? "Settled" : "Unsettled";

    internal static readonly Expression<Func<MembershipTransaction, PaymentLine>> Projection = t => new(t.Id, t.MembershipId, t.MembershipHistoryId,
        t.RequestId, t.History.MemberName, t.TransactionType, t.History.PricingSchemeId, t.History.PricingSchemeName,
        t.History.DurationType, t.History.DurationValue, t.Amount, t.ReceivedByUserId, t.History.PerformedByName,
        t.GateId, t.PaymentConfirmedAtUtc, t.BusinessDate, t.SettlementId, t.SettledAtUtc);

    internal static readonly Func<MembershipTransaction, PaymentLine> From = Projection.Compile();
}

public sealed record SettlementResult(Guid SettlementId, Guid RequestId, Guid SupervisorUserId, string SupervisorName,
    Guid EmployeeUserId, string EmployeeName, Guid? GateId, decimal TotalAmount, int TransactionCount,
    DateTime SettledAtUtc, DateOnly BusinessDate, List<PaymentLine> Transactions, Guid? GateSettlementId = null)
{
    internal static SettlementResult From(MembershipSettlement s) => new(s.Id, s.RequestId, s.SupervisorUserId,
        s.SupervisorName, s.EmployeeUserId, s.EmployeeName, s.GateId, s.TotalAmount, s.TransactionCount, s.SettledAtUtc,
        s.BusinessDate, s.Transactions.OrderBy(x => x.Id).Select(x =>
            PaymentLine.From(x) with { GateSettlementId = s.GateSettlementId }).ToList(), s.GateSettlementId);
}

public sealed record SettlementPreview(Guid EmployeeUserId, string EmployeeName, List<PaymentLine> Transactions,
    decimal TotalAmount, int TransactionCount, bool Eligible, Guid[] UnavailableIds, Guid[] AlreadySettledIds);

public sealed record PreviewMembershipSettlement(Guid EmployeeUserId, Guid[]? TransactionIds) : IQuery<SettlementPreview>;
public sealed record ConfirmMembershipSettlement(Guid RequestId, Guid EmployeeUserId, Guid[]? TransactionIds,
    decimal? ExpectedTotalAmount) : IMembershipCommand<SettlementResult>;

internal sealed class MembershipSettlementHandler(IDbContextProvider provider, MembershipAccess access,
    MembershipWrite write, ParkingBusinessClock clock, Finance.FinanceAccess finance)
    : IQueryHandler<PreviewMembershipSettlement, SettlementPreview>,
      ICommandHandler<ConfirmMembershipSettlement, SettlementResult>
{
    private static readonly Error InvalidSelection = Error.Validation("Membership.InvalidSelection",
        "Specify one employee and 1 to 100 distinct transaction IDs.");
    private static readonly Error MissingEmployee = Error.NotFound("Membership.EmployeeNotFound", "Employee not found.");

    private static bool Valid(Guid employee, Guid[]? ids) => employee != Guid.Empty &&
        ids is { Length: > 0 and <= 100 } && !ids.Contains(Guid.Empty) && ids.Distinct().Count() == ids.Length;

    private IQueryable<MembershipTransaction> Selection(Guid employeeId, Guid? gate, Guid[] ids) =>
        provider.Context.Set<MembershipTransaction>().Include(x => x.History)
            .Where(x => x.ReceivedByUserId == employeeId && x.GateId == gate && ids.Contains(x.Id));

    public async Task<Result<SettlementPreview>> Handle(PreviewMembershipSettlement request, CancellationToken ct)
    {
        var actor = await access.ActorAsync("SettleMemberships", ct, supervisor: true);
        if (actor is null)
            return Result<SettlementPreview>.Fail(MembershipAccess.Denied);
        if (!Valid(request.EmployeeUserId, request.TransactionIds))
            return Result<SettlementPreview>.Fail(InvalidSelection);
        var employee = await provider.Context.Set<User>().AsNoTracking()
            .Where(x => x.Id == request.EmployeeUserId).Select(x => x.Name).SingleOrDefaultAsync(ct);
        if (employee is null)
            return Result<SettlementPreview>.Fail(MissingEmployee);

        var ids = request.TransactionIds!;
        var payments = await Selection(request.EmployeeUserId, actor.GateId, ids).AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
        var unavailable = ids.Except(payments.Select(x => x.Id)).ToArray();
        var settled = payments.Where(x => x.SettlementId != null).Select(x => x.Id).ToArray();
        return Result<SettlementPreview>.Ok(new(request.EmployeeUserId, employee, payments.Select(PaymentLine.From).ToList(),
            payments.Sum(x => x.Amount), payments.Count, unavailable.Length == 0 && settled.Length == 0, unavailable, settled));
    }

    public async Task<Result<SettlementResult>> Handle(ConfirmMembershipSettlement request, CancellationToken ct)
    {
        var actor = await access.ActorAsync("SettleMemberships", ct, supervisor: true);
        if (actor is null)
            return Result<SettlementResult>.Fail(MembershipAccess.Denied);
        if (!Valid(request.EmployeeUserId, request.TransactionIds))
            return Result<SettlementResult>.Fail(InvalidSelection);
        if (request.RequestId == Guid.Empty || request.ExpectedTotalAmount is null)
            return Result<SettlementResult>.Fail(Error.Validation("Membership.SettlementConfirmationRequired",
                "Provide a request ID and the preview total."));

        var ids = request.TransactionIds!;
        var fingerprint = MembershipWrite.Hash(new
        {
            Action = "Settlement", actor.Id, actor.GateId, request.EmployeeUserId, Ids = ids.Order(),
            Amount = request.ExpectedTotalAmount.Value.ToString("G29", CultureInfo.InvariantCulture)
        });
        await write.RequestAsync(request.RequestId, ct);
        await write.GateAsync(actor.GateId, ct);
        await write.LockAsync($"settle:{request.EmployeeUserId}", ct);
        var db = provider.Context;
        var prior = await db.Set<MembershipSettlement>().AsNoTracking()
            .Include(x => x.Transactions).ThenInclude(x => x.History)
            .SingleOrDefaultAsync(x => x.RequestId == request.RequestId, ct);
        if (prior is not null)
            return prior.SupervisorUserId == actor.Id && prior.Fingerprint == fingerprint
                ? Result<SettlementResult>.Ok(SettlementResult.From(prior))
                : Result<SettlementResult>.Fail(MembershipWrite.RequestConflict);
        if (actor.GateId is Guid gate && finance.WholeDrawerOnly(gate))
            return Result<SettlementResult>.Fail(Finance.DrawerErrors.Conflict("WholeDrawerRequired"));
        if (await db.Set<GateSettlement>().AnyAsync(x => x.RequestId == request.RequestId, ct) ||
            await db.Set<MembershipHistory>().AnyAsync(x => x.RequestId == request.RequestId, ct))
            return Result<SettlementResult>.Fail(MembershipWrite.RequestConflict);

        var employee = await db.Set<User>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.EmployeeUserId, ct);
        if (employee is null)
            return Result<SettlementResult>.Fail(MissingEmployee);
        var payments = await Selection(employee.Id, actor.GateId, ids).ToListAsync(ct);
        if (payments.Count != ids.Length)
            return Result<SettlementResult>.Fail(Error.Conflict("Membership.SettlementConflict",
                "One or more transactions are unavailable for this employee and scope."));
        if (payments.Any(x => x.SettlementId != null))
            return Result<SettlementResult>.Fail(Error.Conflict("Membership.TransactionAlreadySettled",
                "A selected transaction has already been settled."));
        if (payments.Sum(x => x.Amount) != request.ExpectedTotalAmount)
            return Result<SettlementResult>.Fail(Error.Conflict("Membership.SettlementAmountMismatch", "Review the preview total."));

        var utc = clock.UtcNow;
        var batch = MembershipSettlement.Confirm(request.RequestId, fingerprint, actor.Id, actor.Name, actor.GateId,
            employee, utc, DateOnly.FromDateTime(clock.ToBusinessTime(utc)), payments);
        db.Add(batch);
        write.Audit("MembershipPaymentsSettled", actor, new
        {
            SettlementId = batch.Id, batch.RequestId, batch.EmployeeUserId, batch.TotalAmount, TransactionIds = ids
        });
        return Result<SettlementResult>.Ok(SettlementResult.From(batch));
    }
}
