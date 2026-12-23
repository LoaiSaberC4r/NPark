using System.Globalization;
using System.Security.Cryptography;
using BuildingBlock.Application.Abstraction;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.ParkingMembershipsManagement.Command.Add;
using NPark.Application.Feature.PricingSchemaManagement;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;

namespace NPark.Application.Feature.ParkingMembershipsManagement;

public sealed record RenewalRequest(Guid RequestId, Guid PricingSchemeId, decimal? ExpectedAmount,
    DurationType? ExpectedDurationType, int? ExpectedDurationValue, bool PaymentConfirmed, DateTime? ExpectedEndDate);

public sealed record RenewParkingMembershipCommand(Guid MembershipId, RenewalRequest Request)
    : IMembershipCommand<MembershipReceipt>;

internal sealed class RenewParkingMembershipCommandHandler(MembershipLifecycle lifecycle)
    : ICommandHandler<RenewParkingMembershipCommand, MembershipReceipt>
{
    public Task<Result<MembershipReceipt>> Handle(RenewParkingMembershipCommand request, CancellationToken ct) =>
        lifecycle.ApplyAsync(request.Request, request.MembershipId, null, ct);
}

public sealed record MembershipReceipt(Guid MembershipId, Guid HistoryId, Guid? TransactionId, Guid RequestId,
    Guid PricingSchemeId, DateTime? PreviousEndDate, DateTime PeriodStartDate, DateTime NewEndDate, decimal Amount,
    bool PaymentConfirmed, string SettlementStatus)
{
    // Replay the original receipt, even after later renewals, price changes or supervisor handover.
    internal static MembershipReceipt From(MembershipHistory h) => new(h.MembershipId, h.Id, h.Payment?.Id,
        h.RequestId, h.PricingSchemeId, h.PreviousEndDate, h.PeriodStartDate, h.NewEndDate, h.PricingSchemePrice,
        h.Payment != null, h.Payment == null ? "NotApplicable" : "Unsettled");
}

