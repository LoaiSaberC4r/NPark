using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;

namespace NPark.Tests;

public sealed class PricingSchemeDomainTests
{
    [Fact]
    public void PRC001_To_003_FactoriesAssignStableTypesAndLegacyFlags() // BR-PRC-013 through BR-PRC-016
    {
        var entrance = PricingScheme.CreateEntrance("Flat rate", 20);
        var subscription = PricingScheme.CreateSubscription("Monthly", DurationType.Days, null, null, 500, 30, null);
        var exit = PricingScheme.CreateExit("First hour", 0, 1);

        Assert.Equal((1, true, false), ((int)entrance.Type, entrance.IsEnterPriceSchema, entrance.IsRepeated));
        Assert.Equal((2, false, false), ((int)subscription.Type, subscription.IsEnterPriceSchema, subscription.IsRepeated));
        Assert.Equal((3, false, true), ((int)exit.Type, exit.IsEnterPriceSchema, exit.IsRepeated));
        Assert.Throws<ArgumentOutOfRangeException>(() => PricingScheme.CreateEntrance("Invalid", 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PricingScheme.CreateEntrance("Rounds to zero", 0.001m));
        Assert.Throws<ArgumentOutOfRangeException>(() => PricingScheme.CreateExit("Invalid", -1, 1));
    }

    [Theory]
    [InlineData((DurationType)99, null, null)]
    [InlineData(DurationType.Hours, null, 0)]
    [InlineData(DurationType.Days, -1, null)]
    [InlineData(DurationType.Days, 30, 1)]
    [InlineData(DurationType.Years, 0, null)]
    public void PRC004_And_006_SubscriptionRejectsInvalidDuration(DurationType unit, int? days, int? hours)
    {
        Assert.Throws<ArgumentException>(() => PricingScheme.CreateSubscription("Invalid", unit, null, null, 0, days, hours));
    }

    [Fact]
    public void PRC007_And_008_ExitDurationAndCategoryChangesAreRejected() // BR-PRC-017
    {
        var entrance = PricingScheme.CreateEntrance("Entrance", 20);
        var subscription = PricingScheme.CreateSubscription("Subscription", DurationType.Days, null, null, 500, 30, null);
        var exit = PricingScheme.CreateExit("Exit", 20, 1);

        Assert.Throws<ArgumentOutOfRangeException>(() => PricingScheme.CreateExit("Invalid", 10, 0));
        Assert.Throws<InvalidOperationException>(() => entrance.UpdateExit("Invalid", 10, 1));
        Assert.Throws<InvalidOperationException>(() => entrance.UpdateSubscription("Invalid", DurationType.Days, null, null, 10, 1, null));
        Assert.Throws<InvalidOperationException>(() => subscription.UpdateEntrance("Invalid", 10));
        Assert.Throws<InvalidOperationException>(() => subscription.UpdateExit("Invalid", 10, 1));
        Assert.Throws<InvalidOperationException>(() => exit.UpdateEntrance("Invalid", 10));
        Assert.Throws<InvalidOperationException>(() => exit.UpdateSubscription("Invalid", DurationType.Days, null, null, 10, 1, null));
        Assert.Throws<ArgumentException>(() => OrderPricingSchema.Create(subscription, 1));
        Assert.Throws<ArgumentException>(() => ParkingMemberships.Create("Member", "1", "2", "Car", "Card",
            entrance, DateTime.UnixEpoch, DateTime.UnixEpoch.AddDays(1)));
    }

    [Theory]
    [InlineData(DurationType.Hours, null, 2, 2024, 2, 29, 12)]
    [InlineData(DurationType.Days, 2, null, 2024, 3, 2, 10)]
    [InlineData(DurationType.Years, null, null, 2025, 2, 28, 10)]
    public void PRC023_ExpiryPreservesExistingDurationRules(DurationType unit, int? days, int? hours,
        int year, int month, int day, int hour)
    {
        var plan = PricingScheme.CreateSubscription("Plan", unit, TimeSpan.Zero, TimeSpan.FromHours(23), 0, days, hours);
        var start = new DateTime(2024, 2, 29, 10, 0, 0);
        Assert.Equal(new DateTime(year, month, day, hour, 0, 0), plan.CalculateSubscriptionEndDate(start));
    }
}
