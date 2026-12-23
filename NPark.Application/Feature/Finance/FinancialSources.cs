using BuildingBlock.Application.Repositories;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.Finance;

// The first two values are the keys of the existing unique parking detail index.
public enum PaymentCategory { Base = 1, Sanction = 2, Membership = 3 }
public enum PaymentSource { PendingEntry, Ticket, Archive, Sanction, Membership }

public sealed class FinancialSource
{
    public PaymentCategory Category { get; init; }
    public MembershipAction? Action { get; init; }
    public PaymentSource Source { get; init; }
    public Guid SourceRecordId { get; init; }
    public Guid ReferenceId { get; init; }
    public decimal Amount { get; init; }
    public Guid? EmployeeUserId { get; init; }
    public Guid? GateId { get; init; }
    internal Guid? EntryGateId { get; init; }
    public DateTime? ConfirmedUtc { get; init; }
    // Only for the established daily collection policy. Never a payment confirmation.
    internal DateOnly? CollectionDateFallback { get; init; }
    public PriceType? PricingMode { get; init; }
    public bool Settled { get; init; }
    public Guid? SettlementId { get; init; }
    public Guid? SupervisorId { get; init; }
    public bool Subscriber { get; init; }
    public bool Ambiguous { get; init; }

    internal PaymentLine Line(ParkingBusinessClock clock) => new(Category.ToString(), SourceRecordId, Source.ToString(),
        ReferenceId, Amount, EmployeeUserId, GateId, ConfirmedUtc is DateTime utc ? DateTime.SpecifyKind(utc, DateTimeKind.Utc) : null,
        ConfirmedUtc is DateTime paid ? DateOnly.FromDateTime(clock.ToBusinessTime(paid)) : null,
        ConfirmedUtc == null, PricingMode?.ToString(), Settled, SettlementId, Ambiguous);
}

public sealed record PaymentLine(string Category, Guid SourceRecordId, string Source, Guid ReferenceId, decimal Amount,
    Guid? EmployeeUserId, Guid? GateId, DateTime? PaymentConfirmedAtUtc, DateOnly? BusinessDate,
    bool LegacyDate, string? PricingMode, bool Settled, Guid? SettlementId, bool Ambiguous);

