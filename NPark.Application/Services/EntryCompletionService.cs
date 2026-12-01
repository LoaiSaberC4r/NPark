using BuildingBlock.Application.Repositories;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Services;

public sealed class EntryCompletionService(IUnitOfWork db)
{
    internal async Task RecordOutcomeAsync(GateOperation operation, DateTime now, CancellationToken ct)
    {
        if (operation.EntryRequestId is not Guid id || operation.Status is not
            (GateOperationStatus.Acknowledged or GateOperationStatus.Failed or GateOperationStatus.TimedOut or GateOperationStatus.Unknown))
            return;
        var entry = await FindAsync(id, ct);
        entry.RecordAttemptOutcome(operation);
        if (entry.Status == EntryRequestStatus.AttemptFailed && entry.HardwareEventId is Guid eventId)
        {
            var hardware = await FindHardwareAsync(eventId, operation.Id, ct);
            hardware.Finish(ParkingEventProcessingStatus.Failed, operation.ErrorCode, now);
        }
    }

    internal async Task<TicketAddedNotification> IssueAsync(GateOperation operation, DateTime now, CancellationToken ct)
    {
        var entry = await FindAsync(operation.EntryRequestId!.Value, ct);
        var ticket = entry.Issue(operation, now);
        var files = await db.ListWithSpecAsync(new Matching<PendingEntryAttachment>(x => x.EntryRequestId == entry.Id), ct);
        foreach (var file in files)
            ticket.AddAttachment(file.Path);

        if (entry.LprCaptureId is Guid captureId)
        {
            var capture = await db.Repository<LprCapture>().GetByIdAsync(captureId, ct);
            if (capture is null || capture.GateId != entry.GateId || capture.ControllerId != entry.ControllerId)
                throw new InvalidOperationException("The reserved LPR capture is missing or belongs to a different gate.");
            capture.Claim(ticket.Id, now);
        }
        if (entry.HardwareEventId is Guid eventId)
        {
            var hardware = await FindHardwareAsync(eventId, operation.Id, ct);
            hardware.RecordTicket(ticket.Id, entry.LprCaptureId);
            hardware.Finish(ParkingEventProcessingStatus.Completed, null, now);
        }

        await db.Repository<Ticket>().AddAsync(ticket, ct);
        var gate = await db.Repository<ParkingGate>().GetByIdAsync(entry.GateId, ct)
            ?? throw new InvalidOperationException("The authorized entrance gate is missing.");
        return TicketIssuanceService.TicketAdded(ticket, gate, entry.HardwareEventId.HasValue, entry.Id);
    }

    private async Task<PendingEntryRequest> FindAsync(Guid id, CancellationToken ct) =>
        await db.Repository<PendingEntryRequest>().GetByIdAsync(id, ct) ??
        throw new InvalidOperationException("The authorized entry request is missing.");

    private async Task<ParkingHardwareEvent> FindHardwareAsync(Guid id, Guid operationId, CancellationToken ct)
    {
        var hardware = await db.Repository<ParkingHardwareEvent>().GetByIdAsync(id, ct);
        if (hardware?.GateOperationId != operationId || hardware.ProcessingStatus != ParkingEventProcessingStatus.GateOperationCreated)
            throw new InvalidOperationException("The hardware event does not belong to the current entry attempt.");
        return hardware;
    }
}
