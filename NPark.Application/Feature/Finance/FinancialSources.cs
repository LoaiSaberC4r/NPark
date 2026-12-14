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
    public PaymentSource Source { get; init; }
    public Guid SourceRecordId { get; init; }
    public Guid ReferenceId { get; init; }
    public decimal Amount { get; init; }
    public Guid? EmployeeUserId { get; init; }
    public Guid? GateId { get; init; }
    public DateTime? ConfirmedUtc { get; init; }
    public DateOnly? RecordedDate { get; init; }
    public PriceType? PricingMode { get; init; }
    public bool Settled { get; init; }
    public Guid? SettlementId { get; init; }
    public Guid? SupervisorId { get; init; }
    public bool Subscriber { get; init; }
    public bool Ambiguous { get; init; }

    internal PaymentLine Line(ParkingBusinessClock clock) => new(Category.ToString(), SourceRecordId, Source.ToString(),
        ReferenceId, Amount, EmployeeUserId, GateId, ConfirmedUtc is DateTime utc ? DateTime.SpecifyKind(utc, DateTimeKind.Utc) : null,
        RecordedDate ?? (ConfirmedUtc is DateTime paid ? DateOnly.FromDateTime(clock.ToBusinessTime(paid)) : null),
        ConfirmedUtc == null, PricingMode?.ToString(), Settled, SettlementId, Ambiguous);
}

public sealed record PaymentLine(string Category, Guid SourceRecordId, string Source, Guid ReferenceId, decimal Amount,
    Guid? EmployeeUserId, Guid? GateId, DateTime? PaymentConfirmedAtUtc, DateOnly? BusinessDate,
    bool LegacyDate, string? PricingMode, bool Settled, Guid? SettlementId, bool Ambiguous);

