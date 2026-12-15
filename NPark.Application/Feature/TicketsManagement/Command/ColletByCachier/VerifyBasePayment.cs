using System.Data;
using System.Security.Claims;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Abstraction.Security;
using NPark.Application.Feature.Finance;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;

namespace NPark.Application.Feature.TicketsManagement.Command.ColletByCachier;

public sealed record VerifyBasePayment(Guid TicketId, decimal? ExpectedBasePrice) : IQuery<BasePaymentReceipt>;
public sealed record BasePaymentReceipt(Guid TicketId, string Status, string Source, decimal Amount,
    Guid CashierId, Guid GateId, DateTime PaymentConfirmedAtUtc, string PricingMode);

internal static class BasePaymentChecks
{
    internal static readonly Error Unverified = Error.Conflict("BasePayment.Unverified",
        "The original payment cannot be verified. Reconcile before taking any further payment.");

    internal static async Task<bool> IsCashierAsync(IUnitOfWork db, ClaimsPrincipal principal, Guid user,
        ParkingGate gate, CancellationToken ct)
    {
        var entry = gate.GateType == GateType.Entrance;
        var role = entry ? SystemRoles.EntranceCashierRoleId : SystemRoles.ExitCashierRoleId;
        return gate.GateType is GateType.Entrance or GateType.Exit &&
            principal.IsInRole(entry ? "EntranceCashier" : "ExitCashier") &&
            await db.AnyWithSpecAsync(new Matching<User>(x => x.Id == user && x.RoleId == role), ct);
    }

    internal static Task<bool> InScopeAsync(IUnitOfWork db, ParkingGate gate, Guid entryGate, CancellationToken ct) =>
        db.AnyWithSpecAsync(new Matching<ParkingGate>(x => x.Id == entryGate &&
            x.ParkingSystemConfigurationId == gate.ParkingSystemConfigurationId &&
            (gate.GateType == GateType.Exit || x.Id == gate.Id)), ct);

    internal static bool MatchesMode(ParkingGate gate, PriceType mode) =>
        mode == PriceType.Enter && gate.GateType == GateType.Entrance ||
        mode == PriceType.Exit && gate.GateType == GateType.Exit;

    // An issued entry or a settlement detail can outlive a damaged ticket flag.
    internal static async Task<bool> HasPriorEvidenceAsync(IUnitOfWork db, Guid id, CancellationToken ct) =>
        await db.AnyWithSpecAsync(new Matching<PendingEntryRequest>(x => x.TicketId == id &&
            x.BaseAmount > 0 && x.PaymentConfirmedAtUtc != null), ct) ||
        await db.AnyWithSpecAsync(new Matching<TicketCollectionTransactionTicket>(x =>
            x.FinancialItemType == FinancialItemType.BaseTicketPayment && x.SourceRecordId == id), ct);

    internal static async Task<bool> ConflictsAsync(IUnitOfWork db, Guid id, Guid user, Guid gateId,
        decimal amount, DateTime paidUtc, PriceType mode, CancellationToken ct) =>
        await db.AnyWithSpecAsync(new Matching<PendingEntryRequest>(x => x.TicketId == id && x.BaseAmount > 0 &&
                (x.Status != EntryRequestStatus.Issued || x.UserId != user || x.GateId != gateId ||
                 x.BaseAmount != amount || x.PaymentConfirmedAtUtc != paidUtc || x.PricingMode != mode)), ct) ||
            await db.AnyWithSpecAsync(new Matching<TicketCollectionTransactionTicket>(x => x.FinancialItemType == FinancialItemType.BaseTicketPayment &&
                x.SourceRecordId == id && (x.TicketIdSnapshot != id || x.AmountCollected != amount ||
                x.ResponsibleUserId != user || x.Transaction.GateId != gateId ||
                x.PaymentConfirmedAtUtc != null && x.PaymentConfirmedAtUtc != paidUtc ||
                x.PricingModeSnapshot != null && x.PricingModeSnapshot != mode)), ct);
}

