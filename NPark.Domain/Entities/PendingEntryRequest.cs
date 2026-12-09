using System.Globalization;
using NPark.Domain.Enums;
using NPark.Domain.Shared;

namespace NPark.Domain.Entities;

public enum EntryRequestStatus { Prepared, InProgress, Acknowledged, AttemptFailed, Issued }

public sealed class PendingEntryRequest
{
    private PendingEntryRequest() { }

    public PendingEntryRequest(Guid ticketId, Guid gateId, Guid userId, ushort controller, PriceType pricingMode,
        decimal amount, Guid? pricingSchemeId, DateTime start, DateTime utc, Guid? clientRequestId,
        string? fingerprint, string? vehicleNumber, string? cardNumber, ParkingMemberships? subscriber,
        Guid? hardwareEventId = null, Guid? lprCaptureId = null)
    {
        Id = Guid.NewGuid();
        TicketId = ticketId;
        UniqueGuidPart = Ticket.GetGuidUniquePart(ticketId);
        GateId = gateId;
        UserId = userId;
        ControllerId = controller;
        PricingMode = pricingMode;
        BaseAmount = amount;
        PricingSchemeId = pricingSchemeId;
        StartDate = start;
        CreatedAtUtc = utc;
        ClientRequestId = clientRequestId;
        Fingerprint = fingerprint;
        SubscriberId = subscriber?.Id;
        SubscriberNationalId = subscriber?.NationalId;
        VehicleNumber = subscriber?.VehicleNumber ?? (string.IsNullOrWhiteSpace(vehicleNumber) ? null : vehicleNumber);
        CardNumber = subscriber?.CardNumber ?? cardNumber;
        CardReservationKey = Normalize(CardNumber);
        SubscriberVehicleKey = CreateSubscriberVehicleKey();
        HardwareEventId = hardwareEventId;
        LprCaptureId = lprCaptureId;
        if (subscriber is null && pricingMode == PriceType.Enter)
            PaymentConfirmedAtUtc = utc;
    }