public sealed class FinancialSources(IDbContextProvider provider, ParkingBusinessClock clock)
{
    // Selection IDs can be pushed into each branch. Suppression still checks *all* gates,
    // employees and dates, so a filter never resurrects a superseded payment.
    // Never use the entry/exit gate or the ticket creator as a missing payment attribution.
    public IQueryable<FinancialSource> Query(bool parking = true, bool membership = true,
        Guid[]? baseIds = null, Guid[]? sanctionIds = null, Guid? paymentGate = null)
    {
        var db = provider.Context;
        var live = db.Set<Ticket>().AsNoTracking().Where(t => t.Price > 0 &&
            (t.BasePaymentStatus == BasePaymentStatus.Paid || t.IsCashierCollected && t.BasePaymentStatus == BasePaymentStatus.Legacy));
        var past = db.Set<TicketArchive>().AsNoTracking().Where(t => t.Price > 0 &&
            (t.BasePaymentStatus == BasePaymentStatus.Paid || t.IsCashierCollected && t.BasePaymentStatus == BasePaymentStatus.Legacy));
        var entries = db.Set<PendingEntryRequest>().AsNoTracking().Where(t =>
            t.PaymentConfirmedAtUtc != null && t.BaseAmount > 0);
        var fines = db.Set<TicketExceedTransaction>().AsNoTracking()
            .Where(t => t.PaymentStatus != SanctionPaymentStatus.Assessed && t.ExceedAmount > 0);
        if (baseIds != null)
        {
            live = live.Where(t => baseIds.Contains(t.Id));
            past = past.Where(t => baseIds.Contains(t.Id));
            entries = entries.Where(t => baseIds.Contains(t.TicketId));
        }
        if (sanctionIds != null) fines = fines.Where(t => sanctionIds.Contains(t.Id));
        var waiting = entries;
        var tickets = live;
        var archives = past;
        if (paymentGate.HasValue)
        {
            waiting = waiting.Where(t => t.GateId == paymentGate);
            tickets = tickets.Where(t => t.BasePaymentGateId == paymentGate);
            archives = archives.Where(t => t.BasePaymentGateId == paymentGate);
            fines = fines.Where(t => (t.PaymentGateId ?? t.GateId) == paymentGate);
        }

        // Retain the original positive confirmation for review if issuance lost its successor.
        var pending = waiting.Where(t => !live.Any(l => l.Id == t.TicketId) && !past.Any(a => a.Id == t.TicketId))
            .Select(t => new FinancialSource
            {
                Category = PaymentCategory.Base, Source = PaymentSource.PendingEntry, Action = null, SourceRecordId = t.TicketId,
                ReferenceId = t.TicketId, Amount = t.BaseAmount, EmployeeUserId = t.UserId, GateId = t.GateId, EntryGateId = t.GateId,
                ConfirmedUtc = t.PaymentConfirmedAtUtc, CollectionDateFallback = null, PricingMode = t.PricingMode,
                Settled = t.SettledBy != null, SettlementId = null, SupervisorId = t.SettledBy, Subscriber = t.SubscriberId != null,
                Ambiguous = (t.SettledAt != null) != (t.SettledBy != null) || t.Status == EntryRequestStatus.Issued || t.PricingMode != PriceType.Enter ||
                    db.Set<Ticket>().Any(x => x.Id == t.TicketId) || db.Set<TicketArchive>().Any(x => x.Id == t.TicketId)
            });
        var active = tickets.Where(t => !past.Any(a => a.Id == t.Id)).Select(t => new FinancialSource
        {
            Category = PaymentCategory.Base, Source = PaymentSource.Ticket, Action = null, SourceRecordId = t.Id,
            ReferenceId = t.Id, Amount = t.Price, EmployeeUserId = t.BasePaymentCashierId, GateId = t.BasePaymentGateId, EntryGateId = t.GateId,
            ConfirmedUtc = t.BasePaymentConfirmedAtUtc,
            CollectionDateFallback = t.BasePaymentConfirmedAtUtc == null
                ? DateOnly.FromDateTime(t.StartDate) : null,
            PricingMode = t.PricingModeSnapshot, Settled = t.IsCollected || t.CollectedBy != null, SettlementId = null,
            SupervisorId = t.CollectedBy, Subscriber = t.IsSubscriber,
            Ambiguous = !t.IsCashierCollected || t.BasePaymentGateId == null || t.BasePaymentCashierId == null ||
                t.BasePaymentStatus == BasePaymentStatus.Paid && (t.BasePaymentConfirmedAtUtc == null || t.PricingModeSnapshot == null) ||
                t.IsCollected != (t.CollectedBy != null) || t.IsCollected != (t.CollectedDate != null) ||
                t.PricingModeSnapshot == PriceType.Enter && t.GateId != t.BasePaymentGateId ||
                db.Set<TicketArchive>().Any(x => x.Id == t.Id)
        });
        var archived = archives.Select(t => new FinancialSource
        {
            Category = PaymentCategory.Base, Source = PaymentSource.Archive, Action = null, SourceRecordId = t.Id,
            ReferenceId = t.Id, Amount = t.Price, EmployeeUserId = t.BasePaymentCashierId, GateId = t.BasePaymentGateId, EntryGateId = t.GateId,
            ConfirmedUtc = t.BasePaymentConfirmedAtUtc,
            CollectionDateFallback = t.BasePaymentConfirmedAtUtc == null
                ? DateOnly.FromDateTime(t.PricingModeSnapshot == PriceType.Exit ? t.EndDate : t.StartDate) : null,
            PricingMode = t.PricingModeSnapshot, Settled = t.IsCollected || t.CollectedBy != null, SettlementId = null,
            SupervisorId = t.CollectedBy, Subscriber = t.IsSubscriber,
            Ambiguous = !t.IsCashierCollected || t.BasePaymentGateId == null || t.BasePaymentCashierId == null ||
                t.BasePaymentStatus == BasePaymentStatus.Paid && (t.BasePaymentConfirmedAtUtc == null || t.PricingModeSnapshot == null) ||
                t.IsCollected != (t.CollectedBy != null) || t.IsCollected != (t.CollectedDate != null) ||
                t.PricingModeSnapshot == PriceType.Enter && t.GateId != t.BasePaymentGateId ||
                db.Set<Ticket>().Any(x => x.Id == t.Id)
        });
        var sanctions = fines
            .Select(t => new FinancialSource
            {
                Category = PaymentCategory.Sanction, Source = PaymentSource.Sanction, Action = null, SourceRecordId = t.Id,
                ReferenceId = t.TicketIdSnapshot, Amount = t.ExceedAmount, EmployeeUserId = t.PaymentCashierId ?? t.UserCollectId,
                GateId = t.PaymentGateId ?? t.GateId, EntryGateId = t.TicketGateId, ConfirmedUtc = t.PaymentConfirmedAtUtc, CollectionDateFallback = null,
                PricingMode = null, Settled = t.SuperVisorCollectorId != null, SettlementId = null,
                SupervisorId = t.SuperVisorCollectorId, Subscriber = t.IsSubscriber,
                Ambiguous = (t.SuperVisorCollectorId != null) != (t.SuperVisorCollectedAt != null) ||
                    t.PaymentStatus == SanctionPaymentStatus.Confirmed && (t.PaymentConfirmedAtUtc == null ||
                        t.PaymentCashierId != t.UserCollectId || t.PaymentGateId != t.GateId)
            });
        var fees = db.Set<MembershipTransaction>().AsNoTracking().Where(t => t.Amount > 0)
            .Select(t => new FinancialSource
            {
                Category = PaymentCategory.Membership, Source = PaymentSource.Membership, Action = t.TransactionType, SourceRecordId = t.Id,
                ReferenceId = t.MembershipId, Amount = t.Amount, EmployeeUserId = t.ReceivedByUserId,
                GateId = t.GateId, EntryGateId = null, ConfirmedUtc = t.PaymentConfirmedAtUtc, CollectionDateFallback = null,
                PricingMode = null, Settled = t.SettlementId != null, SettlementId = t.SettlementId,
                SupervisorId = null, Subscriber = true,
                Ambiguous = (t.SettlementId != null) != (t.SettledAtUtc != null) ||
                    t.TransactionType != MembershipAction.Creation && t.TransactionType != MembershipAction.Renewal
            });

        if (paymentGate.HasValue) fees = fees.Where(x => x.GateId == paymentGate);
        if (!parking) return membership ? fees : fees.Where(x => false);
        var bases = pending.Concat(active).Concat(archived);
        var sources = baseIds is { Length: 0 } ? sanctions :
            sanctionIds is { Length: 0 } ? bases : bases.Concat(sanctions);
        if (membership) sources = sources.Concat(fees);

        var gatePairs = from entry in db.Set<ParkingGate>()
                        join payment in db.Set<ParkingGate>()
                            on entry.ParkingSystemConfigurationId equals payment.ParkingSystemConfigurationId
                        select new { Entry = entry.Id, Payment = payment.Id, payment.GateType };

        // A persisted detail is conclusive even if a legacy source flag disagrees.
        return from p in sources
               join d in db.Set<TicketCollectionTransactionTicket>().AsNoTracking()
                   on new { Type = (int)p.Category, p.SourceRecordId }
                   equals new { Type = (int)d.FinancialItemType, d.SourceRecordId } into details
               from detail in details.DefaultIfEmpty()
               select new FinancialSource
               {
                   Category = p.Category, Source = p.Source, Action = p.Action, SourceRecordId = p.SourceRecordId,
                   ReferenceId = p.ReferenceId, Amount = p.Amount, EmployeeUserId = p.EmployeeUserId,
                   GateId = p.GateId, ConfirmedUtc = p.ConfirmedUtc, CollectionDateFallback = p.CollectionDateFallback,
                   PricingMode = p.PricingMode, Settled = p.Settled || detail != null,
                   SettlementId = detail == null ? p.SettlementId : detail.TicketCollectionTransactionId,
                   SupervisorId = p.SupervisorId, Subscriber = p.Subscriber,
                   Ambiguous = p.Ambiguous ||
                       p.Category != PaymentCategory.Membership && !gatePairs.Any(g =>
                           g.Entry == p.EntryGateId && g.Payment == p.GateId &&
                           (p.Category == PaymentCategory.Sanction ? g.GateType == GateType.Exit :
                               p.PricingMode == null || p.PricingMode == PriceType.Enter && g.GateType == GateType.Entrance ||
                               p.PricingMode == PriceType.Exit && g.GateType == GateType.Exit)) ||
                       p.Category == PaymentCategory.Base && p.Source != PaymentSource.PendingEntry &&
                           entries.Any(x => x.TicketId == p.SourceRecordId && (x.Status != EntryRequestStatus.Issued ||
                               x.BaseAmount != p.Amount || x.GateId != p.GateId || x.UserId != p.EmployeeUserId ||
                               x.PaymentConfirmedAtUtc != p.ConfirmedUtc || x.PricingMode != p.PricingMode ||
                               x.SettledBy != null && x.SettledBy != p.SupervisorId)) ||
                       detail != null && (!p.Settled || detail.AmountCollected != p.Amount ||
                       detail.ResponsibleUserId != p.EmployeeUserId || detail.TicketIdSnapshot != p.ReferenceId ||
                       detail.PaymentConfirmedAtUtc != null && detail.PaymentConfirmedAtUtc != p.ConfirmedUtc ||
                       detail.PricingModeSnapshot != null && detail.PricingModeSnapshot != p.PricingMode)
               };
    }