internal sealed class VerifyBasePaymentHandler(IDbContextProvider provider, IUnitOfWork unit,
    IHttpContextAccessor http, ITokenReader tokens) : IQueryHandler<VerifyBasePayment, BasePaymentReceipt>
{
    public async Task<Result<BasePaymentReceipt>> Handle(VerifyBasePayment request, CancellationToken ct)
    {
        var principal = http.HttpContext?.User;
        if (principal?.Identity?.IsAuthenticated != true ||
            !principal.GetPermissions().Contains("GetTickets", StringComparer.OrdinalIgnoreCase) ||
            principal.GetUserId(tokens) is not Guid user || principal.GetGateId(tokens) is not Guid gateId ||
            !(principal.IsInRole("EntranceCashier") || principal.IsInRole("ExitCashier")))
            return Fail(FinanceAccess.Denied);

        var id = request.TicketId;
        if (id == Guid.Empty || request.ExpectedBasePrice is not decimal expected || expected < 0 ||
            expected > 9999999999999999.99m || decimal.Round(expected, 2) != expected)
            return Fail(Error.Validation("BasePayment.Invalid", "Supply a ticket and a nonnegative amount with at most two decimals."));

        // One consistent view across the atomic insert/delete at archival. No command, receipt write or repricing.
        var db = provider.Context;
        await using var read = await unit.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var gate = await db.Set<ParkingGate>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == gateId, ct);
        if (gate == null || !await BasePaymentChecks.IsCashierAsync(unit, principal, user, gate, ct))
            return Fail(FinanceAccess.Denied);
        var archived = db.Set<TicketArchive>().AsNoTracking().Where(x => x.Id == id).Select(x => new
        {
            Source = "Archive", x.GateId, x.PricingModeSnapshot, x.Price, x.BasePaymentStatus,
            x.IsCashierCollected, x.BasePaymentCashierId, x.BasePaymentGateId, x.BasePaymentConfirmedAtUtc,
            SettlementEvidence = x.IsCollected || x.CollectedBy != null || x.CollectedDate != null
        });
        var active = db.Set<Ticket>().AsNoTracking().Where(x => x.Id == id).Select(x => new
        {
            Source = "Ticket", x.GateId, x.PricingModeSnapshot, x.Price, x.BasePaymentStatus,
            x.IsCashierCollected, x.BasePaymentCashierId, x.BasePaymentGateId, x.BasePaymentConfirmedAtUtc,
            SettlementEvidence = x.IsCollected || x.CollectedBy != null || x.CollectedDate != null
        });
        var rows = await archived.Concat(active).ToListAsync(ct);
        if (rows.Count == 0)
            return Fail(Error.NotFound("BasePayment.Unknown", "No issued ticket was found."));
        if (rows.Count != 1) return Fail(BasePaymentChecks.Unverified);

        var row = rows[0];
        if (!await BasePaymentChecks.InScopeAsync(unit, gate, row.GateId, ct))
            return Fail(FinanceAccess.Denied);
        if (row.PricingModeSnapshot is not PriceType mode) return Fail(BasePaymentChecks.Unverified);
        if (!BasePaymentChecks.MatchesMode(gate, mode)) return Fail(FinanceAccess.Denied);

        var cashier = row.BasePaymentCashierId;
        var paymentGate = row.BasePaymentGateId;
        var paidUtc = row.BasePaymentConfirmedAtUtc;
        var amount = row.Price;
        var status = row.BasePaymentStatus;
        var confirmed = row.IsCashierCollected;
        if (cashier.HasValue && cashier != user || paymentGate.HasValue && paymentGate != gateId)
            return Fail(FinanceAccess.Denied);

        if (!cashier.HasValue && !paymentGate.HasValue && !paidUtc.HasValue &&
            !row.SettlementEvidence && !await BasePaymentChecks.HasPriorEvidenceAsync(unit, id, ct))
        {
            if (status == BasePaymentStatus.Unpaid && !confirmed)
                return Fail(Error.Conflict("BasePayment.Unpaid", "No payment is currently confirmed."));
            if (status == BasePaymentStatus.NoCharge && confirmed && amount == 0)
                return Fail(Error.Conflict("BasePayment.NoCharge", "No base payment was due."));
        }

        if (!confirmed || status != BasePaymentStatus.Paid || amount <= 0 || cashier == null || paymentGate == null ||
            paidUtc == null || await BasePaymentChecks.ConflictsAsync(unit, id, user, gateId, amount, paidUtc.Value, mode, ct))
            return Fail(BasePaymentChecks.Unverified);
        if (expected != amount)
            return Fail(Error.Conflict("BasePayment.AmountMismatch", "The submitted amount differs from the confirmed payment."));

        await read.CommitAsync(ct);
        return Result<BasePaymentReceipt>.Ok(new(id, "Confirmed", row.Source,
            amount, cashier.Value, paymentGate.Value, DateTime.SpecifyKind(paidUtc.Value, DateTimeKind.Utc), mode.ToString()));
    }

    private static Result<BasePaymentReceipt> Fail(Error error) => Result<BasePaymentReceipt>.Fail(error);
}
