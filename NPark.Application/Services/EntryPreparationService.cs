using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Domain.Entities;

namespace NPark.Application.Services;

internal sealed class EntryPreparationService(IUnitOfWork db, ParkingBusinessClock clock)
{
    public async Task<Guid> ReserveTicketIdentityAsync(CancellationToken ct)
    {
        // The serializable preparation transaction protects the existing ticket/archive keys
        // while the unique pending-entry index reserves the four-byte QR identity for recovery.
        while (true)
        {
            var id = Guid.NewGuid();
            var qr = Convert.FromHexString(id.ToString("N")[..8]);
            if (!await db.AnyWithSpecAsync(new Matching<PendingEntryRequest>(x => x.UniqueGuidPart == qr), ct) &&
                !await db.AnyWithSpecAsync(new Matching<Ticket>(x => x.UniqueGuidPart == qr), ct) &&
                !await db.AnyWithSpecAsync(new Matching<TicketArchive>(x => x.UniqueGuidPart == qr), ct))
                return id;
        }
    }

    public async Task<Result<GateOperation>> StartAttemptAsync(PendingEntryRequest entry, ParkingGate gate, ushort controller,
        CancellationToken ct, Guid? attemptKey = null)
    {
        if (entry.CardReservationKey is { } card && await db.AnyWithSpecAsync(new Matching<Ticket>(x =>
            x.EndDate == null && x.CardNumber != null && x.CardNumber.Trim().ToUpper() == card), ct))
            return Result<GateOperation>.Fail(TicketExitEligibilityService.AsError("VisitorCardAlreadyInUse"));

        if (await db.AnyWithSpecAsync(new Matching<PendingEntryRequest>(x => x.ResourcesReserved && x.Id != entry.Id &&
            (entry.CardReservationKey != null && x.CardReservationKey == entry.CardReservationKey ||
             entry.SubscriberId != null && (x.SubscriberId == entry.SubscriberId ||
                entry.SubscriberNationalId != null && entry.SubscriberNationalId != "" && x.SubscriberNationalId == entry.SubscriberNationalId ||
                entry.SubscriberVehicleKey != null && x.SubscriberVehicleKey == entry.SubscriberVehicleKey) ||
             entry.LprCaptureId != null && x.LprCaptureId == entry.LprCaptureId)), ct))
            return Result<GateOperation>.Fail(TicketExitEligibilityService.AsError("EntryResourceReserved"));

        return await AuthorizeGateOperationHandler.AuthorizePendingEntryAsync(db, entry, gate, controller, clock.UtcNow, ct, attemptKey);
    }
}
