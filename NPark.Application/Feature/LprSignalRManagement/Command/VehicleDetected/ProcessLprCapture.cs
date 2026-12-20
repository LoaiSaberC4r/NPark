using System.Net;
using System.Security.Cryptography;
using System.Text;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NPark.Application.Abstraction;
using NPark.Application.Feature.Finance;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Application.Specifications;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Shared;

namespace NPark.Application.Feature.LprSignalRManagement.Command.VehicleDetected;

internal sealed record ProcessLprCapture(Guid GateId, int Parking, GateType Direction, LprVehicleDetectedCommand Input,
    Guid? Candidate = null) : ITransactionalCommand<CaptureOutcome>
{
    internal static readonly Error MappingDenied = Error.Security("Lpr.Forbidden", "Device mapping denied.");

    internal static async Task<ParkingGate?> ResolveGateAsync(DbContext db, string ip, CancellationToken ct)
    {
        if (!IPAddress.TryParse(ip, out _)) return null;
        var gates = await db.Set<ParkingGate>().AsNoTracking().Where(g => g.LprIp == ip).Take(2).ToListAsync(ct);
        return gates is [var gate] && gate.LprIp == ip && gate.Id != Guid.Empty &&
            gate.ParkingSystemConfigurationId > 0 && gate.GateType is GateType.Entrance or GateType.Exit
            ? gate : null;
    }

    internal IQueryable<Guid> MatchingTickets(DbContext db) => db.Set<Ticket>().AsNoTracking()
        .Where(VehicleNumberComparison.Exact<Ticket>(t => t.VehicleNumber, Input.VehicleNumber))
        .Where(t => t.EndDate == null && t.ParkingGate.ParkingSystemConfigurationId == Parking)
        .Select(t => t.Id).Take(2);
}

internal sealed record CaptureOutcome(LprCaptureReceipt Receipt, LprCapture? Capture, bool Entrance, bool Replay = false);

internal sealed class ProcessLprCaptureHandler(IDbContextProvider provider, IUnitOfWork unit,
    IOptions<LprExitOptions> options, IOptions<LprCaptureOptions> captures, ParkingBusinessClock clock,
    IParkingFinanceLock finance, IEntryLock locks, ILprReceiptLookup receipts, AuthorizeGateOperationHandler authorization)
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
        var gate = await ProcessLprCapture.ResolveGateAsync(Db, ip, ct);
        if (gate is null || gate.Id != command.GateId || gate.ParkingSystemConfigurationId != command.Parking ||
            gate.GateType != command.Direction)
            return Result<CaptureOutcome>.Fail(ProcessLprCapture.MappingDenied);

        var entrance = gate.GateType == GateType.Entrance;
        var receiptIdentity = $"gate:{gate.Id:N}";
        // Keep the vehicle, external request and ticket locks in that order.
        if (!entrance && !await locks.VehicleAsync(input.VehicleNumber, ct))
            return Result<CaptureOutcome>.Fail(Error.Conflict("Lpr.Busy", "Vehicle processing is busy."));
        if (input.ExternalCaptureId is Guid externalId)
        {
            var matches = await receipts.LockAndFindAsync(externalId, gate.Id, receiptIdentity, ct);
            if (matches.Count > 0)
            {
                if (matches is not [var prior] || prior.GateId != gate.Id ||
                    prior.ParkingId != command.Parking || prior.PlateHash != hash)
                    return Result<CaptureOutcome>.Fail(Error.Conflict("Lpr.CaptureConflict", "Capture identity already used."));
                prior.Replay(now);
                return Result<CaptureOutcome>.Ok(new(prior, null, entrance, true));
            }
        }

        var controller = AuthorizeGateOperationHandler.ParseController(gate.ControlIp);
        var capture = new LprCapture(gate.Id, controller, ip, input.VehicleNumber, now);
        var mode = entrance ? "Frontend" : options.Value.AutomationMode;
        var receipt = new LprCaptureReceipt(capture, receiptIdentity, input.ExternalCaptureId, hash, command.Parking, mode);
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
        // Only a matching external ID proves replay. An identical plate can be a new
        // reading immediately after payment, a controller release or a terminal outcome.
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
