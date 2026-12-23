using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.ParkingMembershipsManagement;
using NPark.Application.Services;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.Finance;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PreviewGateSettlement : IQuery<GateSettlementPreview>;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ConfirmGateSettlement(Guid RequestId, decimal? ExpectedTotalAmount, string? SnapshotToken)
    : ITransactionalCommand<GateSettlementReceipt>;

public sealed record GateSettlementPreview(Guid GateId, List<GateEmployeeBalance> Employees, string SnapshotToken)
    : DrawerBalance(Employees)
{
    public string Currency => "EGP";
    public int TransactionCount => TotalPaymentCount;
    public bool CanSettle => TransactionCount > 0 && ReviewCount == 0;
    public string[] BlockingReasons => TransactionCount == 0 ? ["Finance.NoOutstandingPayments"] :
        ReviewCount > 0 ? ["Finance.DrawerRequiresReview"] : [];
}

public sealed record GateSettlementItem(PaymentLine Payment, string? MembershipAction, Guid ComponentSettlementId);

public sealed record GateSettlementReceipt(Guid GateSettlementId, Guid RequestId, Guid GateId, Guid SupervisorUserId,
    string SupervisorName, DateTime SettledAtUtc, DateOnly BusinessDate, string Currency, decimal TotalAmount,
    int TransactionCount, List<GateEmployeeBalance> Employees, Guid[] ParkingSettlementIds, Guid[] MembershipSettlementIds,
    GateSettlementItem[] Items) : DrawerBreakdown(Employees)
{
    internal static GateSettlementReceipt From(string json) =>
        JsonSerializer.Deserialize<GateSettlementReceipt>(json) ?? throw new InvalidDataException("Missing gate receipt.");
}

internal static class DrawerErrors
{
    public static Error Conflict(string reason) =>
        Error.Conflict($"Finance.{reason}", WorkflowMessages.Get($"Finance.{reason}"));
}

internal sealed class GateSettlements(IDbContextProvider provider, IUnitOfWork unit, FinanceAccess access,
    FinancialSources sources, IParkingFinanceLock locks, GateSettlementWriter writer)
    : IQueryHandler<PreviewGateSettlement, GateSettlementPreview>, ICommandHandler<ConfirmGateSettlement, GateSettlementReceipt>
{
    private DbContext Db => provider.Context;

    // Source location can change without changing a base payment. TicketId is its stable financial key.
    private async Task<(GateSettlementPreview Preview, List<FinancialSource> Rows)> ResolveAsync(Guid gateId, CancellationToken ct)
    {
        var gate = await Db.Set<ParkingGate>().AsNoTracking().SingleAsync(x => x.Id == gateId, ct);
        var q = sources.Drawer(gate);
        var employees = await GateEmployeeBalance.ReadAsync(q, Db, ct);
        var rows = await q.OrderBy(x => x.Category).ThenBy(x => x.SourceRecordId).ToListAsync(ct);
        var token = MembershipWrite.Hash(new
        {
            gateId, gate.GateType,
            Payments = rows.Select(p => new
            {
                p.Category, p.SourceRecordId, p.ReferenceId, p.Action, p.EmployeeUserId, p.GateId,
                p.Amount, p.ConfirmedUtc, p.PricingMode, p.Subscriber, p.Ambiguous
            }),
            Eligibility = employees.Select(e => new { e.EmployeeUserId, e.SettlementEligibleCount })
        });
        return (new(gateId, employees, token), rows);
    }

    public async Task<Result<GateSettlementPreview>> Handle(PreviewGateSettlement request, CancellationToken ct)
    {
        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        if (await access.ReadAsync(ct, settlement: true) is not { Membership: true, GateId: Guid gate })
            return Result<GateSettlementPreview>.Fail(FinanceAccess.Denied);
        var (preview, _) = await ResolveAsync(gate, ct);
        await read.CommitAsync(ct);
        return Result<GateSettlementPreview>.Ok(preview);
    }

    public async Task<Result<GateSettlementReceipt>> Handle(ConfirmGateSettlement request, CancellationToken ct)
    {
        var actor = await access.ReadAsync(ct, settlement: true);
        if (actor is not { Membership: true, GateId: Guid gate })
            return Result<GateSettlementReceipt>.Fail(FinanceAccess.Denied);
        if (request.RequestId == Guid.Empty || request.ExpectedTotalAmount is not decimal total ||
            total <= 0 || total > 9999999999999999999.99m || decimal.Round(total, 2) != total ||
            request.SnapshotToken is not { Length: 64 } || !request.SnapshotToken.All(char.IsAsciiHexDigit))
            return Result<GateSettlementReceipt>.Fail(Error.Validation("Finance.ConfirmationRequired",
                WorkflowMessages.Get("Finance.ConfirmationRequired")));

        var fingerprint = MembershipWrite.Hash(new
        {
            actor.Id, gate, request.SnapshotToken, Total = total.ToString("G29", CultureInfo.InvariantCulture)
        });
        await locks.RequestAsync(request.RequestId, ct);
        await locks.GateAsync(gate, ct);
        var prior = await Db.Set<GateSettlement>().AsNoTracking().Where(x => x.RequestId == request.RequestId)
            .Select(x => new
            {
                Receipt = x.SupervisorUserId == actor.Id && x.GateId == gate && x.RequestFingerprint == fingerprint
                    ? x.ReceiptJson : null
            }).SingleOrDefaultAsync(ct);
        if (prior != null)
            return prior.Receipt != null
                ? Result<GateSettlementReceipt>.Ok(GateSettlementReceipt.From(prior.Receipt))
                : Result<GateSettlementReceipt>.Fail(DrawerErrors.Conflict("RequestConflict"));
        if (await Db.Set<TicketCollectionTransaction>().AnyAsync(x => x.RequestId == request.RequestId, ct) ||
            await Db.Set<MembershipSettlement>().AnyAsync(x => x.RequestId == request.RequestId, ct) ||
            await Db.Set<MembershipHistory>().AnyAsync(x => x.RequestId == request.RequestId, ct))
            return Result<GateSettlementReceipt>.Fail(DrawerErrors.Conflict("RequestConflict"));

        var (preview, rows) = await ResolveAsync(gate, ct);
        if (!preview.CanSettle)
        {
            var code = preview.BlockingReasons.Single();
            return Result<GateSettlementReceipt>.Fail(Error.Conflict(code, WorkflowMessages.Get(code)) with
            {
                PublicExtensions = new Dictionary<string, object?>
                {
                    ["reviewAmount"] = preview.ReviewAmount, ["reviewCount"] = preview.ReviewCount
                }
            });
        }
        if (preview.SnapshotToken != request.SnapshotToken)
            return Result<GateSettlementReceipt>.Fail(DrawerErrors.Conflict("DrawerSnapshotChanged"));
        if (preview.TotalOutstandingAmount != total)
            return Result<GateSettlementReceipt>.Fail(DrawerErrors.Conflict("DrawerAmountChanged"));
        return await writer.StageAsync(actor.Id, request.RequestId, fingerprint, preview, rows, ct);
    }
}
