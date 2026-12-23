using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using LinqKit;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Specifications;
using NPark.Domain.Entities;
using NPark.Domain.Resource;
using NPark.Domain.Shared;

namespace NPark.Application.Services;

public sealed class SubscriberEligibilityService(IUnitOfWork db)
{
    public async Task<Result<ParkingMemberships>> EvaluateAsync(
        string? cardNumber, string? vehicleNumber, DateTime businessTime, CancellationToken ct)
    {
        var card = ParkingMemberships.NormalizeCard(cardNumber);
        var vehicle = VehicleNumberNormalizer.NormalizeForComparison(vehicleNumber);
        var matchesIdentity = VehicleNumberComparison.Exact<ParkingMemberships>(x => x.VehicleNumber, vehicleNumber)
            .Or(x => card != null && x.CardNumber != null && x.CardNumber == card);
        var matches = await db.ListWithSpecAsync(new Matching<ParkingMemberships>(matchesIdentity, 2), ct);
        if (matches.Count > 1)
            return Result<ParkingMemberships>.Fail(new Error("EntrySubscriberIdentityMismatch",
                WorkflowMessages.Get("EntrySubscriberIdentityMismatch"), ErrorType.Conflict));
        var subscriber = matches.SingleOrDefault();
        if (subscriber is null)
            return Result<ParkingMemberships>.Fail(
                new Error("Subscriber.Card.NotFound", "المشترك غير موجود ", ErrorType.NotFound));
        // A vehicle-only match can hide a wrong card. Let SQL compare using the UID index collation.
        if ((card != null && vehicle.Length != 0 && !await db.AnyWithSpecAsync(
                new Matching<ParkingMemberships>(x => x.Id == subscriber.Id && x.CardNumber == card), ct)) ||
            (vehicle.Length != 0 && vehicle != VehicleNumberNormalizer.NormalizeForComparison(subscriber.VehicleNumber)))
            return Result<ParkingMemberships>.Fail(new Error("EntrySubscriberIdentityMismatch",
                WorkflowMessages.Get("EntrySubscriberIdentityMismatch"), ErrorType.Conflict));

        if (businessTime < subscriber.CreatedAt || businessTime >= subscriber.EndDate)
            return Result<ParkingMemberships>.Fail(
                new Error("Subscriber.Card.InvalidDate", ErrorMessage.Subscriber_Card_InvalidDate, ErrorType.Validation));

        if (await db.AnyWithSpecAsync(new GetActiveSubscriberTicketSpec(
            subscriber.CardNumber, subscriber.NationalId, subscriber.VehicleNumber), ct))
            return Result<ParkingMemberships>.Fail(
                new Error("Subscriber.AlreadyInsidePark", ErrorMessage.Subscriber_AlreadyInsidePark, ErrorType.Conflict));

        return Result<ParkingMemberships>.Ok(subscriber);
    }

    public async Task<bool> CanLockForVehicleAsync(string vehicleNumber, DateTime businessTime, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(vehicleNumber))
            return false;

        var matchesVehicle = VehicleNumberComparison.Exact<ParkingMemberships>(x => x.VehicleNumber, vehicleNumber);
        var memberships = await db.ListWithSpecAsync(new Matching<ParkingMemberships>(matchesVehicle, 2), ct);
        if (memberships.Count != 1)
            return false;

        var membership = memberships[0];
        return businessTime >= membership.CreatedAt && businessTime < membership.EndDate &&
            !await db.AnyWithSpecAsync(new GetActiveSubscriberTicketSpec(
                membership.CardNumber, membership.NationalId, membership.VehicleNumber), ct);
    }
}