    public Guid Id { get; private set; }
    public Guid TicketId { get; private set; } // Also the existing base payment source identity.
    public byte[] UniqueGuidPart { get; private set; } = [];
    public Guid? ClientRequestId { get; private set; }
    public string? Fingerprint { get; private set; }
    public Guid GateId { get; private set; }
    public Guid UserId { get; private set; }
    public int ControllerId { get; private set; }
    public PriceType PricingMode { get; private set; }
    public Guid? PricingSchemeId { get; private set; }
    public decimal BaseAmount { get; private set; }
    public DateTime? PaymentConfirmedAtUtc { get; private set; }
    public Guid? SettledBy { get; private set; }
    public DateTime? SettledAt { get; private set; }
    public Guid? SubscriberId { get; private set; }
    public string? SubscriberNationalId { get; private set; }
    public string? SubscriberVehicleKey { get; private set; }
    public string? VehicleNumber { get; private set; }
    public string? CardNumber { get; private set; }
    public string? CardReservationKey { get; private set; }
    public DateTime StartDate { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public EntryRequestStatus Status { get; private set; }
    public bool ResourcesReserved { get; private set; }
    public Guid? CurrentOperationId { get; private set; }
    public Guid? HardwareEventId { get; private set; }
    public Guid? LprCaptureId { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void BeginAttempt(Guid operationId)
    {
        if (Status is not (EntryRequestStatus.Prepared or EntryRequestStatus.AttemptFailed))
            throw new InvalidOperationException("This entry request cannot start a physical attempt.");
        CurrentOperationId = operationId;
        SubscriberVehicleKey = CreateSubscriberVehicleKey();
        Status = EntryRequestStatus.InProgress;
        ResourcesReserved = true;
    }

    public void RecordAttemptOutcome(GateOperation operation)
    {
        EnsureCorrelation(operation);
        if (Status != EntryRequestStatus.InProgress)
            throw new InvalidOperationException("Only an in-progress request can record an attempt outcome.");
        if (operation.Status == GateOperationStatus.Acknowledged)
            Status = EntryRequestStatus.Acknowledged;
        else if (operation.Status is GateOperationStatus.Failed or GateOperationStatus.TimedOut or GateOperationStatus.Unknown)
        {
            Status = EntryRequestStatus.AttemptFailed;
            ResourcesReserved = false;
        }
        else
            throw new InvalidOperationException("The gate operation has no attempt outcome.");
    }

    public Ticket Issue(GateOperation operation, DateTime utc)
    {
        EnsureCorrelation(operation);
        if (Status != EntryRequestStatus.Acknowledged || operation.Status != GateOperationStatus.Acknowledged ||
            operation.AckStatusCode != 0 || operation.AcknowledgedAtUtc is not DateTime acknowledgedAt)
            throw new InvalidOperationException("A persisted successful entry acknowledgment is required.");

        var ticket = Ticket.Create(TicketId, StartDate, BaseAmount, GateId, UserId, DateOnly.FromDateTime(StartDate), PricingMode);
        if (SubscriberId.HasValue)
            ticket.SetSubscriber(SubscriberNationalId!, VehicleNumber, CardNumber);
        else
        {
            if (VehicleNumber is not null)
                ticket.SetVehicleNumber(VehicleNumber);
            if (CardNumber is not null)
                ticket.AssignVisitorCard(CardNumber);
            if (PaymentConfirmedAtUtc is DateTime paidAt)
                ticket.ConfirmBasePayment(UserId, GateId, DateTime.SpecifyKind(paidAt, DateTimeKind.Utc));
        }
        if (SettledBy is Guid collector)
            ticket.SetCollected(collector, SettledAt!.Value);
        ticket.ConfirmEntry(DateTime.SpecifyKind(acknowledgedAt, DateTimeKind.Utc));
        Status = EntryRequestStatus.Issued;
        CompletedAtUtc = utc;
        ResourcesReserved = false;
        return ticket;
    }

    public void Settle(Guid collector, DateTime collectedAt)
    {
        if (PaymentConfirmedAtUtc is null || BaseAmount <= 0 || SettledBy.HasValue || Status == EntryRequestStatus.Issued)
            throw new InvalidOperationException("The pending entry payment cannot be settled.");
        SettledBy = collector;
        SettledAt = collectedAt;
    }

    private void EnsureCorrelation(GateOperation operation)
    {
        if (CurrentOperationId != operation.Id || operation.EntryRequestId != Id || operation.TicketIdSnapshot != TicketId ||
            operation.GateId != GateId || operation.UserId != UserId || operation.ControllerId != ControllerId ||
            operation.Type != GateOperationType.Entry || operation.CompletionMode != GateOperationCompletionMode.Hardware ||
            operation.IsAutomaticVisitorEntry != HardwareEventId.HasValue)
            throw new InvalidOperationException("The gate operation does not belong to this entry attempt.");
    }

    private static string? Normalize(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();

    private string? CreateSubscriberVehicleKey()
    {
        if (!SubscriberId.HasValue)
            return null;

        var key = VehicleNumberNormalizer.NormalizeForComparison(VehicleNumber);
        if (key.Length == 0)
            return null;

        // Encode each UTF-16 code unit for the existing collated unique index. The prefix alone
        // exceeds the 20-character membership plate limit, so it cannot overlap a legacy key.
        return "NPARKVEHICLENORMALIZED1" +
            string.Concat(key.Select(character => ((int)character).ToString("X4", CultureInfo.InvariantCulture)));
    }
}

public sealed class PendingEntryAttachment(Guid id, Guid entryRequestId, string path, bool isScannerPhoto)
{
    public Guid Id { get; private set; } = id;
    public Guid EntryRequestId { get; private set; } = entryRequestId;
    public string Path { get; private set; } = path;
    public bool IsScannerPhoto { get; private set; } = isScannerPhoto;
}
