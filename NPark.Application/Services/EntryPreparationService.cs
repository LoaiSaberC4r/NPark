using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using LinqKit;
using NPark.Application.Specifications;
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

        // Existing reservations can carry a legacy key. Compare their stored plate inside
        // the serializable preparation transaction before writing the new unique key.
        var plate = entry.SubscriberId.HasValue ? entry.VehicleNumber : null;
        var conflicts = VehicleNumberComparison.Exact<PendingEntryRequest>(x => x.VehicleNumber, plate)
            .And(x => x.SubscriberId != null)
            .Or(x => entry.CardReservationKey != null && x.CardReservationKey == entry.CardReservationKey ||
                     entry.SubscriberId != null && (x.SubscriberId == entry.SubscriberId ||
                        entry.SubscriberNationalId != null && entry.SubscriberNationalId != "" &&
                        x.SubscriberNationalId == entry.SubscriberNationalId) ||
                     entry.LprCaptureId != null && x.LprCaptureId == entry.LprCaptureId)
            .And(x => x.ResourcesReserved && x.Id != entry.Id);
        if (await db.AnyWithSpecAsync(new Matching<PendingEntryRequest>(conflicts), ct))
            return Result<GateOperation>.Fail(TicketExitEligibilityService.AsError("EntryResourceReserved"));

        return await AuthorizeGateOperationHandler.AuthorizePendingEntryAsync(db, entry, gate, controller, clock.UtcNow, ct, attemptKey);
    }
}