    // The same complete, all-date population feeds balance, preview and confirmation.
    internal IQueryable<FinancialSource> Drawer(ParkingGate gate)
    {
        var entrance = gate.GateType == GateType.Entrance;
        var q = Query(sanctionIds: entrance ? [] : null, paymentGate: gate.Id).Where(p => !p.Settled);
        return entrance ? q.Where(p => p.PricingMode != PriceType.Exit) : q;
    }

    public IQueryable<FinancialSource> ForDailyCollection(IQueryable<FinancialSource> q, DateOnly day)
    {
        var start = clock.StartOfDayUtc(day);
        var end = clock.StartOfDayUtc(day.AddDays(1));
        return q.Where(x => x.Category == PaymentCategory.Base &&
            (x.ConfirmedUtc == null ? x.CollectionDateFallback == day : x.ConfirmedUtc >= start && x.ConfirmedUtc < end));
    }

    public IQueryable<FinancialSource> Period(IQueryable<FinancialSource> q, DateOnly? from, DateOnly? to)
    {
        if (from is DateOnly first)
        {
            var start = clock.StartOfDayUtc(first);
            q = q.Where(x => x.ConfirmedUtc >= start);
        }
        if (to is DateOnly last)
        {
            var end = clock.StartOfDayUtc(last.AddDays(1));
            q = q.Where(x => x.ConfirmedUtc < end);
        }
        return q;
    }
}
