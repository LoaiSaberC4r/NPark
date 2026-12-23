using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.Finance;

public sealed record PaymentKey(string Category, Guid SourceRecordId);
public sealed record PreviewParkingSettlement(Guid EmployeeUserId, PaymentKey[]? Items) : IQuery<ParkingPreview>;
public sealed record ConfirmParkingSettlement(Guid RequestId, Guid EmployeeUserId, PaymentKey[]? Items,
    decimal? ExpectedTotalAmount) : ITransactionalCommand<ParkingReceipt>;
public sealed record ParkingPreview(Guid EmployeeUserId, Guid GateId, bool Eligible, int TransactionCount,
    decimal TotalAmount, List<PaymentLine> Items, PaymentKey[] Unavailable, PaymentKey[] AlreadySettled);
public sealed record SettlementItem(string Category, Guid SourceRecordId, Guid TicketId, string Source,
    decimal Amount, DateTime? PaymentConfirmedAtUtc, string? PricingMode);
public sealed record ParkingReceipt(Guid SettlementId, Guid RequestId, Guid SupervisorUserId, Guid EmployeeUserId,
    Guid GateId, DateTime SettledAtUtc, DateOnly BusinessDate, int TransactionCount, decimal TotalAmount, List<SettlementItem> Items, Guid? GateSettlementId = null)
{
    internal static ParkingReceipt From(TicketCollectionTransaction batch) =>
        new(batch.Id, batch.RequestId!.Value, batch.CollectedBy, batch.Lines.Single().ResponsibleUserId!.Value,
            batch.GateId, DateTime.SpecifyKind(batch.SettledAtUtc!.Value, DateTimeKind.Utc), DateOnly.FromDateTime(batch.CollectedAt),
            batch.TotalItemsCollected, batch.TotalAmountCollected, batch.Tickets.OrderBy(t => t.FinancialItemType)
                .ThenBy(t => t.SourceRecordId).Select(t => new SettlementItem(((PaymentCategory)t.FinancialItemType).ToString(),
                    t.SourceRecordId, t.TicketIdSnapshot, t.Source.ToString(), t.AmountCollected,
                    t.PaymentConfirmedAtUtc is DateTime utc ? DateTime.SpecifyKind(utc, DateTimeKind.Utc) : null,
                    t.PricingModeSnapshot?.ToString())).ToList(), batch.GateSettlementId);
}

