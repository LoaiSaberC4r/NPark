using Microsoft.Extensions.Options;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;

namespace NPark.Tests;

public sealed class MembershipLifecycleTests
{
    [Theory]
    [InlineData(-3, DurationType.Days)]
    [InlineData(0, DurationType.Hours)]
    [InlineData(4, DurationType.Years)]
    [InlineData(8, DurationType.Hours)]
    public void RenewalAppendsToRemainingValidityOrStartsNow(int daysLeft, DurationType duration)
    {
        var now = new DateTime(2026, 12, 14, 12, 0, 0);
        var original = PricingScheme.CreateSubscription("Original", DurationType.Days, null, null, 10, 30, null);
        var member = ParkingMemberships.Create("Member", "1", "2", "Car", "Card", original,
            now.AddDays(-30), now.AddDays(daysLeft));
        member.AddAttachment("car.jpg");
        var identity = (member.Id, member.CreatedAt, member.CardNumber, member.VehicleNumber, member.Attachments.Single());
        var next = PricingScheme.CreateSubscription("Next", duration, null, null, 50,
            duration == DurationType.Days ? 2 : null, duration == DurationType.Hours ? 4 : null);
        var start = now.AddDays(Math.Max(daysLeft, 0));
        Assert.Equal(start, member.Renew(next, now));
        Assert.Equal(duration switch
        {
            DurationType.Years => start.AddYears(1),
            DurationType.Days => start.AddDays(2),
            _ => start.AddHours(4)
        }, member.EndDate);
        Assert.Same(next, member.PricingScheme);
        Assert.Equal(identity, (member.Id, member.CreatedAt, member.CardNumber, member.VehicleNumber, member.Attachments.Single()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    public void HistoryKeepsTheQuotedPeriodAndCreatesOnlyPositivePayments(decimal price)
    {
        var now = new DateTime(2026, 12, 14, 12, 0, 0);
        var utc = DateTime.SpecifyKind(now.AddHours(-2), DateTimeKind.Utc);
        var plan = PricingScheme.CreateSubscription("Monthly", DurationType.Days, null, null, price, 30, null);
        var member = ParkingMemberships.Create("Member", "1", "2", "Car", "Card", plan, now, now.AddDays(30));
        var history = MembershipHistory.Record(member, Guid.NewGuid(), "hash", Guid.NewGuid(), "Employee", null, utc, now);
        plan.UpdateSubscription("New", DurationType.Hours, null, null, 100, null, 5);
        member.UpdateName("Edited");
        Assert.Equal(("Monthly", price, DurationType.Days, 30, "Member"),
            (history.PricingSchemeName, history.PricingSchemePrice, history.DurationType, history.DurationValue, history.MemberName));
        Assert.Equal(price > 0, history.Payment != null);
        if (price > 0)
        {
            Assert.Equal(price, history.Payment!.Amount);
            Assert.Equal(history.Id, history.Payment.MembershipHistoryId);
            Assert.Null(history.Payment.SettlementId);
        }
    }

    [Theory]
    [InlineData(4, 24, 23)]
    [InlineData(10, 29, 25)]
    public void CairoDayBoundariesIncludeSkippedAndRepeatedHours(int month, int day, int hours)
    {
        var clock = new ParkingBusinessClock(TimeProvider.System, Options.Create(new ParkingBusinessOptions()));
        var date = new DateOnly(2026, month, day);
        var start = clock.StartOfDayUtc(date);
        var end = clock.StartOfDayUtc(date.AddDays(1));
        Assert.Equal(TimeSpan.FromHours(hours), end - start);
        Assert.Equal(date, DateOnly.FromDateTime(clock.ToBusinessTime(start)));
        Assert.Equal(date, DateOnly.FromDateTime(clock.ToBusinessTime(end.AddTicks(-1))));
        Assert.Equal(date.AddDays(1), DateOnly.FromDateTime(clock.ToBusinessTime(end)));
    }
}
