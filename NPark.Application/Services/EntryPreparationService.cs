using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using LinqKit;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Specifications;
using NPark.Domain.Entities;

namespace NPark.Application.Services;

internal sealed class EntryPreparationService(IUnitOfWork db, ParkingBusinessClock clock,
    IDbContextProvider provider, IEntryLock locks, IAdmissionCapacity capacity)
{
    public Task<bool> LockAdmissionAsync(Guid gateId, CancellationToken ct) => capacity.LockAsync(gateId, ct);

    // Take this before the serializable QR/idempotency range reads whenever the plate is known.
    public Task<bool> LockVehicleAsync(string? vehicle, CancellationToken ct) => locks.VehicleAsync(vehicle, ct);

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
        var plate = entry.VehicleNumber;
        var matchesVehicle = VehicleNumberComparison.Exact<PendingEntryRequest>(x => x.VehicleNumber, plate);
        if (!string.IsNullOrWhiteSpace(plate))
        {
            var inside = VehicleNumberComparison.Exact<Ticket>(x => x.VehicleNumber, plate).And(x => x.EndDate == null);
            if (await db.AnyWithSpecAsync(new Matching<Ticket>(inside), ct))
                return Result<GateOperation>.Fail(EntryRequestReader.Error("VehicleAlreadyInsideParking"));

            // Terminal failure frees the controller, but the original paid request remains recoverable.
            var unresolved = await provider.Context.Set<PendingEntryRequest>().AsNoTracking()
                .Where(matchesVehicle).Where(x => x.Id != entry.Id && !x.ResourcesReserved &&
                    x.Status != EntryRequestStatus.Issued && x.PaymentConfirmedAtUtc != null && x.BaseAmount > 0)
                .Select(x => new { x.Id, x.UserId, x.GateId }).Take(2).ToListAsync(ct);
            if (unresolved.Count != 0)
            {
                var error = EntryRequestReader.Error("EntryPaidRequestPending");
                if (unresolved is [var prior] && entry.HardwareEventId == null &&
                    prior.UserId == entry.UserId && prior.GateId == entry.GateId)
                    error = error with { PublicExtensions = new Dictionary<string, object?> { ["entryRequestId"] = prior.Id } };
                return Result<GateOperation>.Fail(error);
            }
        }

        if (entry.CardReservationKey is { } card && await db.AnyWithSpecAsync(new Matching<Ticket>(x =>
            x.EndDate == null && x.CardNumber != null && x.CardNumber.Trim().ToUpper() == card), ct))
            return Result<GateOperation>.Fail(TicketExitEligibilityService.AsError("VisitorCardAlreadyInUse"));

        // Existing reservations can carry a legacy key. Compare their stored plate inside
        // the serializable preparation transaction before writing the new unique key.
        var conflicts = matchesVehicle
            .Or(x => entry.CardReservationKey != null && x.CardReservationKey == entry.CardReservationKey ||
                     entry.SubscriberId != null && (x.SubscriberId == entry.SubscriberId ||
                        entry.SubscriberNationalId != null && entry.SubscriberNationalId != "" &&
                        x.SubscriberNationalId == entry.SubscriberNationalId) ||
                     entry.LprCaptureId != null && x.LprCaptureId == entry.LprCaptureId)
            .And(x => x.ResourcesReserved && x.Id != entry.Id);
        if (await db.AnyWithSpecAsync(new Matching<PendingEntryRequest>(conflicts), ct))
            return Result<GateOperation>.Fail(TicketExitEligibilityService.AsError("EntryResourceReserved"));

        if (await capacity.CheckAsync(gate.ParkingSystemConfigurationId, ct) is { } refusal)
            return Result<GateOperation>.Fail(refusal);

        return await AuthorizeGateOperationHandler.AuthorizePendingEntryAsync(db, entry, gate, controller, clock.UtcNow, ct, attemptKey);
    }
}