internal sealed class MembershipLifecycle(MembershipWrite write, MembershipAccess access, ParkingBusinessClock clock)
{
    public async Task<Result<MembershipReceipt>> ApplyAsync(RenewalRequest request, Guid? membershipId,
        AddParkingMembershipCommand? creation, CancellationToken ct)
    {
        var actor = await access.ActorAsync(creation is null ? "RenewMemberships" : "CreateMemberships", ct);
        if (actor is null)
            return Result<MembershipReceipt>.Fail(MembershipAccess.Denied);

        var files = new List<(string Name, string Digest)>();
        foreach (var file in creation?.VehicleImage ?? [])
        {
            await using var content = file.OpenReadStream();
            files.Add((file.FileName, Convert.ToHexString(await SHA256.HashDataAsync(content, ct))));
        }
        string Fingerprint(string? card) => MembershipWrite.Hash(new
        {
            Action = creation is null ? "Renewal" : "Creation", actor.Id, actor.GateId, membershipId,
            request.PricingSchemeId, Amount = request.ExpectedAmount?.ToString("G29", CultureInfo.InvariantCulture),
            request.ExpectedDurationType, request.ExpectedDurationValue, request.PaymentConfirmed, request.ExpectedEndDate,
            creation?.Name, creation?.Phone, creation?.NationalId, CardNumber = card, creation?.VehicleNumber,
            Files = files.Select(x => new { x.Name, x.Digest })
        });

        var fingerprint = Fingerprint(ParkingMemberships.NormalizeCard(creation?.CardNumber));
        var db = write.Db;
        await write.RequestAsync(request.RequestId, ct);
        await write.LockAsync(creation is null ? $"member:{membershipId}" : "profiles", ct);
        var prior = await db.Set<MembershipHistory>().AsNoTracking().Include(x => x.Payment)
            .SingleOrDefaultAsync(x => x.RequestId == request.RequestId, ct);
        if (prior is not null)
            return prior.PerformedByUserId == actor.Id && (prior.Payment == null || prior.Payment.GateId == actor.GateId) &&
                (prior.Fingerprint == fingerprint || prior.Fingerprint == Fingerprint(creation?.CardNumber))
                ? Result<MembershipReceipt>.Ok(MembershipReceipt.From(prior))
                : Result<MembershipReceipt>.Fail(MembershipWrite.RequestConflict);

        var plan = await db.Set<PricingScheme>().SingleOrDefaultAsync(x => x.Id == request.PricingSchemeId, ct);
        if (plan is null)
            return Result<MembershipReceipt>.Fail(Error.NotFound("PricingScheme.NotFound", ErrorMessage.PricingSchema_NotFound));
        if (!plan.IsSubscriptionPlan())
            return Result<MembershipReceipt>.Fail(PricingSchemeRules.SubscriptionRequired());
        if (request.RequestId == Guid.Empty)
            return Result<MembershipReceipt>.Fail(Error.Validation("Membership.RequestIdRequired", "Provide a unique request ID."));
        if (plan.Salary > 0 && (!request.PaymentConfirmed || request.ExpectedAmount is null))
            return Result<MembershipReceipt>.Fail(Error.Validation("Membership.PaymentConfirmationRequired",
                "Confirm full payment and provide the expected amount."));
        if (request.ExpectedAmount is decimal amount && amount != plan.Salary)
            return Result<MembershipReceipt>.Fail(Error.Conflict("Membership.PriceMismatch", "Review the current price."));
        if (request.ExpectedDurationType is null || request.ExpectedDurationValue is null)
            return Result<MembershipReceipt>.Fail(Error.Validation("Membership.DurationRequired", "Provide the selected duration."));
        if (request.ExpectedDurationType != plan.DurationType || request.ExpectedDurationValue != MembershipHistory.Duration(plan))
            return Result<MembershipReceipt>.Fail(Error.Conflict("Membership.DurationMismatch", "Review the current duration."));

        // Stage media before locking the drawer. Check live ticket identities under the lock.
        if (creation != null) await write.UploadAsync(creation.VehicleImage, ct);
        if (plan.Salary > 0) await write.GateAsync(actor.GateId, ct);
        if (await db.Set<GateSettlement>().AnyAsync(x => x.RequestId == request.RequestId, ct) ||
            await db.Set<MembershipSettlement>().AnyAsync(x => x.RequestId == request.RequestId, ct))
            return Result<MembershipReceipt>.Fail(MembershipWrite.RequestConflict);

        ParkingMemberships? member = null;
        if (creation is not null)
        {
            if (await write.CheckIdentityAsync(null, creation.Phone, creation.NationalId,
                creation.VehicleNumber, creation.CardNumber, ct) is { } error)
                return Result<MembershipReceipt>.Fail(error);
        }
        else
        {
            if (request.ExpectedEndDate is not { Kind: DateTimeKind.Unspecified })
                return Result<MembershipReceipt>.Fail(Error.Validation("Membership.ExpectedEndDateRequired",
                    "Supply the current Cairo expiration without a zone suffix."));
            member = await db.Set<ParkingMemberships>().Include(x => x.PricingScheme)
                .SingleOrDefaultAsync(x => x.Id == membershipId, ct);
            if (member is null)
                return Result<MembershipReceipt>.Fail(Error.NotFound("Membership.NotFound", ErrorMessage.Membership_NotFound));
            if (member.EndDate != request.ExpectedEndDate)
                return Result<MembershipReceipt>.Fail(Error.Conflict("Membership.RenewalConflict",
                    "Expiration changed. Refresh the membership and confirm again."));
        }

        var utc = clock.UtcNow;
        var local = DateTime.SpecifyKind(clock.ToBusinessTime(utc), DateTimeKind.Unspecified);
        MembershipHistory history;
        try
        {
            if (creation is not null)
            {
                member = ParkingMemberships.Create(creation.Name, creation.Phone, creation.NationalId, creation.VehicleNumber,
                    creation.CardNumber, plan, local, plan.CalculateSubscriptionEndDate(local));
                write.AttachUploaded(member);
                db.Add(member);
            }
            history = MembershipHistory.Record(member!, request.RequestId, fingerprint, actor.Id, actor.Name,
                actor.GateId, utc, local, creation is null ? plan : null);
        }
        catch (ArgumentOutOfRangeException)
        {
            return Result<MembershipReceipt>.Fail(Error.Validation("Membership.DurationInvalid", "Expiration is out of range."));
        }
        db.Add(history);
        var receipt = MembershipReceipt.From(history);
        write.Audit(creation is null ? "ParkingMembershipRenewed" : "ParkingMembershipCreated", actor, receipt);
        return Result<MembershipReceipt>.Ok(receipt);
    }
}
