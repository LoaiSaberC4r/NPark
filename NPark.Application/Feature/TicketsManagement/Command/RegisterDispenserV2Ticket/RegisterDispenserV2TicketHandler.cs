using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Application.Shared.Dto;
using NPark.Application.Specifications;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.TicketsManagement.Command.RegisterDispenserV2Ticket;

public sealed record RegisterDispenserV2TicketCommand(Guid HardwareEventId) : ITransactionalCommand<DispenserRegistration>;
public sealed record DispenserRegistration(TicketAddedNotification? Added = null, string? Rejection = null);

internal sealed class RegisterDispenserV2TicketHandler(IUnitOfWork db, IDbContextProvider provider,
    EntryPreparationService preparation, IEntryLock locks, IAdmissionCapacity capacity, IEntryLprMatchingService lpr,
    IOptions<AutomaticVisitorEntryOptions> options, ParkingBusinessClock clock, ILogger<RegisterDispenserV2TicketHandler> logger)
    : ICommandHandler<RegisterDispenserV2TicketCommand, DispenserRegistration>
{
    public async Task<Result<DispenserRegistration>> Handle(RegisterDispenserV2TicketCommand request, CancellationToken ct)
    {
        // Take the transaction-owned mapping lock before reading the event to avoid shared-to-exclusive
        // lock conversion races between recovery and live delivery. The command runs at Serializable.
        if (!await locks.MappingAsync(ct))
            return Result<DispenserRegistration>.Fail(IAdmissionCapacity.Busy);

        var hardware = await db.Repository<ParkingHardwareEvent>().GetByIdAsync(request.HardwareEventId, ct);
        if (hardware is null || !ParkingEventPacketCodec.TryReadPaperTicket(hardware, out var qr))
            return Result<DispenserRegistration>.Fail(Error.Conflict("InvalidDispenserV2Event", "Invalid paper event."));

        var identities = provider.Context.Set<DispenserV2TicketIdentity>().AsNoTracking();
        var previous = await identities.SingleOrDefaultAsync(x => x.HardwareEventId == hardware.Id, ct);
        if (previous != null || hardware.ProcessingStatus != ParkingEventProcessingStatus.Received)
        {
            if (previous != null && previous.Matches(hardware, qr.TicketSequence, qr.OriginalQrBytes))
                return Result<DispenserRegistration>.Ok(new());
            return Result<DispenserRegistration>.Ok(new(Rejection: hardware.FailureReasonCode ?? "DispenserV2IdentityConflict"));
        }

        var now = clock.UtcNow;
        Result<DispenserRegistration> Reject(string reason)
        {
            hardware.Finish(ParkingEventProcessingStatus.Rejected, reason, now);
            logger.LogWarning("V2 registration rejected. HardwareEventId={HardwareEventId}, ControllerId={ControllerId}, " +
                "HardwareGateId={HardwareGateId}, TicketSequence={TicketSequence}, FailureReasonCode={FailureReasonCode}",
                hardware.Id, qr.ControllerId, qr.HardwareGateId, qr.TicketSequence, reason);
            return Result<DispenserRegistration>.Ok(new(Rejection: reason));
        }

        if (!options.Value.Supports(qr.ControllerId))
            return Reject("UnsupportedVisitorController");
        var gate = await GateOperationService.ResolveEntranceAsync(db, qr.ControllerId, ct);
        if (gate == null)
            return Reject("EntranceControllerNotMapped");

        var parking = gate.ParkingSystemConfigurationId;
        // The first committed lane binds a global controller. Seek one covering index entry
        // rather than scanning the controller's complete issuance history on every delivery.
        var lane = await identities.Where(x => x.ControllerId == qr.ControllerId)
            .OrderBy(x => x.GateId).Select(x => new { x.GateId, x.ParkingSystemConfigurationId, x.HardwareGateId })
            .FirstOrDefaultAsync(ct);
        if (gate.GateNumber != qr.HardwareGateId || hardware.GateId.HasValue && hardware.GateId != gate.Id ||
            lane != null && (lane.GateId != gate.Id || lane.ParkingSystemConfigurationId != parking ||
                lane.HardwareGateId != qr.HardwareGateId))
            return Reject("DispenserV2ControllerMappingConflict");

        hardware.ResolveGate(gate.Id);
        if ((await db.Repository<ParkingSystemConfiguration>().GetByIdAsync(parking, ct))?.PriceType != PriceType.Exit)
            return Reject("AutomaticVisitorEntryRequiresExitPricing");
        if (options.Value.SystemUserId is not Guid userId || userId == Guid.Empty ||
            !await db.AnyWithSpecAsync(new Matching<User>(x => x.Id == userId), ct))
            return Reject("AutomaticVisitorSystemActorUnavailable");

        if (!await preparation.LockAdmissionAsync(gate.Id, ct))
            return Result<DispenserRegistration>.Fail(IAdmissionCapacity.Busy);

        // A validated frame fixes every byte for a controller/epoch/sequence. A different event
        // with an already registered lane sequence is a conflict, even if its timestamp is newer.
        if (await identities.AnyAsync(x => x.ParkingSystemConfigurationId == parking &&
            x.ControllerId == qr.ControllerId && x.HardwareGateId == qr.HardwareGateId &&
            x.TicketSequence == qr.TicketSequence, ct))
            return Reject("DispenserV2IdentityConflict");

        var capture = await lpr.FindAsync(gate, qr.ControllerId, qr.EntryUtc, ct);
        if (capture == null)
            logger.LogInformation("V2 LPR match unavailable. HardwareEventId={HardwareEventId}, GateId={GateId}", hardware.Id, gate.Id);
        else if (!await CanClaimAsync(capture, ct))
        {
            logger.LogWarning("V2 LPR assignment conflict. HardwareEventId={HardwareEventId}, CaptureId={CaptureId}",
                hardware.Id, capture.Id);
            capture = null;
        }

        var slots = await capacity.ReadAsync(ct);
        if (slots.IsFull == true)
            logger.LogWarning("V2 entry exceeds capacity. HardwareEventId={HardwareEventId}, ParkingSystemConfigurationId={ParkingSystemConfigurationId}, " +
                "Capacity={Capacity}, OccupiedAndReservedSlots={OccupiedAndReservedSlots}", hardware.Id, parking,
                slots.TotalCapacity, slots.OccupiedAndReservedSlots + 1);

        var id = await preparation.ReserveTicketIdentityAsync(ct);
        var start = clock.ToBusinessTime(qr.EntryUtc);
        var ticket = Ticket.Create(id, start, 0m, gate.Id, userId, DateOnly.FromDateTime(start), PriceType.Exit);
        if (capture != null)
        {
            capture.Claim(id, now);
            ticket.SetVehicleNumber(capture.VehicleNumber.Trim());
        }
        ticket.ConfirmEntry(qr.EntryUtc);
        await db.Repository<Ticket>().AddAsync(ticket, ct);
        await db.Repository<DispenserV2TicketIdentity>().AddAsync(new(id, parking, gate.Id, qr.ControllerId,
            qr.HardwareGateId, qr.TicketSequence, qr.OriginalQrBytes, qr.EntryUtc, hardware.ReceivedAtUtc, hardware.Id), ct);
        hardware.RecordTicket(id, capture?.Id);
        hardware.Finish(ParkingEventProcessingStatus.Completed, null, now);
        return Result<DispenserRegistration>.Ok(new(TicketIssuanceService.TicketAdded(ticket, gate, true, null)));
    }

    private async Task<bool> CanClaimAsync(LprCapture capture, CancellationToken ct)
    {
        // The admission lock, serializable capture read and rowversion protect the claim until commit.
        var plate = capture.VehicleNumber;
        if (string.IsNullOrWhiteSpace(plate) || !await preparation.LockVehicleAsync(plate, ct))
            return false;
        var context = provider.Context;
        return !await context.Set<Ticket>().Where(x => x.EndDate == null)
                .AnyAsync(VehicleNumberComparison.Exact<Ticket>(x => x.VehicleNumber, plate), ct)
            && !await context.Set<PendingEntryRequest>().AnyAsync(x => x.ResourcesReserved && x.LprCaptureId == capture.Id, ct)
            && !await context.Set<PendingEntryRequest>().Where(x => x.ResourcesReserved ||
                    x.Status != EntryRequestStatus.Issued && x.PaymentConfirmedAtUtc != null && x.BaseAmount > 0)
                .AnyAsync(VehicleNumberComparison.Exact<PendingEntryRequest>(x => x.VehicleNumber, plate), ct);
    }
}
