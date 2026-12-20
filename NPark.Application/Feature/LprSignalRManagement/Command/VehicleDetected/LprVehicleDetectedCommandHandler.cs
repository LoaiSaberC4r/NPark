using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NPark.Application.Abstraction;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Shared;

namespace NPark.Application.Feature.LprSignalRManagement.Command.VehicleDetected;

internal sealed class LprVehicleDetectedCommandHandler(ISender sender,
    IDbContextProvider provider, ILprSignalRNotifier notifier, IOptions<SubscriberButtonLockOptions> locks,
    GateOperationService operations, IOptions<LprExitOptions> mode, ILogger<LprVehicleDetectedCommandHandler> logger)
    : ICommandHandler<LprVehicleDetectedCommand, LprVehicleDetectedCommandResponse>
{
    public async Task<Result<LprVehicleDetectedCommandResponse>> Handle(
        LprVehicleDetectedCommand request, CancellationToken ct)
    {
        var gate = await ProcessLprCapture.ResolveGateAsync(provider.Context, request.LprIp.Trim(), ct);
        if (gate is null)
            return Result<LprVehicleDetectedCommandResponse>.Fail(ProcessLprCapture.MappingDenied);

        var gateId = gate.Id;
        var command = new ProcessLprCapture(gateId, gate.ParkingSystemConfigurationId, gate.GateType, request);
        // Discover the ticket lock key only. The transaction rechecks the mapping and sole active match.
        if (mode.Value.Backend && gate.GateType == GateType.Exit &&
            await command.MatchingTickets(provider.Context).ToListAsync(ct) is [var candidate])
            command = command with { Candidate = candidate };

        var processed = await sender.Send(command, ct);
        if (processed.IsFailure)
            return Result<LprVehicleDetectedCommandResponse>.Fail(processed.Errors);

        // No side effects or notifications until the transaction (including commit verification) succeeds.
        var (receipt, capture, entrance, replay) = processed.Value;
        if (!replay && entrance && capture?.ControllerId is int id && locks.Value.Supports(id))
            await TryLockAsync(capture, (ushort)id, ct);

        var operation = receipt.OperationId is Guid opId
            ? await provider.Context.Set<GateOperation>().AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == opId && x.GateId == gateId, ct)
            : null;
        var response = new LprVehicleDetectedCommandResponse
        {
            GateId = gateId, VehicleNumber = VehicleNumberNormalizer.NormalizeForDisplay(request.VehicleNumber),
            VehicleNumberKey = VehicleNumberNormalizer.NormalizeForComparison(request.VehicleNumber),
            AutomationMode = receipt.Mode, CaptureId = receipt.CaptureId, TicketId = receipt.TicketId,
            Disposition = replay ? "DuplicateSuppressed" : receipt.Disposition,
            DuplicateOf = replay ? receipt.CaptureId : receipt.DuplicateOf, ReasonCode = receipt.ReasonCode,
            Operation = operation == null ? null : operations.ToResponse(operation)
        };
        logger.LogInformation("LPR {Disposition} DeviceId={DeviceId} CaptureId={CaptureId} GateId={GateId} " +
            "ControllerId={ControllerId} TicketId={TicketId} OperationId={OperationId} CommandId={CommandId} " +
            "Source={Source} Status={Status} Reason={Reason}", response.Disposition, receipt.DeviceId, receipt.CaptureId,
            gateId, receipt.ControllerId, receipt.TicketId, operation?.Id, operation?.CommandId, operation?.Source,
            operation?.Status, receipt.ReasonCode ?? operation?.ErrorCode);
        if (!replay && receipt.Disposition != "DuplicateSuppressed")
        {
            try { await notifier.NotifyVehicleDetectedAsync(response, ct); }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(e, "Post-commit LPR notification failed for capture {CaptureId}", receipt.CaptureId);
            }
        }
        return Result<LprVehicleDetectedCommandResponse>.Ok(response);
    }

    private async Task TryLockAsync(LprCapture capture, ushort controller, CancellationToken ct)
    {
        try
        {
            var result = await operations.AuthorizeSubscriberLockAsync(capture, controller, ct);
            if (result.IsFailure)
            {
                if (result.Errors.Any(error => error.Code != "SubscriberLockNotEligible"))
                    logger.LogWarning("Subscriber lock declined. GateId={GateId}, ControllerId={ControllerId}, " +
                        "LprCaptureId={LprCaptureId}, ReasonCodes={ReasonCodes}",
                        capture.GateId, controller, capture.Id, string.Join(",", result.Errors.Select(error => error.Code)));
                return;
            }

            var operation = await operations.WaitForSubscriberLockAsync(result.Value, ct);
            if (operation.Status != "Completed")
                logger.LogWarning("Subscriber lock did not complete. GateId={GateId}, ControllerId={ControllerId}, " +
                    "LprCaptureId={LprCaptureId}, GateOperationId={GateOperationId}, CommandId={CommandId}, Status={Status}, ReasonCode={ReasonCode}",
                    capture.GateId, controller, capture.Id, operation.OperationId, operation.CommandId, operation.Status, operation.ReasonCode);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(error, "Subscriber lock failed. GateId={GateId}, ControllerId={ControllerId}, LprCaptureId={LprCaptureId}",
                capture.GateId, controller, capture.Id);
        }
    }
}
