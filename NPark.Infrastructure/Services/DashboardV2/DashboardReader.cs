using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Infrastructure.Services.Mqtt;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader(NParkDBContext db, FinancialSources sources, ParkingBusinessClock clock,
    GateAckSubscriptionState broker, IOptions<DashboardOptions> thresholds, IOptions<GateOperationOptions> gateOptions,
    IOptions<ParkingBusinessOptions> business) : IDashboardReader
{
    private readonly DashboardOptions settings = thresholds.Value;
    private readonly Dictionary<string, DrillDown> nav = new();
    private readonly HashSet<string> warnings = [];
    private int legacy;
    private DashboardFilter f = null!;
    private DateTime now, local, start, end;
    private DateOnly today;
    private string scope = "Period";
    private CancellationToken ct;
    private bool Dated => f.From != null || f.To != null || f.FromUtc != null;
    private bool Asc => f.SortDirection == Direction.Asc;
    private IQueryable<T> Rows<T>() where T : class => db.Set<T>().AsNoTracking();

    public async Task<DashboardResponse?> ReadAsync(DashboardQuery request, CancellationToken cancellationToken)
    {
        warnings.Clear();
        nav.Clear();
        legacy = 0;
        scope = "Period";
        ct = cancellationToken;
        f = request.Filter;
        // Respect the installation's isolation options. Never change database-wide settings.
        var snapshot = await db.Database.SqlQuery<int>($"SELECT CONVERT(int, snapshot_isolation_state) AS [Value] FROM sys.databases WHERE database_id=DB_ID()").SingleAsync(ct);
        await using var transaction = await db.Database.BeginTransactionAsync(
            snapshot == 1 ? IsolationLevel.Snapshot : IsolationLevel.Serializable, ct);
        now = clock.UtcNow;
        local = clock.ToBusinessTime(now);
        today = DateOnly.FromDateTime(local);
        var first = request.Section == Section.Overview ? today : f.From ?? f.To ?? today;
        var last = request.Section == Section.Overview ? today : f.To ?? first;
        Check(first.Year >= 1901 && last.Year < 9999 && last >= first && last.DayNumber - first.DayNumber < 366,
            "Use 1 to 366 inclusive business days.");
        start = f.FromUtc?.UtcDateTime ?? clock.StartOfDayUtc(first);
        end = f.ToUtc?.UtcDateTime ?? clock.StartOfDayUtc(last.AddDays(1));
        Check(start.Year >= 1901 && end.Year < 9999 && end - start <= TimeSpan.FromHours(366 * 24 + 1),
            "Invalid UTC interval.");
        if (request.Section is Section.Gates or Section.Gate or Section.MembershipSummary or
            Section.MembershipAnalytics or Section.Alerts) scope = "Mixed";
        else if (request.Section is Section.Overview or Section.Ticket or Section.Operation or Section.Membership or
            Section.EntryRequest or Section.Timeline or Section.Employee || !Dated && request.Section is Section.Tickets or Section.EntryRequests
            or Section.Operations or Section.Memberships or Section.Payments or Section.Settlements) scope = "Live";

        var id = request.Id.GetValueOrDefault();
        DashboardResponse? response = request.Section switch
        {
            Section.Overview => await Overview(),
            Section.Traffic => await Traffic(),
            Section.Finance => await Finance(),
            Section.MembershipSummary => await MembershipSummary(),
            Section.Gates or Section.Gate => await Gates(request.Id),
            Section.Tickets or Section.Ticket => await Tickets(request.Id),
            Section.EntryRequests or Section.EntryRequest => await Entries(request.Id),
            Section.Operations or Section.Operation => await Operations(request.Id),
            Section.Memberships or Section.Membership => await Memberships(request.Id),
            Section.Payments or Section.Settlements => await MoneyPage(request.Section == Section.Settlements),
            Section.Employee => await Employee(id),
            Section.Timeline => await Activity(id),
            Section.TrafficTrends => await TrafficChart(false),
            Section.Heatmap => await TrafficChart(true),
            Section.Occupancy => await History(),
            Section.FinanceTrends => await FinanceChart(),
            Section.MembershipAnalytics => await MembershipChart(),
            Section.Alerts => await Alerts(),
            Section.Activity => await Activity(null),
            _ => throw new InvalidDashboardFilter("Unknown dashboard section.")
        };
        await transaction.CommitAsync(ct);
        return response;
    }

    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidDashboardFilter(message);
    }

    private void Sort(params string[] fields) =>
        Check(f.SortBy == null || fields.Contains(f.SortBy, StringComparer.OrdinalIgnoreCase), "Unsupported sort field.");

    private static T Parse<T>(string value) where T : struct, Enum =>
        Enum.TryParse<T>(value, true, out var result) && Enum.IsDefined(result)
            ? result : throw new InvalidDashboardFilter($"Invalid {typeof(T).Name}.");

    private DashboardResponse Reply(object data, int? count = null, decimal? total = null, string? status = null) =>
        new(new(now, business.Value.TimeZoneId, scope, scope is "Live" or "AsOf" ? null : new(start, end),
                status ?? (warnings.Count == 0 && legacy == 0 ? "Complete" : "Partial"), warnings.ToArray(), legacy),
            data, f, new Dictionary<string, DrillDown>(nav),
            count.HasValue ? new(f.PageNumber, f.PageSize, count.Value) : null, total);

    private static DrillDown Link(string resource, object filters, Guid? id = null) =>
        new(Enum.Parse<DashboardResource>(resource), filters, id);
    private static DrillDown Detail(string resource, Guid id) => Link(resource, new { }, id);
    private static decimal? Rate(decimal numerator, decimal denominator) =>
        denominator == 0 ? null : Math.Round(numerator * 100 / denominator, 2);
    private static object Compare(decimal current, decimal previous) =>
        new { current, previous, change = current - previous, changePercentage = Rate(current - previous, previous) };

    private DateTime PreviousStart()
    {
        var date = DateOnly.FromDateTime(clock.ToBusinessTime(start));
        var after = DateOnly.FromDateTime(clock.ToBusinessTime(end));
        return start == clock.StartOfDayUtc(date) && end == clock.StartOfDayUtc(after)
            ? clock.StartOfDayUtc(date.AddDays(date.DayNumber - after.DayNumber)) : start - (end - start);
    }
}
