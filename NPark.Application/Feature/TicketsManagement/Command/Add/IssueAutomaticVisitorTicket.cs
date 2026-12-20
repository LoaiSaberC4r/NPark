using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using BuildingBlock.Domain.Specification;
using Microsoft.Extensions.Options;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.TicketsManagement.Command.Add;

public sealed record IssueAutomaticVisitorTicket(Guid EventRecordId) : ITransactionalCommand<AutomaticVisitorTicketResult>;
public sealed record AutomaticVisitorTicketResult(Guid? EntryRequestId = null, string? ReasonCode = null);

internal sealed class IssueAutomaticVisitorTicketHandler(IUnitOfWork db, EntryPreparationService preparation,
    ParkingBusinessClock clock, IOptions<AutomaticVisitorEntryOptions> entryOptions, IOptions<LprCaptureOptions> lprOptions)
    : ICommandHandler<IssueAutomaticVisitorTicket, AutomaticVisitorTicketResult>
{
    public async Task<Result<AutomaticVisitorTicketResult>> Handle(IssueAutomaticVisitorTicket request, CancellationToken ct)
    {
        var hardware = await db.Repository<ParkingHardwareEvent>().GetByIdAsync(request.EventRecordId, ct);
        if (hardware is null || hardware.ProcessingStatus != ParkingEventProcessingStatus.Received ||
            hardware.StorageAckSentAtUtc is null || !entryOptions.Value.Enabled)
            return Result<AutomaticVisitorTicketResult>.Ok(new());

        var now = clock.UtcNow;
        Result<AutomaticVisitorTicketResult> Finish(ParkingEventProcessingStatus status, string reason)
        {
            hardware.Finish(status, reason, now);
            return Result<AutomaticVisitorTicketResult>.Ok(new(ReasonCode: reason));
        }

        if (hardware.Schema != 1 || hardware.Lane != 1 || hardware.Outcome != 1)
            return Finish(ParkingEventProcessingStatus.Ignored, "ParkingEventNotVisitorPickup");
        if (hardware.CardNumber is not { Length: 8 } card)
            return Finish(ParkingEventProcessingStatus.Rejected, "ParkingEventCardUidRequired");
        if (!entryOptions.Value.Supports(hardware.ControllerId))
            return Finish(ParkingEventProcessingStatus.Rejected, "UnsupportedVisitorController");

        var mapping = await AuthorizeGateOperationHandler.ResolveGateAsync(db, null, (ushort)hardware.ControllerId, ct);
        if (mapping is not { Gate.GateType: GateType.Entrance })
            return Finish(ParkingEventProcessingStatus.Rejected, "EntranceControllerNotMapped");

        var gate = mapping.Value.Gate;
        if (!await preparation.LockAdmissionAsync(gate.Id, ct))
            return Result<AutomaticVisitorTicketResult>.Fail(IAdmissionCapacity.Busy);
        hardware.ResolveGate(gate.Id);
        if (gate.HasScanner == true)
            return Finish(ParkingEventProcessingStatus.Rejected, "ScannerPhotoRequired");

        var configuration = await db.Repository<ParkingSystemConfiguration>().GetByIdAsync(gate.ParkingSystemConfigurationId, ct);
        if (configuration?.PriceType != PriceType.Exit)
            return Finish(ParkingEventProcessingStatus.Rejected, "AutomaticVisitorEntryRequiresExitPricing");

        if (entryOptions.Value.SystemUserId is not Guid userId ||
            !await db.AnyWithSpecAsync(new Matching<User>(x => x.Id == userId), ct))
            return Finish(ParkingEventProcessingStatus.Rejected, "AutomaticVisitorSystemActorUnavailable");

        if (await db.AnyWithSpecAsync(new Matching<Ticket>(x => x.EndDate == null && x.CardNumber == card), ct))
            return Finish(ParkingEventProcessingStatus.Rejected, "VisitorCardAlreadyInUse");

        LprCapture? capture = null;
        var lpr = lprOptions.Value;
        if (gate.HasLpr && lpr.Enabled)
        {
            var cutoff = now.AddDays(-lpr.RetentionDays);
            if (lpr.MaxMatchingAgeSeconds is int age)
            {
                var maxAgeCutoff = hardware.ReceivedAtUtc.AddSeconds(-age);
                if (maxAgeCutoff > cutoff)
                    cutoff = maxAgeCutoff;
            }
            var latest = await db.FirstOrDefaultWithSpecAsync(new LatestCapture(gate.Id, hardware.ControllerId,
                hardware.ReceivedAtUtc, cutoff), ct);
            if (latest?.TicketId is null)
                capture = latest;
        }

        if (!await preparation.LockVehicleAsync(capture?.VehicleNumber, ct))
            return Finish(ParkingEventProcessingStatus.Failed, "EntryResourceReserved");
        var ticketId = await preparation.ReserveTicketIdentityAsync(ct);
        var entry = new PendingEntryRequest(ticketId, gate.Id, userId, mapping.Value.Controller, PriceType.Exit, 0m,
            null, clock.ToBusinessTime(hardware.ReceivedAtUtc), now, null, null,
            capture?.VehicleNumber.Trim(), card, null, hardware.Id, capture?.Id);
        var authorization = await preparation.StartAttemptAsync(entry, gate, mapping.Value.Controller, ct);
        if (authorization.IsFailure)
            return Finish(ParkingEventProcessingStatus.Failed, authorization.Errors.First().Code);

        await db.Repository<PendingEntryRequest>().AddAsync(entry, ct);
        hardware.RecordGateOperation(authorization.Value.Id);
        return Result<AutomaticVisitorTicketResult>.Ok(new(entry.Id));
    }

    private sealed class LatestCapture : Specification<LprCapture>
    {
        public LatestCapture(Guid gateId, int controllerId, DateTime receipt, DateTime cutoff)
        {
            AddCriteria(x => x.ControllerId == controllerId && x.GateId == gateId &&
                x.CapturedAtUtc >= cutoff && x.CapturedAtUtc <= receipt);
            AddOrderByDescending(x => x.CapturedAtUtc);
            AddOrderByDescending(x => x.Id);
        }
    }
}