public sealed class FinancialSources(IDbContextProvider provider, ParkingBusinessClock clock)
{
    // Choose one representation before applying any employee, gate or period filter.
    // Never use the entry/exit gate or the ticket creator as a missing payment attribution.
    public IQueryable<FinancialSource> Query(bool parking = true, bool membership = true)
    {
        var db = provider.Context;
        var live = db.Set<Ticket>().AsNoTracking().Where(t => t.IsCashierCollected && t.Price > 0 &&
            (t.BasePaymentStatus == BasePaymentStatus.Paid || t.BasePaymentStatus == BasePaymentStatus.Legacy));
        var past = db.Set<TicketArchive>().AsNoTracking().Where(t => t.IsCashierCollected && t.Price > 0 &&
            (t.BasePaymentStatus == BasePaymentStatus.Paid || t.BasePaymentStatus == BasePaymentStatus.Legacy));
        var waiting = db.Set<PendingEntryRequest>().AsNoTracking().Where(t =>
            t.Status != EntryRequestStatus.Issued && t.PaymentConfirmedAtUtc != null && t.BaseAmount > 0);

        var pending = waiting.Where(t => !live.Any(l => l.Id == t.TicketId) && !past.Any(a => a.Id == t.TicketId))
            .Select(t => new FinancialSource
            {
                Category = PaymentCategory.Base, Source = PaymentSource.PendingEntry, SourceRecordId = t.TicketId,
                ReferenceId = t.TicketId, Amount = t.BaseAmount, EmployeeUserId = t.UserId, GateId = t.GateId,
                ConfirmedUtc = t.PaymentConfirmedAtUtc, RecordedDate = null, PricingMode = t.PricingMode,
                Settled = t.SettledBy != null, SettlementId = null, SupervisorId = t.SettledBy, Subscriber = false,
                Ambiguous = db.Set<Ticket>().Any(x => x.Id == t.TicketId) || db.Set<TicketArchive>().Any(x => x.Id == t.TicketId)
            });
        var active = live.Where(t => !past.Any(a => a.Id == t.Id)).Select(t => new FinancialSource
        {
            Category = PaymentCategory.Base, Source = PaymentSource.Ticket, SourceRecordId = t.Id,
            ReferenceId = t.Id, Amount = t.Price, EmployeeUserId = t.BasePaymentCashierId, GateId = t.BasePaymentGateId,
            ConfirmedUtc = t.BasePaymentConfirmedAtUtc,
            RecordedDate = t.BasePaymentConfirmedAtUtc == null ? DateOnly.FromDateTime(t.StartDate) : null,
            PricingMode = t.PricingModeSnapshot, Settled = t.IsCollected || t.CollectedBy != null, SettlementId = null,
            SupervisorId = t.CollectedBy, Subscriber = t.IsSubscriber,
            Ambiguous = waiting.Any(x => x.TicketId == t.Id) || db.Set<TicketArchive>().Any(x => x.Id == t.Id)
        });
        var archived = past.Select(t => new FinancialSource
        {
            Category = PaymentCategory.Base, Source = PaymentSource.Archive, SourceRecordId = t.Id,
            ReferenceId = t.Id, Amount = t.Price, EmployeeUserId = t.BasePaymentCashierId, GateId = t.BasePaymentGateId,
            ConfirmedUtc = t.BasePaymentConfirmedAtUtc,
            RecordedDate = t.BasePaymentConfirmedAtUtc == null
                ? DateOnly.FromDateTime(t.PricingModeSnapshot == PriceType.Exit ? t.EndDate : t.StartDate) : null,
            PricingMode = t.PricingModeSnapshot, Settled = t.IsCollected || t.CollectedBy != null, SettlementId = null,
            SupervisorId = t.CollectedBy, Subscriber = t.IsSubscriber,
            Ambiguous = waiting.Any(x => x.TicketId == t.Id) || db.Set<Ticket>().Any(x => x.Id == t.Id)
        });
        var sanctions = db.Set<TicketExceedTransaction>().AsNoTracking()
            .Where(t => t.PaymentStatus != SanctionPaymentStatus.Assessed && t.ExceedAmount > 0)
            .Select(t => new FinancialSource
            {
                Category = PaymentCategory.Sanction, Source = PaymentSource.Sanction, SourceRecordId = t.Id,
                ReferenceId = t.TicketIdSnapshot, Amount = t.ExceedAmount, EmployeeUserId = t.PaymentCashierId ?? t.UserCollectId,
                GateId = t.PaymentGateId ?? t.GateId, ConfirmedUtc = t.PaymentConfirmedAtUtc,
                RecordedDate = t.PaymentConfirmedAtUtc == null ? DateOnly.FromDateTime(t.CreatedAt) : null,
                PricingMode = null, Settled = t.SuperVisorCollectorId != null, SettlementId = null,
                SupervisorId = t.SuperVisorCollectorId, Subscriber = t.IsSubscriber, Ambiguous = false
            });
        var fees = db.Set<MembershipTransaction>().AsNoTracking().Where(t => t.Amount > 0)
            .Select(t => new FinancialSource
            {
                Category = PaymentCategory.Membership, Source = PaymentSource.Membership, SourceRecordId = t.Id,
                ReferenceId = t.MembershipId, Amount = t.Amount, EmployeeUserId = t.ReceivedByUserId,
                GateId = t.GateId, ConfirmedUtc = t.PaymentConfirmedAtUtc, RecordedDate = t.BusinessDate,
                PricingMode = null, Settled = t.SettlementId != null, SettlementId = t.SettlementId,
                SupervisorId = null, Subscriber = true, Ambiguous = false
            });

        if (!parking) return membership ? fees : fees.Where(x => false);
        var sources = pending.Concat(active).Concat(archived).Concat(sanctions);
        if (membership) sources = sources.Concat(fees);

        // A persisted detail is conclusive even if a legacy source flag disagrees.
        return from p in sources
               join d in db.Set<TicketCollectionTransactionTicket>().AsNoTracking()
                   on new { Type = (int)p.Category, p.SourceRecordId }
                   equals new { Type = (int)d.FinancialItemType, d.SourceRecordId } into details
               from detail in details.DefaultIfEmpty()
               select new FinancialSource
               {
                   Category = p.Category, Source = p.Source, SourceRecordId = p.SourceRecordId,
                   ReferenceId = p.ReferenceId, Amount = p.Amount, EmployeeUserId = p.EmployeeUserId,
                   GateId = p.GateId, ConfirmedUtc = p.ConfirmedUtc, RecordedDate = p.RecordedDate,
                   PricingMode = p.PricingMode, Settled = p.Settled || detail != null,
                   SettlementId = detail == null ? p.SettlementId : detail.TicketCollectionTransactionId,
                   SupervisorId = p.SupervisorId, Subscriber = p.Subscriber, Ambiguous = p.Ambiguous
               };
    }

    public IQueryable<FinancialSource> Period(IQueryable<FinancialSource> q, DateOnly? from, DateOnly? to)
    {
        if (from is DateOnly first)
        {
            var start = clock.StartOfDayUtc(first);
            q = q.Where(x => x.RecordedDate != null ? x.RecordedDate >= first : x.ConfirmedUtc >= start);
        }
        if (to is DateOnly last)
        {
            var end = clock.StartOfDayUtc(last.AddDays(1));
            q = q.Where(x => x.RecordedDate != null ? x.RecordedDate <= last : x.ConfirmedUtc < end);
        }
        return q;
    }
}
