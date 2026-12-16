using System.Security.Cryptography;
using System.Text;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NPark.Application.Feature.Finance;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Application.Specifications;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Shared;

namespace NPark.Application.Feature.LprSignalRManagement.Command.VehicleDetected;

internal sealed record ProcessLprCapture(string Device, Guid GateId, int Parking, LprVehicleDetectedCommand Input,
    Guid? Candidate = null) : ITransactionalCommand<CaptureOutcome>
{
    internal IQueryable<Guid> MatchingTickets(DbContext db) => db.Set<Ticket>().AsNoTracking()
        .Where(VehicleNumberComparison.Exact<Ticket>(t => t.VehicleNumber, Input.VehicleNumber))
        .Where(t => t.EndDate == null && t.ParkingGate.ParkingSystemConfigurationId == Parking)
        .Select(t => t.Id).Take(2);
}

internal sealed record CaptureOutcome(LprCaptureReceipt Receipt, LprCapture? Capture, bool Entrance, bool Replay = false);

internal sealed class ProcessLprCaptureHandler(IDbContextProvider provider, IUnitOfWork unit,
    IOptions<LprExitOptions> options, IOptions<LprCaptureOptions> captures, ParkingBusinessClock clock,
    IParkingFinanceLock finance, IEntryLock locks, AuthorizeGateOperationHandler authorization)
    : ICommandHandler<ProcessLprCapture, CaptureOutcome>
{
    private DbContext Db => provider.Context;

    public async Task<Result<CaptureOutcome>> Handle(ProcessLprCapture command, CancellationToken ct)
    {
        var input = command.Input;
        var now = clock.UtcNow;
        var key = VehicleNumberNormalizer.NormalizeForComparison(input.VehicleNumber);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(key)));
        var ip = input.LprIp.Trim();
        var gates = await Db.Set<ParkingGate>().AsNoTracking().Where(g => g.LprIp == ip).Take(2).ToListAsync(ct);
        if (gates is not [var gate] || gate.Id != command.GateId || gate.LprIp != ip ||
            gate.ParkingSystemConfigurationId != command.Parking || gate.GateType is not (GateType.Entrance or GateType.Exit))
            return Result<CaptureOutcome>.Fail(Error.Security("Lpr.Forbidden", "Device mapping denied."));

        var entrance = gate.GateType == GateType.Entrance;
        // Take the episode lock before any serializable receipt lookup. An external-ID
        // range lock held while waiting for the vehicle could otherwise block the winner's insert.
        if (!entrance && !await locks.VehicleAsync(input.VehicleNumber, ct))
            return Result<CaptureOutcome>.Fail(Error.Conflict("Lpr.Busy", "Vehicle processing is busy."));
        if (input.ExternalCaptureId is Guid externalId)
        {
            await finance.RequestAsync(externalId, ct);
            var prior = await Db.Set<LprCaptureReceipt>().SingleOrDefaultAsync(x =>
                x.DeviceId == command.Device && x.ExternalId == externalId, ct);
            if (prior != null)
            {
                if (prior.GateId != gate.Id || prior.ParkingId != command.Parking || prior.PlateHash != hash)
                    return Result<CaptureOutcome>.Fail(Error.Conflict("Lpr.CaptureConflict", "Capture identity already used."));
                prior.Replay(now);
                return Result<CaptureOutcome>.Ok(new(prior, null, entrance, true));
            }
        }

        var controller = AuthorizeGateOperationHandler.ParseController(gate.ControlIp);
        var capture = new LprCapture(gate.Id, controller, ip, input.VehicleNumber, now);
        var mode = entrance ? "Frontend" : options.Value.AutomationMode;
        var receipt = new LprCaptureReceipt(capture, command.Device, input.ExternalCaptureId, hash, command.Parking, mode);
        var persist = captures.Value.Enabled || !entrance && options.Value.Backend;
        if (persist) Db.Add(capture);
        Db.Add(receipt);
        var outcome = Result<CaptureOutcome>.Ok(new(receipt, persist ? capture : null, entrance));
        if (entrance) return outcome;

        if (options.Value.Backend && (!controller.HasValue ||
            await AuthorizeGateOperationHandler.ResolveGateAsync(unit, gate.Id, controller, ct)
                is not { Gate.GateType: GateType.Exit }))
        {
            receipt.Record("Rejected", null, "InvalidExitGate");
            return outcome;
        }

        // Plate-only lookup, even when a plate also happens to be a valid QR or card.
        // Payments and archive acquire this lock before reading the ticket. Do the same here
        // to avoid waiting for their lock while holding serializable read locks on Tickets.
        if (options.Value.Backend && command.Candidate is Guid candidate)
            await finance.TicketAsync(candidate, ct);
        var ids = await command.MatchingTickets(Db).ToListAsync(ct);
        Guid? ticket = ids.Count == 1 ? ids[0] : null;
        var cutoff = now.AddSeconds(-options.Value.DuplicateCaptureWindowSeconds);
        var recent = await Db.Set<LprCaptureReceipt>().AsNoTracking().Where(r => r.DeviceId == command.Device &&
                r.GateId == gate.Id && r.ParkingId == command.Parking && r.Mode == mode && r.PlateHash == hash &&
                r.TicketId == ticket && r.Disposition != "Rejected" && r.DuplicateOf == null && r.ReceivedAtUtc >= cutoff)
            .OrderByDescending(r => r.ReceivedAtUtc).FirstOrDefaultAsync(ct);
        if (recent != null)
        {
            receipt.Record("DuplicateSuppressed", ticket, recent.ReasonCode, recent.OperationId, recent.CaptureId);
            return outcome;
        }
        if (!options.Value.Backend)
        {
            receipt.Record("FrontendAccepted", ticket);
            return outcome;
        }
        if (ticket is not Guid ticketId)
        {
            receipt.Record("NotEligible", null, ids.Count == 0 ? "TicketNotFound" : "AmbiguousTicket");
            return outcome;
        }

        if (ticketId != command.Candidate)
            return Result<CaptureOutcome>.Fail(Error.Conflict("Lpr.Busy", "The active ticket changed during capture."));
        // Never initiate an automatic second attempt for the same ticket. A person can
        // explicitly authorize a fresh request. A subsequent ticket has a different ID.
        var existing = await Db.Set<GateOperation>().AsNoTracking()
            .Where(o => o.Type == GateOperationType.Exit && o.TicketIdSnapshot == ticketId)
            .OrderByDescending(o => o.CommandId).FirstOrDefaultAsync(ct);
        if (existing != null)
        {
            var failed = existing.Status is GateOperationStatus.Failed or GateOperationStatus.TimedOut or GateOperationStatus.Unknown;
            var local = existing.GateId == gate.Id;
            receipt.Record(failed ? "DuplicateSuppressed" : local ? "OperationReused" : "NotEligible", ticket,
                failed ? "GateFreshRequestRequired" : local ? null : "GateOperationPending",
                local ? existing.Id : null, local && existing.Source == "Lpr" ? existing.Id : null);
            return outcome;
        }

        // Run the same final reservation and eligibility checks inside this serializable
        // transaction. Business denials are durable capture outcomes, never nested rollbacks.
        var result = await authorization.Handle(new AuthorizeGateOperation(capture.Id, ticketId, gate.Id,
            controller, null, GateOperationType.Exit, true, LprExit: true), ct);
        if (result.IsFailure)
            receipt.Record("NotEligible", ticketId, result.Errors.First().Code);
        else
            receipt.Record(result.Value.Created ? "BackendAccepted" : "OperationReused", ticketId,
                operationId: result.Value.OperationId);
        return outcome;
    }
}
