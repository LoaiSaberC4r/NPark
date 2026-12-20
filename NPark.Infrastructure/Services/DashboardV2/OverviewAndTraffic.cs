using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private sealed record Capacity(int? TotalCapacity, int VehiclesInside, int? ReservedEntrySlots,
        int? AvailableSpaces, int? AvailableAdmissionSlots, decimal? OccupancyPercentage,
        int? OverCapacityCount, bool IsCapacityConfigured, bool? IsOverCapacity, string CapacityStatus);

    private async Task<Capacity> CapacityNow(int inside)
    {
        var values = await Rows<ParkingSystemConfiguration>().Select(x => x.AllowedParkingSlots).Take(2).ToArrayAsync(ct);
        int? size = values is [> 0] ? values[0] : null;
        var status = values.Length > 1 ? "Unavailable" : size == null ? "NotConfigured" :
            inside > size ? "OverCapacity" : inside == size ? "Full" : inside * 100m >= size * 80m ? "NearlyFull" : "Available";
        if (size == null) warnings.Add("MissingOrAmbiguousCapacity");
        warnings.Add("AdmissionCapacityNotEnforced");
        return new(size, inside, null, size is int n ? Math.Max(0, n - inside) : null, null,
            size.HasValue ? Rate(inside, size.Value) : null, size.HasValue ? Math.Max(0, inside - size.Value) : null,
            size.HasValue, size.HasValue ? inside > size : null, status);
    }

    private static DrillDown TicketView(string view, CustomerKind? customerType = null) =>
        Link("Tickets", new { view, customerType });

    private async Task<DashboardResponse> Overview()
    {
        var inside = SessionView("Inside");
        var customers = await inside.GroupBy(x => x.CustomerType)
            .Select(g => new { g.Key, Count = g.Count(), Legacy = g.Count(x => x.LegacyEntry) }).ToListAsync(ct);
        int Count(CustomerKind kind) => customers.SingleOrDefault(x => x.Key == kind)?.Count ?? 0;
        legacy = customers.Sum(x => x.Legacy);
        var capacity = await CapacityNow(customers.Sum(x => x.Count));
        nav["totalCapacity"] = Link("ParkingConfiguration", new { });
        nav["vehiclesInside"] = TicketView("Inside");
        if (capacity.IsCapacityConfigured)
            nav["occupancyPercentage"] = nav["availableSpaces"] = nav["overCapacityCount"] = TicketView("Inside");
        nav["visitors"] = TicketView("Inside", CustomerKind.Visitor);
        nav["subscribers"] = TicketView("Inside", CustomerKind.Subscriber);
        nav["unknown"] = TicketView("Inside", CustomerKind.Unknown);
        async Task<int> TicketsIn(string key, string view)
        {
            nav[key] = TicketView(view);
            return await SessionView(view).CountAsync(ct);
        }
        async Task<int> RequestsIn(string key, string view)
        {
            nav[key] = Link("EntryRequests", new { view });
            return await RequestView(view).CountAsync(ct);
        }
        async Task<int> ExitsIn(string key, string view)
        {
            nav[key] = Link("GateOperations", new { view });
            nav[key + ".tickets"] = TicketView(view);
            return await OperationView(Rows<GateOperation>(), view).CountAsync(ct);
        }
        var tickets = new
        {
            activeTickets = await TicketsIn("activeTickets", "Active"),
            overnightVehicles = await TicketsIn("overnightVehicles", "Overnight"),
            expiredExitValidity = await TicketsIn("expiredExitValidity", "ExpiredExitValidity"),
            longStayVehicles = await TicketsIn("longStayVehicles", "LongStay"),
            settings.LongStayMinutes,
            duration = await Durations(inside, "Inside")
        };
        var operations = new
        {
            pendingEntries = await RequestsIn("pendingEntries", "Pending"),
            entriesAwaitingHardware = await RequestsIn("entriesAwaitingHardware", "InProgress"),
            entriesAwaitingCompletion = await RequestsIn("entriesAwaitingCompletion", "AcknowledgedAwaitingIssuance"),
            paidUnissuedEntries = await RequestsIn("paidUnissuedEntries", "PaidUnissued"),
            failedEntries = await RequestsIn("failedEntries", "AttemptFailed"),
            pendingExits = await ExitsIn("pendingExits", "PendingExit"),
            exitsAwaitingArchive = await ExitsIn("exitsAwaitingArchive", "ExitAwaitingArchive")
        };
        return Reply(new
        {
            capacity,
            occupancy = new
            {
                visitors = Count(CustomerKind.Visitor),
                subscribers = Count(CustomerKind.Subscriber),
                unknown = Count(CustomerKind.Unknown),
                capacity.VehiclesInside
            },
            tickets,
            operations
        });
    }

    private DrillDown Movements(string view, DateTime fromUtc, DateTime toUtc, CustomerKind? customerType = null,
        DayOfWeek? weekday = null, int? hourOfDay = null) =>
        Link("Tickets", new { view, fromUtc, toUtc, f.GateId, customerType = customerType ?? f.CustomerType, weekday, hourOfDay });

    private async Task<object> Durations(IQueryable<Session> q, string view)
    {
        var stats = await q.GroupBy(x => 1).Select(g => new
        {
            Valid = g.Count(x => x.DurationMinutes != null),
            Invalid = g.Count(x => x.DurationMinutes == null),
            Legacy = g.Count(x => x.LegacyEntry || x.LegacyExit),
            Average = g.Average(x => x.DurationMinutes),
            Max = g.Max(x => x.DurationMinutes),
            Short = g.Count(x => x.DurationMinutes < 60),
            Medium = g.Count(x => x.DurationMinutes >= 60 && x.DurationMinutes < 240),
            Long = g.Count(x => x.DurationMinutes >= 240 && x.DurationMinutes < 1440),
            Day = g.Count(x => x.DurationMinutes >= 1440)
        }).SingleOrDefaultAsync(ct);
        var samples = stats?.Valid ?? 0;
        var sorted = q.Where(x => x.DurationMinutes != null).OrderBy(x => x.DurationMinutes)
            .ThenBy(x => x.TicketId).Select(x => x.DurationMinutes);
        var middle = samples == 0 ? [] : await sorted.Skip((samples - 1) / 2).Take(2 - samples % 2).ToListAsync(ct);
        var p90 = samples == 0 ? null : await sorted.Skip((int)Math.Ceiling(.9 * samples) - 1).FirstAsync(ct);
        var completed = view == "CompletedExits";
        object Band(int minimumDurationMinutes, int? maximumDurationMinutes, int? n) => new
        {
            minimumDurationMinutes,
            maximumDurationMinutes,
            count = n ?? 0,
            drillDown = Link("Tickets", new
            {
                view,
                minimumDurationMinutes,
                maximumDurationMinutes,
                fromUtc = completed ? (DateTime?)start : null,
                toUtc = completed ? (DateTime?)end : null,
                f.GateId,
                f.CustomerType
            })
        };
        nav["duration"] = completed ? Movements(view, start, end) : TicketView(view);
        return new
        {
            sampleCount = samples,
            invalidCount = stats?.Invalid ?? 0,
            legacyFallbackCount = stats?.Legacy ?? 0,
            averageMinutes = stats?.Average,
            medianMinutes = middle.Average(),
            p90Minutes = p90,
            maximumMinutes = stats?.Max,
            distribution = new[] { Band(0, 60, stats?.Short), Band(60, 240, stats?.Medium), Band(240, 1440, stats?.Long), Band(1440, null, stats?.Day) }
        };
    }

    private async Task<DashboardResponse> Traffic()
    {
        var previous = PreviousStart();
        var entries = TrafficRows("ConfirmedEntries", start, end);
        var exits = TrafficRows("CompletedExits", start, end);
        var issued = await TrafficRows("Issued", start, end).CountAsync(ct);
        var unrecorded = await entries.CountAsync(x => x.RecordType != "PendingEntryRequest" && x.IssuedAtUtc == null, ct);
        if (unrecorded > 0) warnings.Add("IssuanceTimeMissing");
        var groups = new List<object>();
        var a = await entries.GroupBy(x => x.CustomerType).Select(g => new
        {
            g.Key,
            N = g.Count(),
            Legacy = g.Count(x => x.LegacyEntry)
        }).ToListAsync(ct);
        var b = await exits.GroupBy(x => x.CustomerType).Select(g => new
        {
            g.Key,
            N = g.Count(),
            Legacy = g.Count(x => x.LegacyExit)
        }).ToListAsync(ct);
        legacy = a.Sum(x => x.Legacy) + b.Sum(x => x.Legacy);
        foreach (var type in Enum.GetValues<CustomerKind>().Where(t => f.CustomerType == null || t == f.CustomerType))
            groups.Add(new
            {
                customerType = type,
                entries = a.SingleOrDefault(x => x.Key == type)?.N ?? 0,
                exits = b.SingleOrDefault(x => x.Key == type)?.N ?? 0,
                entryDrillDown = Movements("ConfirmedEntries", start, end, type),
                exitDrillDown = Movements("CompletedExits", start, end, type)
            });
        var entered = a.Sum(x => x.N);
        var exited = b.Sum(x => x.N);
        var priorEntries = await TrafficRows("ConfirmedEntries", previous, start).CountAsync(ct);
        var priorExits = await TrafficRows("CompletedExits", previous, start).CountAsync(ct);
        var priorIssues = await TrafficRows("Issued", previous, start).CountAsync(ct);
        foreach (var (key, view) in new[] { ("issuedTickets", "Issued"), ("confirmedEntries", "ConfirmedEntries"), ("completedExits", "CompletedExits") })
        {
            nav[key] = Movements(view, start, end);
            nav["previous." + key] = Movements(view, previous, start);
        }
        nav["totalMovements.entries"] = nav["confirmedEntries"];
        nav["totalMovements.exits"] = nav["completedExits"];
        nav["missingIssuanceTimes"] = Link("Tickets", new
        {
            view = "ConfirmedEntries", fromUtc = start, toUtc = end, f.GateId, f.CustomerType, missingIssuance = true
        });
        return Reply(new
        {
            issuedTickets = issued,
            missingIssuanceTimes = unrecorded,
            confirmedEntries = entered,
            completedExits = exited,
            totalMovements = entered + exited,
            byCustomer = groups,
            duration = await Durations(exits, "CompletedExits"),
            comparison = new
            {
                fromUtc = previous,
                toUtc = start,
                issuedTickets = Compare(issued, priorIssues),
                confirmedEntries = Compare(entered, priorEntries),
                completedExits = Compare(exited, priorExits),
                totalMovements = Compare(entered + exited, priorEntries + priorExits)
            }
        });
    }
}
