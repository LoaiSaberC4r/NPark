using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using MediatR;
using Microsoft.Extensions.Options;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.TicketsManagement.Command.Add;

public sealed record GetEntryRequestByClientId(Guid ClientRequestId) : IQuery<AddTicketCommandResponse>;
public sealed record GetEntryRequest(Guid EntryRequestId) : IQuery<AddTicketCommandResponse>;
public sealed record RetryEntryRequest(Guid EntryRequestId, Guid AttemptRequestId) : ICommand<AddTicketCommandResponse>;

internal sealed class EntryRequestActionsHandler(EntryRequestReader entries, IUnitOfWork db, ISender sender)
    : IQueryHandler<GetEntryRequestByClientId, AddTicketCommandResponse>,
      IQueryHandler<GetEntryRequest, AddTicketCommandResponse>, ICommandHandler<RetryEntryRequest, AddTicketCommandResponse>
{
    public Task<Result<AddTicketCommandResponse>> Handle(GetEntryRequestByClientId request, CancellationToken ct)
    {
        if (entries.Actor() is not { } actor) return Task.FromResult(InvalidActor());
        if (request.ClientRequestId == Guid.Empty)
            return Task.FromResult(Result<AddTicketCommandResponse>.Fail(
                EntryRequestReader.Error("EntryClientRequestIdRequired", ErrorType.Validation)));
        return entries.ReadAsync(request.ClientRequestId, actor, ct, byClientId: true);
    }

    public Task<Result<AddTicketCommandResponse>> Handle(GetEntryRequest request, CancellationToken ct) =>
        entries.Actor() is { } actor ? entries.ReadAsync(request.EntryRequestId, actor, ct) : Task.FromResult(InvalidActor());

    public async Task<Result<AddTicketCommandResponse>> Handle(RetryEntryRequest request, CancellationToken ct)
    {
        if (entries.Actor() is not { } actor)
            return InvalidActor();
        if (request.AttemptRequestId == Guid.Empty)
            return Result<AddTicketCommandResponse>.Fail(EntryRequestReader.Error("EntryAttemptRequestIdRequired", ErrorType.Validation));

        var result = await sender.Send(new StartFreshEntryAttempt(request.EntryRequestId, request.AttemptRequestId, actor), ct);
        if (result.IsFailure && !await db.AnyWithSpecAsync(new Matching<GateOperation>(x => x.EntryRequestId == request.EntryRequestId &&
            x.EntryAttemptKey == request.AttemptRequestId), ct))
            return Result<AddTicketCommandResponse>.Fail(result.Errors);
        return await entries.ReadAsync(request.EntryRequestId, actor, ct);
    }

    private static Result<AddTicketCommandResponse> InvalidActor() =>
        Result<AddTicketCommandResponse>.Fail(EntryRequestReader.Error("EntryActorRequired", ErrorType.Security));
}

internal sealed record StartFreshEntryAttempt(Guid EntryId, Guid Key, (Guid GateId, Guid UserId) Actor)
    : ITransactionalCommand;

internal sealed class StartFreshEntryAttemptHandler(IUnitOfWork db, EntryPreparationService preparation,
    SubscriberEligibilityService subscribers, ParkingBusinessClock clock, IOptions<AutomaticVisitorEntryOptions> visitorOptions,
    IOptions<LprCaptureOptions> lprOptions) : ICommandHandler<StartFreshEntryAttempt>
{
    public async Task<Result> Handle(StartFreshEntryAttempt request, CancellationToken ct)
    {
        if (!await preparation.LockAdmissionAsync(request.Actor.GateId, ct))
            return Result.Fail(IAdmissionCapacity.Busy);
        var entry = await db.Repository<PendingEntryRequest>().GetByIdAsync(request.EntryId, ct);
        if (entry is null || entry.GateId != request.Actor.GateId || entry.UserId != request.Actor.UserId && entry.HardwareEventId is null)
            return Result.Fail(EntryRequestReader.Error("EntryRequestNotFound", ErrorType.NotFound));

        if (entry.Status is EntryRequestStatus.Issued or EntryRequestStatus.Acknowledged ||
            await db.AnyWithSpecAsync(new Matching<GateOperation>(x => x.EntryRequestId == entry.Id && x.EntryAttemptKey == request.Key), ct))
            return Result.Ok();
        if (entry.Status != EntryRequestStatus.AttemptFailed)
            return Result.Fail(EntryRequestReader.Error("EntryAttemptInProgress"));

        if (!await preparation.LockVehicleAsync(entry.VehicleNumber, ct))
            return Result.Fail(EntryRequestReader.Error("EntryResourceReserved"));

        var mapping = await AuthorizeGateOperationHandler.ResolveGateAsync(db, entry.GateId, (ushort)entry.ControllerId, ct);
        if (mapping is not { Gate.GateType: GateType.Entrance })
            return Result.Fail(EntryRequestReader.Error("EntryControllerChanged"));
        var (gate, controller) = mapping.Value;

        ParkingHardwareEvent? hardware = null;
        if (entry.HardwareEventId is Guid eventId)
        {
            var configuration = await db.Repository<ParkingSystemConfiguration>().GetByIdAsync(gate.ParkingSystemConfigurationId, ct);
            hardware = await db.Repository<ParkingHardwareEvent>().GetByIdAsync(eventId, ct);
            if (!visitorOptions.Value.Supports(controller) || visitorOptions.Value.SystemUserId != entry.UserId ||
                !await db.AnyWithSpecAsync(new Matching<User>(x => x.Id == entry.UserId), ct) ||
                gate.HasScanner == true || configuration?.PriceType != PriceType.Exit ||
                hardware?.ProcessingStatus != ParkingEventProcessingStatus.Failed || hardware.GateOperationId != entry.CurrentOperationId ||
                hardware.GateId != gate.Id || hardware.CardNumber != entry.CardNumber)
                return Result.Fail(EntryRequestReader.Error("EntryNotAuthorized"));
            if (entry.LprCaptureId is Guid captureId)
            {
                var capture = await db.Repository<LprCapture>().GetByIdAsync(captureId, ct);
                if (!gate.HasLpr || !lprOptions.Value.Enabled || capture is null || capture.TicketId.HasValue ||
                    capture.CapturedAtUtc < clock.UtcNow.AddDays(-lprOptions.Value.RetentionDays))
                    return Result.Fail(EntryRequestReader.Error("EntryCaptureUnavailable"));
            }
        }
        else
        {
            var scanner = !gate.HasScanner.GetValueOrDefault() || await db.AnyWithSpecAsync(new Matching<PendingEntryAttachment>(x =>
                x.EntryRequestId == entry.Id && x.IsScannerPhoto), ct);
            if (PrepareManualEntryHandler.ValidateGate(gate, entry.VehicleNumber, scanner) is { } error)
                return Result.Fail(error);
        }

        if (entry.SubscriberId.HasValue)
        {
            var eligibility = await subscribers.EvaluateAsync(entry.CardNumber, entry.VehicleNumber, clock.LocalNow, ct);
            if (eligibility.IsFailure)
                return Result.Fail(eligibility.Errors);
            if (eligibility.Value.Id != entry.SubscriberId || eligibility.Value.NationalId != entry.SubscriberNationalId)
                return Result.Fail(EntryRequestReader.Error("EntrySubscriberIdentityMismatch"));
        }

        var authorization = await preparation.StartAttemptAsync(entry, gate, controller, ct, request.Key);
        if (authorization.IsFailure)
            return Result.Fail(authorization.Errors);
        hardware?.RecordGateOperation(authorization.Value.Id);
        return Result.Ok();
    }
}
