using NPark.Domain.Enums;

namespace NPark.Domain.Entities;

public enum MembershipAction { Creation = 1, Renewal = 2 }

public sealed class MembershipHistory
{
    private MembershipHistory() { }

    public Guid Id { get; private init; } = Guid.NewGuid();
    public Guid MembershipId { get; private init; }
    public string MemberName { get; private init; } = null!;
    public MembershipAction Action { get; private init; }
    public Guid RequestId { get; private init; }
    public string Fingerprint { get; private init; } = null!;
    public Guid? PreviousPricingSchemeId { get; private init; }
    public string? PreviousPricingSchemeName { get; private init; }
    public Guid PricingSchemeId { get; private init; }
    public string PricingSchemeName { get; private init; } = null!;
    public decimal PricingSchemePrice { get; private init; }
    public DurationType DurationType { get; private init; }
    public int DurationValue { get; private init; }
    public TimeSpan? StartTime { get; private init; }
    public TimeSpan? EndTime { get; private init; }
    public DateTime? PreviousEndDate { get; private init; }
    public DateTime PeriodStartDate { get; private init; }
    public DateTime NewEndDate { get; private init; }
    public Guid PerformedByUserId { get; private init; }
    public string PerformedByName { get; private init; } = null!;
    public DateTime PerformedAtUtc { get; private init; }
    public DateOnly BusinessDate { get; private init; }
    public MembershipTransaction? Payment { get; private set; }

    public static int Duration(PricingScheme plan) => plan.DurationType switch
    {
        DurationType.Years => 1,
        DurationType.Days => plan.TotalDays!.Value,
        DurationType.Hours => plan.TotalHours!.Value,
        _ => throw new ArgumentException("Invalid subscription duration.")
    };

    public static MembershipHistory Record(ParkingMemberships member, Guid requestId, string fingerprint,
        Guid actorId, string actorName, Guid? gateId, DateTime utc, DateTime local, PricingScheme? renewalPlan = null)
    {
        var renewal = renewalPlan is not null;
        var previous = renewal ? member.PricingScheme : null;
        var previousEnd = renewal ? member.EndDate : (DateTime?)null;
        var start = renewal ? member.Renew(renewalPlan!, local) : member.CreatedAt;
        var plan = member.PricingScheme;
        var history = new MembershipHistory
        {
            RequestId = requestId, Fingerprint = fingerprint,
            MembershipId = member.Id, MemberName = member.Name,
            Action = renewal ? MembershipAction.Renewal : MembershipAction.Creation,
            PreviousPricingSchemeId = previous?.Id, PreviousPricingSchemeName = previous?.Name,
            PreviousEndDate = previousEnd, PeriodStartDate = start, NewEndDate = member.EndDate,
            PricingSchemeId = plan.Id, PricingSchemeName = plan.Name, PricingSchemePrice = plan.Salary,
            DurationType = plan.DurationType, DurationValue = Duration(plan),
            StartTime = plan.StartTime, EndTime = plan.EndTime,
            PerformedByUserId = actorId, PerformedByName = actorName, PerformedAtUtc = utc,
            BusinessDate = DateOnly.FromDateTime(local)
        };
        if (plan.Salary > 0)
            history.Payment = new MembershipTransaction(history, gateId);
        return history;
    }
}
