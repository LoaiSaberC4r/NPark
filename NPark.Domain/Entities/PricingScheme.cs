using System.Linq.Expressions;
using BuildingBlock.Domain.EntitiesHelper;
using NPark.Domain.Enums;

namespace NPark.Domain.Entities;

public class PricingScheme : Entity<Guid>
{
    private readonly List<ParkingMemberships> _parkingMemberships = new();

    public string Name { get; private set; } = string.Empty;
    public PricingSchemeType Type { get; private set; }
    public Guid? CategoryId { get; private set; }
    public PricingSchemeCategory? Category { get; private set; }
    public DurationType DurationType { get; private set; }
    public TimeSpan? StartTime { get; private set; }
    public TimeSpan? EndTime { get; private set; }
    public bool IsRepeated { get; private set; }
    public decimal Salary { get; private set; }
    public int? TotalDays { get; private set; }
    public int? TotalHours { get; private set; }
    public bool IsEnterPriceSchema { get; private set; }
    public IReadOnlyCollection<ParkingMemberships> ParkingMemberships => _parkingMemberships;

    public static Expression<Func<PricingScheme, bool>> EligibleForExit { get; } =
        scheme => scheme.Type == PricingSchemeType.Exit && scheme.IsRepeated && !scheme.IsEnterPriceSchema
            && scheme.DurationType == DurationType.Hours && scheme.TotalHours > 0 && scheme.Salary >= 0
            && scheme.TotalDays == null && scheme.StartTime == null && scheme.EndTime == null;

    private static readonly Func<PricingScheme, bool> IsEligibleForExit = EligibleForExit.Compile();

    private PricingScheme() { }

    public void AssignCategory(PricingSchemeCategory category)
    {
        ArgumentNullException.ThrowIfNull(category);
        if (category.Type != Type)
            throw new InvalidOperationException("Pricing scheme and category types must match.");

        CategoryId = category.Id;
        Category = category;
    }

    public void RemoveCategory()
    {
        CategoryId = null;
        Category = null;
    }

    public static PricingScheme CreateEntrance(string name, decimal salary)
    {
        var scheme = new PricingScheme { Type = PricingSchemeType.Entrance, IsEnterPriceSchema = true };
        scheme.UpdateEntrance(name, salary);
        return scheme;
    }

    public static PricingScheme CreateSubscription(string name, DurationType durationType, TimeSpan? startTime,
        TimeSpan? endTime, decimal salary, int? totalDays, int? totalHours)
    {
        var scheme = new PricingScheme { Type = PricingSchemeType.Subscription };
        scheme.UpdateSubscription(name, durationType, startTime, endTime, salary, totalDays, totalHours);
        return scheme;
    }

    public static PricingScheme CreateExit(string name, decimal salary, int totalHours)
    {
        var scheme = new PricingScheme { Type = PricingSchemeType.Exit, IsRepeated = true };
        scheme.UpdateExit(name, salary, totalHours);
        return scheme;
    }

    public void UpdateEntrance(string name, decimal salary)
    {
        RequireType(PricingSchemeType.Entrance);
        if (!IsValidEntrancePrice(salary))
            throw new ArgumentOutOfRangeException(nameof(salary), "An entrance fee must remain positive at stored precision.");
        Apply(name, DurationType.Days, null, null, decimal.Round(salary, 2, MidpointRounding.AwayFromZero), 1, null);
    }

    public void UpdateSubscription(string name, DurationType durationType, TimeSpan? startTime, TimeSpan? endTime,
        decimal salary, int? totalDays, int? totalHours)
    {
        RequireType(PricingSchemeType.Subscription);
        if (!IsValidSubscriptionDuration(durationType, totalDays, totalHours))
            throw new ArgumentException("Invalid subscription duration.", nameof(durationType));
        if (!IsValidSubscriptionWindow(startTime, endTime))
            throw new ArgumentException("Invalid subscription time window.", nameof(endTime));

        Apply(name, durationType, startTime, endTime, salary,
            durationType == DurationType.Years ? 365 : totalDays, totalHours);
    }

    public void UpdateExit(string name, decimal salary, int totalHours)
    {
        RequireType(PricingSchemeType.Exit);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(totalHours);
        Apply(name, DurationType.Hours, null, null, salary, null, totalHours);
    }

    public bool CanPriceExit() => IsEligibleForExit(this);

    public static bool IsValidEntrancePrice(decimal price) =>
        decimal.Round(price, 2, MidpointRounding.AwayFromZero) > 0;

    public bool IsSubscriptionPlan() =>
        Type == PricingSchemeType.Subscription && !IsRepeated && !IsEnterPriceSchema && Salary >= 0
        && IsValidSubscriptionDuration(DurationType, TotalDays, TotalHours)
        && IsValidSubscriptionWindow(StartTime, EndTime);

    public DateTime CalculateSubscriptionEndDate(DateTime start)
    {
        if (!IsSubscriptionPlan())
            throw new InvalidOperationException("A valid subscription pricing scheme is required.");

        return DurationType switch
        {
            DurationType.Days => start.AddDays(TotalDays!.Value),
            DurationType.Hours => start.AddHours(TotalHours!.Value),
            DurationType.Years => start.AddYears(1),
            _ => throw new InvalidOperationException("Invalid subscription duration.")
        };
    }

    public static bool IsValidSubscriptionDuration(DurationType durationType, int? totalDays, int? totalHours) =>
        durationType switch
        {
            DurationType.Days => totalDays > 0 && totalHours is null,
            DurationType.Hours => totalHours > 0 && totalDays is null,
            DurationType.Years => (totalDays is null or > 0) && totalHours is null,
            _ => false
        };

    public static bool IsValidSubscriptionWindow(TimeSpan? startTime, TimeSpan? endTime) =>
        (startTime is null && endTime is null)
        || (startTime >= TimeSpan.Zero && endTime < TimeSpan.FromDays(1) && endTime > startTime);

    private void RequireType(PricingSchemeType type)
    {
        if (Type != type)
            throw new InvalidOperationException("A pricing scheme cannot change its pricing category.");
    }

    private void Apply(string name, DurationType durationType, TimeSpan? startTime, TimeSpan? endTime,
        decimal salary, int? totalDays, int? totalHours)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        name = name.Trim();
        if (name.Length > 100)
            throw new ArgumentException("The pricing scheme name must be at most 100 characters.", nameof(name));
        ArgumentOutOfRangeException.ThrowIfNegative(salary);

        Name = name;
        DurationType = durationType;
        StartTime = startTime;
        EndTime = endTime;
        Salary = salary;
        TotalDays = totalDays;
        TotalHours = totalHours;
    }
}
