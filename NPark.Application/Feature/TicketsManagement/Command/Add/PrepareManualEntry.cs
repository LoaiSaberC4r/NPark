using BuildingBlock.Application.Abstraction;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.FileNames;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.TicketsManagement.Command.Add;

internal sealed record PrepareManualEntry(Guid ClientRequestId, (Guid GateId, Guid UserId) Actor, string Fingerprint,
    DateTime StartedAtUtc, bool IsSubscriber, string? VehicleNumber, string? CardNumber, Guid? PricingSchemaId,
    IReadOnlyList<StagedEntryImage> Images, bool RequireExpectedAmount, decimal? ExpectedBasePrice) : ITransactionalCommand<Guid>;

internal sealed class PrepareManualEntryHandler(IUnitOfWork db, EntryPreparationService preparation,
    ParkingBusinessClock clock, SubscriberEligibilityService subscribers, Finance.IParkingFinanceLock finance) : ICommandHandler<PrepareManualEntry, Guid>
{
    public async Task<Result<Guid>> Handle(PrepareManualEntry request, CancellationToken ct)
    {
        if (!await preparation.LockAdmissionAsync(request.Actor.GateId, ct))
            return Result<Guid>.Fail(IAdmissionCapacity.Busy);
        if (!await preparation.LockVehicleAsync(request.VehicleNumber, ct))
            return Result<Guid>.Fail(EntryRequestReader.Error("EntryResourceReserved"));
        if (!request.IsSubscriber) await finance.GateAsync(request.Actor.GateId, ct);
        if (await db.FirstOrDefaultWithSpecAsync(new Matching<PendingEntryRequest>(x => x.ClientRequestId == request.ClientRequestId), ct)
            is { } replay)
            return EntryRequestReader.IsReplay(replay, request.Actor, request.Fingerprint) ? Result<Guid>.Ok(replay.Id) :
                Result<Guid>.Fail(EntryRequestReader.Error("EntryClientRequestConflict"));

        var (gateId, userId) = request.Actor;
        var mapping = await AuthorizeGateOperationHandler.ResolveGateAsync(db, gateId, null, ct);
        if (mapping is not { Gate.GateType: GateType.Entrance } ||
            !await db.AnyWithSpecAsync(new Matching<User>(x => x.Id == userId &&
                (x.RoleId == SystemRoles.EntranceCashierRoleId || x.RoleId == SystemRoles.AdminRoleId)), ct))
            return Result<Guid>.Fail(EntryRequestReader.Error("EntryNotAuthorized"));
        var (gate, controller) = mapping.Value;
        var requirements = ValidateGate(gate, request.VehicleNumber, request.Images.Any(x => x.IsScanner));
        if (requirements is { } error)
            return Result<Guid>.Fail(error);
        var configuration = await db.Repository<ParkingSystemConfiguration>().GetByIdAsync(gate.ParkingSystemConfigurationId, ct);
        if (configuration is null)
            return Result<Guid>.Fail(new Error("Configuration.NotFound", ErrorMessage.Configuration_NotFound, ErrorType.NotFound));

        ParkingMemberships? subscriber = null;
        PricingScheme? scheme = null;
        if (request.IsSubscriber)
        {
            var eligibility = await subscribers.EvaluateAsync(request.CardNumber, request.VehicleNumber, clock.LocalNow, ct);
            if (eligibility.IsFailure)
                return Result<Guid>.Fail(eligibility.Errors);
            subscriber = eligibility.Value;
            if (string.IsNullOrWhiteSpace(request.VehicleNumber) && !await preparation.LockVehicleAsync(subscriber.VehicleNumber, ct))
                return Result<Guid>.Fail(EntryRequestReader.Error("EntryResourceReserved"));
        }
        else if (configuration.PriceType == PriceType.Enter)
        {
            if (request.PricingSchemaId is null || request.PricingSchemaId == Guid.Empty)
                return Result<Guid>.Fail(new Error("Configuration.PricingSchema.Missing", ErrorMessage.PricingSchemeId, ErrorType.Validation));
            scheme = await db.Repository<PricingScheme>().GetByIdAsync(request.PricingSchemaId.Value, ct);
            if (scheme is null)
                return Result<Guid>.Fail(new Error("PricingSchema.NotFound", ErrorMessage.PricingSchema_NotFound, ErrorType.NotFound));
            if (scheme.Type != PricingSchemeType.Entrance)
                return Result<Guid>.Fail(new Error("EnterPriceSchema.InvalidForEnterTicket", ErrorMessage.EnterPriceSchema_InvalidForEnterTicket,
                    ErrorType.Validation));
        }

        if (request.RequireExpectedAmount && scheme != null && request.ExpectedBasePrice == null)
            return Result<Guid>.Fail(Error.Validation("BaseQuoteRequired", "Provide the confirmed entrance amount."));
        if (request.ExpectedBasePrice is decimal expected && expected != (scheme?.Salary ?? 0m))
            return Result<Guid>.Fail(Error.Conflict("BaseQuoteChanged", "Review the current entrance amount."));

        var id = await preparation.ReserveTicketIdentityAsync(ct);
        var entry = new PendingEntryRequest(id, gateId, userId, controller, configuration.PriceType, scheme?.Salary ?? 0m, scheme?.Id,
            clock.ToBusinessTime(request.StartedAtUtc), clock.UtcNow, request.ClientRequestId, request.Fingerprint,
            request.VehicleNumber, null, subscriber);
        var authorization = await preparation.StartAttemptAsync(entry, gate, controller, ct);
        if (authorization.IsFailure)
            return Result<Guid>.Fail(authorization.Errors);

        await db.Repository<PendingEntryRequest>().AddAsync(entry, ct);
        foreach (var image in request.Images)
            await db.Repository<PendingEntryAttachment>().AddAsync(new(Guid.NewGuid(), entry.Id, image.Path, image.IsScanner), ct);
        return Result<Guid>.Ok(entry.Id);
    }

    internal static Error? ValidateGate(ParkingGate gate, string? vehicleNumber, bool hasScannerPhoto)
    {
        if (gate.HasLpr && string.IsNullOrWhiteSpace(vehicleNumber))
            return new Error("VehicleNumber.RequiredForLPR", ErrorMessage.VehicleNumberRequired, ErrorType.Validation);
        if (gate.HasScanner == true && !hasScannerPhoto)
            return new Error("ScannerPhoto.RequiredForScannerGate", ErrorMessage.ScannerPhotoRequired, ErrorType.Validation);
        return null;
    }
}
