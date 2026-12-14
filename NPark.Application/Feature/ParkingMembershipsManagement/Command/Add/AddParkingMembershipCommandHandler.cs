using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;

namespace NPark.Application.Feature.ParkingMembershipsManagement.Command.Add;

internal sealed class AddParkingMembershipCommandHandler(MembershipLifecycle lifecycle)
    : ICommandHandler<AddParkingMembershipCommand, MembershipReceipt>
{
    public Task<Result<MembershipReceipt>> Handle(AddParkingMembershipCommand request, CancellationToken ct) =>
        lifecycle.ApplyAsync(new RenewalRequest(request.RequestId, request.PricingSchemeId, request.ExpectedAmount,
            request.ExpectedDurationType, request.ExpectedDurationValue, request.PaymentConfirmed, null),
            null, request, ct);
}
