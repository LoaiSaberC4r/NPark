using Microsoft.Extensions.Options;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;

namespace NPark.Tests;

public sealed class ParkingFinanceTests
{
    [Fact]
    public void CairoRejectsAmbiguousAndSkippedLocalInstantsButKeepsBothRealHours()
    {
        var clock = new ParkingBusinessClock(TimeProvider.System, Options.Create(new ParkingBusinessOptions()));
        Assert.Null(clock.TryConvertHardwareTime(new DateTime(2026, 4, 24, 0, 30, 0)));
        Assert.Null(clock.TryConvertHardwareTime(new DateTime(2026, 10, 29, 23, 30, 0)));
        var end = clock.StartOfDayUtc(new DateOnly(2026, 10, 30));
        Assert.Equal(clock.ToBusinessTime(end.AddMinutes(-90)), clock.ToBusinessTime(end.AddMinutes(-30)));
        Assert.Equal(1, clock.ToBusinessTime(clock.StartOfDayUtc(new DateOnly(2026, 4, 24))).Hour);
    }

    [Fact]
    public void AConfirmedFeeSurvivesDuplicateConfirmationAndCannotBeRepricedOrSettledTwice()
    {
        var utc = new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc);
        var gate = Guid.NewGuid();
        var cashier = Guid.NewGuid();
        var ticket = Ticket.Create(utc.AddHours(2), 32.50m, gate, cashier, DateOnly.FromDateTime(utc), PriceType.Enter);
        ticket.ConfirmBasePayment(cashier, gate, utc);
        ticket.ConfirmBasePayment(Guid.NewGuid(), Guid.NewGuid(), utc.AddHours(1));
        Assert.Equal(cashier, ticket.BasePaymentCashierId);
        Assert.Equal(gate, ticket.BasePaymentGateId);
        Assert.Equal(utc, ticket.BasePaymentConfirmedAtUtc);
        Assert.Throws<InvalidOperationException>(() => ticket.SetPrice(1));
        Assert.Throws<InvalidOperationException>(() => ticket.SetSubscriber("member"));
        ticket.SetCollected(Guid.NewGuid(), utc.AddHours(3));
        Assert.Throws<InvalidOperationException>(() => ticket.SetCollected(Guid.NewGuid(), utc.AddHours(4)));
        Assert.Equal(32.50m, ticket.Price);
    }

    [Fact]
    public void NoChargeDoesNotBecomeASettlement()
    {
        var utc = DateTime.UtcNow;
        var ticket = Ticket.Create(utc, 0, Guid.NewGuid(), Guid.NewGuid(), DateOnly.FromDateTime(utc), PriceType.Enter);
        ticket.ConfirmBasePayment(ticket.UserId, ticket.GateId, utc);
        Assert.Equal(BasePaymentStatus.NoCharge, ticket.BasePaymentStatus);
        Assert.Null(ticket.BasePaymentCashierId);
        Assert.Null(ticket.BasePaymentConfirmedAtUtc);
        Assert.Throws<InvalidOperationException>(() => ticket.SetCollected(Guid.NewGuid(), utc));
    }
}
