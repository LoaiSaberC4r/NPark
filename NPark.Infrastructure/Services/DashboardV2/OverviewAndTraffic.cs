using NPark.Application.Services;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private async Task<Capacity> CapacityNow()
    {
        var value = await admission.ReadAsync(ct);
        if (!value.IsCapacityConfigured) warnings.Add("MissingOrAmbiguousCapacity");
        return value;
    }

    private static DrillDown TicketView(string view, CustomerKind? customerType = null) =>
        Link("Tickets", new TicketFilters(View: view, CustomerType: customerType));

    private async Task<DashboardResponse> Overview()
    {
        var inside = SessionView("Inside");
        var customers = await inside.GroupBy(x => x.CustomerType)
            .Select(g => new { g.Key, Count = g.Count(), Legacy = g.Count(x => x.LegacyEntry) }).ToListAsync(ct);
        int Count(CustomerKind kind) => customers.SingleOrDefault(x => x.Key == kind)?.Count ?? 0;
        legacy = customers.Sum(x => x.Legacy);
        var capacity = await CapacityNow();
        nav["totalCapacity"] = Link("ParkingConfiguration", new NavigationFilters());
        nav["vehiclesInside"] = TicketView("Inside");
        if (capacity.IsCapacityConfigured)
            nav["occupancyPercentage"] = nav["availablePhysicalSpaces"] = TicketView("Inside");
        nav["reservedEntrySlots"] = Link("GateOperations", new OperationFilters(View: "ReservedEntries"));
        nav["occupiedAndReservedSlots.inside"] = nav["vehiclesInside"];
        nav["occupiedAndReservedSlots.reserved"] = nav["reservedEntrySlots"];
        nav["availableAdmissionSlots"] = nav["isFull"] = nav["isOverCapacity"] =
            nav["overCapacityCount"] = Link("Overview", new NavigationFilters());
        nav["capacityStatus"] = nav["isCapacityConfigured"] = nav["totalCapacity"];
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
            nav[key] = Link("EntryRequests", new RequestFilters(View: view));
            return await RequestView(view).CountAsync(ct);
        }
        async Task<int> ExitsIn(string key, string view)
        {
            nav[key] = Link("GateOperations", new OperationFilters(View: view));
            nav[key + ".tickets"] = TicketView(view);
            return await OperationView(Rows<GateOperation>(), view).CountAsync(ct);
        }
        var tickets = new LiveTickets(
            await TicketsIn("activeTickets", "Active"),
            await TicketsIn("overnightVehicles", "Overnight"),
            await TicketsIn("expiredExitValidity", "ExpiredExitValidity"),
            await TicketsIn("longStayVehicles", "LongStay"),
            settings.LongStayMinutes,
            await Durations(inside, "Inside"));
        var operations = new LiveOperations(
            await RequestsIn("pendingEntries", "Pending"),
            await RequestsIn("entriesAwaitingHardware", "InProgress"),
            await RequestsIn("entriesAwaitingCompletion", "AcknowledgedAwaitingIssuance"),
            await RequestsIn("paidUnissuedEntries", "PaidUnissued"),
            await RequestsIn("failedEntries", "AttemptFailed"),
            await ExitsIn("pendingExits", "PendingExit"),
            await ExitsIn("exitsAwaitingArchive", "ExitAwaitingArchive"));
        return Reply(new OverviewData(
            capacity,
            new OccupancySplit(
                Count(CustomerKind.Visitor),
                Count(CustomerKind.Subscriber),
                Count(CustomerKind.Unknown),
                capacity.VehiclesInside),
            tickets,
            operations));
    }

    private DrillDown Movements(string view, DateTime fromUtc, DateTime toUtc, CustomerKind? customerType = null,
        DayOfWeek? weekday = null, int? hourOfDay = null) =>
        Link("Tickets", new TicketFilters(View: view,
            FromUtc: fromUtc,
            ToUtc: toUtc,
            GateId: f.GateId,
            CustomerType: customerType ?? f.CustomerType,
            Weekday: weekday,
            HourOfDay: hourOfDay));

    private async Task<DurationSummary> Durations(IQueryable<TicketSession> q, string view)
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
        DurationBand Band(int minimumDurationMinutes, int? maximumDurationMinutes, int? n) => new DurationBand(
            minimumDurationMinutes,
            maximumDurationMinutes,
            n ?? 0,
            Link("Tickets", new TicketFilters(View: view,
                MinimumDurationMinutes: minimumDurationMinutes,
                MaximumDurationMinutes: maximumDurationMinutes,
                FromUtc: completed ? (DateTime?)start : null,
                ToUtc: completed ? (DateTime?)end : null,
                GateId: f.GateId,
                CustomerType: f.CustomerType)));
        var duration = new TicketFilters(View: view, FromUtc: completed ? start : null, ToUtc: completed ? end : null,
            GateId: f.GateId, CustomerType: f.CustomerType);
        nav["duration"] = nav["duration.sampleCount"] = Link("Tickets", duration with { InvalidDuration = false });
        nav["duration.invalidCount"] = Link("Tickets", duration with { InvalidDuration = true });
        nav["duration.legacyFallbackCount"] = Link("Tickets", duration with { LegacyDuration = true });
        return new DurationSummary(
            samples,
            stats?.Invalid ?? 0,
            stats?.Legacy ?? 0,
            stats?.Average,
            middle.Average(),
            p90,
            stats?.Max,
            new[] { Band(0, 60, stats?.Short), Band(60, 240, stats?.Medium), Band(240, 1440, stats?.Long), Band(1440, null, stats?.Day) });
    }

    private async Task<DashboardResponse> Traffic()
    {
        var previous = PreviousStart();
        var entries = TrafficRows("ConfirmedEntries", start, end);
        var exits = TrafficRows("CompletedExits", start, end);
        var issued = await TrafficRows("Issued", start, end).CountAsync(ct);
        var unrecorded = await entries.CountAsync(x => x.RecordType != "PendingEntryRequest" && x.IssuedAtUtc == null, ct);
        if (unrecorded > 0) warnings.Add("IssuanceTimeMissing");
        var groups = new List<CustomerTraffic>();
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
            groups.Add(new CustomerTraffic(
                type,
                a.SingleOrDefault(x => x.Key == type)?.N ?? 0,
                b.SingleOrDefault(x => x.Key == type)?.N ?? 0,
                Movements("ConfirmedEntries", start, end, type),
                Movements("CompletedExits", start, end, type)));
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
        nav["missingIssuanceTimes"] = Link("Tickets", new TicketFilters(View: "ConfirmedEntries",
            FromUtc: start,
            ToUtc: end,
            GateId: f.GateId,
            CustomerType: f.CustomerType,
            MissingIssuance: true));
        return Reply(new TrafficSummary(
            issued,
            unrecorded,
            entered,
            exited,
            entered + exited,
            groups,
            await Durations(exits, "CompletedExits"),
            new TrafficComparison(
                previous,
                start,
                Compare(issued, priorIssues),
                Compare(entered, priorEntries),
                Compare(exited, priorExits),
                Compare(entered + exited, priorEntries + priorExits))));
    }
}
