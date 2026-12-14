using Microsoft.Extensions.Options;
using NPark.Application.Options;

namespace NPark.Application.Services;

public sealed class ParkingBusinessClock(TimeProvider time, IOptions<ParkingBusinessOptions> options)
{
    private readonly TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.TimeZoneId);

    public DateTime UtcNow => time.GetUtcNow().UtcDateTime;
    public DateTime ToBusinessTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
    public DateTime ToUtc(DateTime local) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone);
    public DateTime? TryConvertHardwareTime(DateTime local) =>
        zone.IsInvalidTime(local) || zone.IsAmbiguousTime(local) ? null : ToUtc(local);

    // A Cairo spring transition can skip midnight. Select the first real instant of the business date.
    public DateTime StartOfDayUtc(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        while (zone.IsInvalidTime(local))
            local = local.AddMinutes(1);
        return zone.IsAmbiguousTime(local)
            ? new DateTimeOffset(local, zone.GetAmbiguousTimeOffsets(local).Max()).UtcDateTime
            : ToUtc(local);
    }

    public DateTime LocalNow => ToBusinessTime(UtcNow);
    public DateOnly BusinessDate => DateOnly.FromDateTime(LocalNow);
}
