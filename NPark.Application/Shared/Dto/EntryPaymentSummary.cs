using NPark.Domain.Entities;

namespace NPark.Application.Shared.Dto;

public sealed record EntryPaymentSummary(Guid EntryRequestId, Guid PaymentSourceId, Guid CashierId, Guid GateId,
    decimal Amount, DateTime ConfirmedAtUtc, Guid? SettledBy, DateTime? SettledAt, string EntryStatus)
{
    internal static EntryPaymentSummary From(PendingEntryRequest entry) => new(entry.Id, entry.TicketId, entry.UserId, entry.GateId,
        entry.BaseAmount, DateTime.SpecifyKind(entry.PaymentConfirmedAtUtc!.Value, DateTimeKind.Utc), entry.SettledBy,
        entry.SettledAt, entry.Status.ToString());
}
