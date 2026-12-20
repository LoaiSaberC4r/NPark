using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private sealed record Hour(int Index, DateTime Start, DateTime End, DateTime Local);
    private List<Hour> Hours(DateTime a, DateTime b)
    {
        var hours = new List<Hour>();
        for (var t = a; t < b;)
        {
            var next = t.Date.AddHours(t.Hour + 1);
            if (next > b) next = b;
            hours.Add(new(hours.Count, t, next, clock.ToBusinessTime(t)));
            t = next;
        }
        return hours;
    }

    private Interval Granularity()
    {
        var days = (clock.ToBusinessTime(end.AddTicks(-1)).Date - clock.ToBusinessTime(start).Date).Days + 1;
        var mode = f.Granularity ?? Interval.Auto;
        if (mode == Interval.Auto) mode = days switch
        {
            1 => Interval.Hourly,
            <= 31 => Interval.Daily,
            <= 90 => Interval.Weekly,
            _ => Interval.Monthly
        };
        Check(mode != Interval.Hourly || days <= 31, "Hourly series are limited to 31 business days.");
        return mode;
    }

    private IEnumerable<Hour[]> Buckets(List<Hour> hours)
    {
        var mode = Granularity();
        return hours.GroupBy(h => mode switch
        {
            Interval.Hourly => h.Start,
            Interval.Daily => h.Local.Date,
            Interval.Weekly => h.Local.Date.AddDays(-((int)h.Local.DayOfWeek + 6) % 7),
            _ => new DateTime(h.Local.Year, h.Local.Month, 1)
        }).Select(g => g.ToArray());
    }

    private async Task<DashboardResponse> TrafficChart(bool heatmap)
    {
        // Future wall-clock hours are not observations in the average.
        var observedUntil = heatmap && end > now ? now.AddTicks(1) : end;
        if (observedUntil <= start)
        {
            warnings.Add("FutureInterval");
            return Reply(new { cells = Array.Empty<object>() }, status: "Unavailable");
        }
        var hours = Hours(start, observedUntil);
        var entries = await TrafficRows("ConfirmedEntries", start, observedUntil)
            .GroupBy(x => EF.Functions.DateDiffHour(start, x.EntryConfirmedAtUtc!.Value))
            .Select(g => new { g.Key, N = g.Count(), Fallback = g.Count(x => x.LegacyEntry) }).ToListAsync(ct);
        var exits = await TrafficRows("CompletedExits", start, observedUntil)
            .GroupBy(x => EF.Functions.DateDiffHour(start, x.ExitConfirmedAtUtc!.Value))
            .Select(g => new { g.Key, N = g.Count(), Fallback = g.Count(x => x.LegacyExit) }).ToListAsync(ct);
        legacy = entries.Sum(x => x.Fallback) + exits.Sum(x => x.Fallback);
        var incoming = entries.ToDictionary(x => x.Key, x => x.N);
        var outgoing = exits.ToDictionary(x => x.Key, x => x.N);
        var series = hours.Select(h => new
        {
            Hour = h,
            In = f.MovementType == Movement.Exit ? 0 : incoming.GetValueOrDefault(h.Index),
            Out = f.MovementType == Movement.Entry ? 0 : outgoing.GetValueOrDefault(h.Index)
        }).ToArray();
        if (!heatmap)
        {
            var points = Buckets(hours).Select(bucket =>
            {
                var a = bucket[0].Start;
                var b = bucket[^1].End;
                var entered = bucket.Sum(h => series[h.Index].In);
                var exited = bucket.Sum(h => series[h.Index].Out);
                return new
                {
                    fromUtc = a,
                    toUtc = b,
                    confirmedEntries = entered,
                    completedExits = exited,
                    totalMovements = entered + exited,
                    entryDrillDown = Movements("ConfirmedEntries", a, b),
                    exitDrillDown = Movements("CompletedExits", a, b)
                };
            }).ToArray();
            return Reply(new { granularity = Granularity(), points });
        }
        HeatCell Cell(DayOfWeek? day, int? hour)
        {
            var observed = series.Where(s => (day == null || s.Hour.Local.DayOfWeek == day) &&
                (hour == null || s.Hour.Local.Hour == hour)).ToArray();
            var n = hour == null ? observed.Select(s => s.Hour.Local.Date).Distinct().Count() : observed.Length;
            var a = observed.Sum(s => s.In);
            var b = observed.Sum(s => s.Out);
            return new(day, hour, n, a, b, a + b, n == 0 ? null : (double)(a + b) / n,
                n == 0 ? null : observed.Max(s => s.In + s.Out),
                n == 0 || f.MovementType == Movement.Exit ? null : Movements("ConfirmedEntries", start, observedUntil, weekday: day, hourOfDay: hour),
                n == 0 || f.MovementType == Movement.Entry ? null : Movements("CompletedExits", start, observedUntil, weekday: day, hourOfDay: hour));
        }
        var weekdays = Enum.GetValues<DayOfWeek>();
        var hourly = Enumerable.Range(0, 24).Select(h => Cell(null, h)).ToList();
        var byDay = series.GroupBy(x => x.Hour.Local.Date).Select(g => new
        {
            date = DateOnly.FromDateTime(g.Key),
            total = g.Sum(x => x.In + x.Out),
            fromUtc = g.First().Hour.Start,
            toUtc = g.Last().Hour.End
        }).MaxBy(x => x.total);
        return Reply(new
        {
            hourly,
            weekdays = weekdays.Select(d => Cell(d, null)),
            cells = weekdays.SelectMany(d => Enumerable.Range(0, 24).Select(h => Cell(d, h))),
            peakEntryHour = hourly.Where(x => x.Entries > 0).MaxBy(x => x.Entries),
            peakExitHour = hourly.Where(x => x.Exits > 0).MaxBy(x => x.Exits),
            peakTotalHour = hourly.Where(x => x.Total > 0).MaxBy(x => x.Total),
            peakTrafficDay = byDay?.total > 0 ? new
            {
                byDay.date,
                byDay.total,
                entries = f.MovementType == Movement.Exit ? null : Movements("ConfirmedEntries", byDay.fromUtc, byDay.toUtc),
                exits = f.MovementType == Movement.Entry ? null : Movements("CompletedExits", byDay.fromUtc, byDay.toUtc)
            } : null
        });
    }

    private sealed record HeatCell(DayOfWeek? Weekday, int? HourOfDay, int ObservationCount, int Entries, int Exits,
        int Total, double? Average, int? MaximumSpecificHour, DrillDown? EntryDrillDown, DrillDown? ExitDrillDown);

    private sealed class Flow
    {
        public int HourIndex { get; init; }
        public int Change { get; init; }
        public int PeakChange { get; init; }
        public DateTime PeakAt { get; init; }
        public long OffsetSum { get; init; }
    }

    // Collapse simultaneous movements before computing the running maximum.
    // Sum(delta * elapsed) lets each bucket integrate the exact step function.
    private const string FlowSql = """
        WITH sessions AS (
        """ + SessionSql + """
        ), changes AS (
          SELECT eventTime, SUM(delta) delta
          FROM sessions s CROSS APPLY (VALUES(s.EntryConfirmedAtUtc,1),(s.ExitConfirmedAtUtc,-1)) v(eventTime,delta)
          WHERE eventTime >= @a AND eventTime < @b AND s.EntryConfirmedAtUtc IS NOT NULL
            AND (s.ExitConfirmedAtUtc IS NULL OR s.ExitConfirmedAtUtc >= s.EntryConfirmedAtUtc)
          GROUP BY eventTime
        ), running AS (
          SELECT *, DATEDIFF(hour,@a,eventTime) HourIndex,
            SUM(delta) OVER (PARTITION BY DATEDIFF(hour,@a,eventTime) ORDER BY eventTime) levelChange
          FROM changes
        ), ranked AS (
          SELECT *, ROW_NUMBER() OVER (PARTITION BY HourIndex ORDER BY levelChange DESC,eventTime) rn FROM running
        )
        SELECT HourIndex, SUM(delta) Change, MAX(levelChange) PeakChange,
          MAX(CASE WHEN rn=1 THEN eventTime END) PeakAt,
          SUM(delta * DATEDIFF_BIG(millisecond,@a,eventTime)) OffsetSum
        FROM ranked GROUP BY HourIndex
        """;

    private async Task<DashboardResponse> History()
    {
        warnings.Add("HistoricalCapacityUnavailable");
        // A live snapshot includes events at now. SQL datetime2(7) has 100 ns resolution.
        // Preserve the exclusive end of an explicitly closed interval.
        var stop = end > now ? now.AddTicks(1) : end;
        if (stop <= start)
        {
            warnings.Add("FutureInterval");
            return Reply(new { points = Array.Empty<object>() }, status: "Unavailable");
        }
        if (stop < end) warnings.Add("ObservedThroughGeneratedAtOnly");
        var valid = Sessions().Where(x => x.EntryConfirmedAtUtc != null && x.EntryConfirmedAtUtc < stop &&
            (x.ExitConfirmedAtUtc == null || x.ExitConfirmedAtUtc >= start));
        legacy = await valid.CountAsync(x => x.LegacyEntry || x.LegacyExit, ct);
        if (await valid.AnyAsync(x => x.ExitConfirmedAtUtc < x.EntryConfirmedAtUtc, ct)) warnings.Add("InvalidSessionsExcluded");
        var opening = await valid.CountAsync(x => x.EntryConfirmedAtUtc < start);
        var flows = await db.Database.SqlQueryRaw<Flow>(FlowSql,
            new Microsoft.Data.SqlClient.SqlParameter("@reference", System.Data.SqlDbType.DateTime2) { Value = now },
            new Microsoft.Data.SqlClient.SqlParameter("@historical", false),
            new Microsoft.Data.SqlClient.SqlParameter("@a", System.Data.SqlDbType.DateTime2) { Value = start },
            new Microsoft.Data.SqlClient.SqlParameter("@b", System.Data.SqlDbType.DateTime2) { Value = stop })
            .ToDictionaryAsync(x => x.HourIndex, ct);
        var n = opening;
        var peak = n;
        var peakTime = start.AddTicks(-1);
        double integral = 0;
        var points = new List<object>();
        static DrillDown At(DateTime asOfUtc) => Link("Tickets", new { view = "Inside", asOfUtc });
        foreach (var bucket in Buckets(Hours(start, stop)))
        {
            var a = bucket[0].Start;
            var b = bucket[^1].End;
            var first = n;
            var high = n;
            var highAt = a.AddTicks(-1);
            double area = 0;
            foreach (var hour in bucket)
            {
                area += n * (hour.End - hour.Start).TotalMilliseconds;
                if (!flows.TryGetValue(hour.Index, out var flow)) continue;
                area += flow.Change * (hour.End - start).TotalMilliseconds - flow.OffsetSum;
                if (n + flow.PeakChange > high)
                {
                    high = n + flow.PeakChange;
                    highAt = DateTime.SpecifyKind(flow.PeakAt, DateTimeKind.Utc);
                }
                n += flow.Change;
            }
            integral += area;
            if (high > peak) { peak = high; peakTime = highAt; }
            points.Add(new
            {
                fromUtc = a,
                toUtc = b,
                opening = first,
                closing = n,
                peak = high,
                average = area / (b - a).TotalMilliseconds,
                openingDrillDown = At(a.AddTicks(-1)),
                closingDrillDown = At(b.AddTicks(-1)),
                peakDrillDown = At(highAt)
            });
        }
        nav["opening"] = At(start.AddTicks(-1));
        nav["closing"] = At(stop.AddTicks(-1));
        nav["peak"] = At(peakTime);
        return Reply(new
        {
            granularity = Granularity(),
            opening,
            closing = n,
            peak,
            points,
            average = integral / (stop - start).TotalMilliseconds,
            historicalCapacity = (int?)null,
            peakPercentage = (decimal?)null,
            minutesFull = (double?)null,
            minutesAboveWarning = (double?)null
        });
    }
}