internal sealed class ParkingSettlements(IDbContextProvider provider, IUnitOfWork unit, FinanceAccess access,
    FinancialSources sources, ParkingSettlementWriter writer, IParkingFinanceLock locks, ParkingBusinessClock clock)
    : IQueryHandler<PreviewParkingSettlement, ParkingPreview>, ICommandHandler<ConfirmParkingSettlement, ParkingReceipt>
{
    private DbContext Db => provider.Context;
    private static readonly Error Invalid = Error.Validation("Finance.InvalidSelection",
        "Supply one employee and 1 to 100 distinct Base or Sanction payment IDs.");

    private static bool Valid(Guid employee, PaymentKey[]? keys) => employee != Guid.Empty &&
        keys is { Length: >= 1 and <= 100 } && keys.All(x => x is { Category: "Base" or "Sanction" } &&
            x.SourceRecordId != Guid.Empty) && keys.Distinct().Count() == keys.Length;

    private async Task<(ParkingPreview Preview, List<FinancialSource> Rows)> ResolveAsync(
        Guid gate, Guid employee, PaymentKey[] keys, CancellationToken ct)
    {
        var bases = keys.Where(x => x.Category == "Base").Select(x => x.SourceRecordId).ToArray();
        var fines = keys.Where(x => x.Category == "Sanction").Select(x => x.SourceRecordId).ToArray();
        var rows = await sources.Query(membership: false, baseIds: bases, sanctionIds: fines, paymentGate: gate)
            .Where(x => x.EmployeeUserId == employee && !x.Ambiguous)
            .OrderBy(x => x.Category).ThenBy(x => x.SourceRecordId).ToListAsync(ct);
        if (!await Db.Set<User>().AnyAsync(u => u.Id == employee, ct)) rows.Clear();
        static PaymentKey Key(FinancialSource x) => new(x.Category.ToString(), x.SourceRecordId);
        var missing = keys.Except(rows.Select(Key)).ToArray();
        var settled = rows.Where(x => x.Settled).Select(Key).ToArray();
        var available = rows.Where(x => !x.Settled).ToList();
        return (new(employee, gate, missing.Length == 0 && settled.Length == 0, available.Count,
            available.Sum(x => x.Amount), available.Select(x => x.Line(clock)).ToList(), missing, settled), available);
    }

    public async Task<Result<ParkingPreview>> Handle(PreviewParkingSettlement request, CancellationToken ct)
    {
        var actor = await access.ReadAsync(ct, settlement: true);
        if (actor?.GateId is not Guid gate) return Result<ParkingPreview>.Fail(FinanceAccess.Denied);
        if (!Valid(request.EmployeeUserId, request.Items)) return Result<ParkingPreview>.Fail(Invalid);

        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var result = await ResolveAsync(gate, request.EmployeeUserId, request.Items!, ct);
        await read.CommitAsync(ct);
        return Result<ParkingPreview>.Ok(result.Preview);
    }

    public async Task<Result<ParkingReceipt>> Handle(ConfirmParkingSettlement request, CancellationToken ct)
    {
        var actor = await access.ReadAsync(ct, settlement: true);
        if (actor?.GateId is not Guid gate) return Result<ParkingReceipt>.Fail(FinanceAccess.Denied);
        if (!Valid(request.EmployeeUserId, request.Items)) return Result<ParkingReceipt>.Fail(Invalid);
        if (request.RequestId == Guid.Empty || request.ExpectedTotalAmount is null or <= 0 or > 9999999999999999.99m ||
            decimal.Round(request.ExpectedTotalAmount.Value, 2) != request.ExpectedTotalAmount)
            return Result<ParkingReceipt>.Fail(Error.Validation("Finance.ConfirmationRequired",
                "Provide a request ID and a positive preview total with at most two decimal places."));

        var keys = request.Items!;
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            actor.Id, GateId = gate, request.EmployeeUserId,
            Items = keys.OrderBy(x => x.Category, StringComparer.Ordinal).ThenBy(x => x.SourceRecordId),
            Total = request.ExpectedTotalAmount.Value.ToString("G29", CultureInfo.InvariantCulture)
        })));
        await locks.RequestAsync(request.RequestId, ct);
        await locks.GateAsync(gate, ct);
        var existing = await Db.Set<TicketCollectionTransaction>().AsNoTracking()
            .Where(x => x.RequestId == request.RequestId)
            .Select(x => new { x.Id, x.RequestFingerprint, x.CollectedBy, x.GateId }).SingleOrDefaultAsync(ct);
        if (existing != null)
        {
            if (existing.CollectedBy != actor.Id || existing.GateId != gate || existing.RequestFingerprint != fingerprint)
                return Result<ParkingReceipt>.Fail(Error.Conflict("Finance.RequestConflict", "Request ID already in use."));
            var prior = await ParkingHistory.WithItems(Db).SingleAsync(x => x.Id == existing.Id, ct);
            return Result<ParkingReceipt>.Ok(ParkingReceipt.From(prior));
        }

        if (await Db.Set<GateSettlement>().AnyAsync(x => x.RequestId == request.RequestId, ct))
            return Result<ParkingReceipt>.Fail(DrawerErrors.Conflict("RequestConflict"));
        if (access.WholeDrawerOnly(gate))
            return Result<ParkingReceipt>.Fail(DrawerErrors.Conflict("WholeDrawerRequired"));

        // Archive completion and payment confirmation use these same transaction-owned locks.
        foreach (var id in keys.Where(k => k.Category == "Base").Select(k => k.SourceRecordId).Order())
            await locks.TicketAsync(id, ct);
        var (preview, rows) = await ResolveAsync(gate, request.EmployeeUserId, keys, ct);
        if (preview.Unavailable.Length != 0)
            return Result<ParkingReceipt>.Fail(Error.Conflict("Finance.Unavailable", "Review the employee and selected payments."));
        if (preview.AlreadySettled.Length != 0)
            return Result<ParkingReceipt>.Fail(Error.Conflict("Finance.AlreadySettled", "A selected payment is already settled."));
        if (preview.TotalAmount != request.ExpectedTotalAmount)
            return Result<ParkingReceipt>.Fail(Error.Conflict("Finance.TotalChanged", "Review the selected total."));

        var utc = clock.UtcNow;
        var batch = TicketCollectionTransaction.Confirm(gate, actor.Id, clock.ToBusinessTime(utc), utc,
            request.RequestId, fingerprint);
        await writer.ApplyAsync(batch, rows, ct);
        if (batch.TotalItemsCollected != keys.Length || batch.TotalAmountCollected != preview.TotalAmount ||
            batch.Tickets.Any(x => x.ResponsibleUserId != request.EmployeeUserId))
            return Result<ParkingReceipt>.Fail(Error.Conflict("Finance.SelectionChanged", "Review the selected payments."));
        batch.BuildLinesFromTickets();
        Db.Add(batch);
        return Result<ParkingReceipt>.Ok(ParkingReceipt.From(batch));
    }
}
