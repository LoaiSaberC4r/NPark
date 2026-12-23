using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.ParkingMembershipsManagement.Command.Update;

internal sealed class UpdateParkingMembershipCommandHandler(MembershipWrite write, MembershipAccess access)
    : ICommandHandler<UpdateParkingMembershipCommand>
{
    public async Task<Result> Handle(UpdateParkingMembershipCommand request, CancellationToken ct)
    {
        var actor = await access.ActorAsync("UpdateMemberships", ct);
        if (actor is null)
            return Result.Fail(MembershipAccess.Denied);

        await write.LockAsync("profiles", ct);
        await write.LockAsync($"member:{request.Id}", ct);
        var member = await write.Db.Set<ParkingMemberships>().Include(x => x.Attachments)
            .SingleOrDefaultAsync(x => x.Id == request.Id, ct);
        if (member is null)
            return Result.Fail(Error.NotFound("Membership.NotFound", ErrorMessage.Membership_NotFound));
        if (request.PricingSchemeId is Guid selected && selected != member.PricingSchemeId)
            return Result.Fail(Error.Conflict("Membership.PlanChangeRequiresRenewal",
                "Use renewal to change the subscription plan."));
        if (await write.CheckIdentityAsync(member, request.Phone, request.NationalId,
            request.VehicleNumber, request.CardNumber, ct) is { } error)
            return Result.Fail(error);

        member.UpdateName(request.Name);
        member.UpdatePhone(request.Phone);
        member.UpdateNationalId(request.NationalId);
        member.UpdateVehicleNumber(request.VehicleNumber);
        member.UpdateCardNumber(request.CardNumber);
        write.Detach(member, request.RemoveAttachmentIds ?? []);
        await write.UploadAsync(request.NewVehicleImages, ct);
        write.AttachUploaded(member);
        write.Audit("ParkingMembershipUpdated", actor, new { MembershipId = member.Id, member.PricingSchemeId, member.EndDate });
        return Result.Ok();
    }
}
