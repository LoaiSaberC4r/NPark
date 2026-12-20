using NPark.Application.Specifications;
using NPark.Domain.Shared;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private IQueryable<ParkingMemberships> MemberView(string view)
    {
        var q = Rows<ParkingMemberships>();
        var active = q.Where(x => x.CreatedAt <= local && x.EndDate > local);
        var tomorrow = local.Date.AddDays(1);
        return view switch
        {
            "All" => q,
            "Active" => active,
            "Expired" => q.Where(x => x.EndDate <= local),
            "Upcoming" => q.Where(x => x.CreatedAt > local && x.EndDate > local),
            "ExpiringToday" => active.Where(x => x.EndDate < tomorrow),
            "ExpiringTomorrow" => active.Where(x => x.EndDate >= tomorrow && x.EndDate < tomorrow.AddDays(1)),
            "ExpiringWithin7Days" => active.Where(x => x.EndDate < tomorrow.AddDays(6)),
            "ExpiringWithin30Days" => active.Where(x => x.EndDate < tomorrow.AddDays(29)),
            _ => throw new InvalidDashboardFilter("Unknown membership view.")
        };
    }

    private IQueryable<MembershipHistory> Lifecycle() =>
        Rows<MembershipHistory>().Where(x => x.PerformedAtUtc >= start && x.PerformedAtUtc < end);

    private async Task<DashboardResponse> MembershipSummary()
    {
        var totals = new Dictionary<string, int>();
        foreach (var view in new[] { "All", "Active", "Expired", "Upcoming", "ExpiringToday", "ExpiringTomorrow",
            "ExpiringWithin7Days", "ExpiringWithin30Days" })
        {
            totals[view] = await MemberView(view).CountAsync(ct);
            nav[view] = Link("Memberships", new MembershipFilters(View: view));
        }
        var inside = await SessionView("Inside").CountAsync(x => x.CustomerType == CustomerKind.Subscriber, ct);
        nav["subscriberVehiclesInside"] = TicketView("Inside", CustomerKind.Subscriber);
        var events = await Lifecycle().GroupBy(x => x.Action).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var fees = await MoneyRows(false, start, end).Where(x => x.Category == PaymentCategory.Membership)
            .GroupBy(x => x.Action).Select(g => new { g.Key, Total = g.Sum(x => x.Amount), Count = g.Count() }).ToListAsync(ct);
        nav["membershipRevenue"] = MoneyLink(false, start, end, PaymentCategory.Membership);
        warnings.Add("NoPersistedExpirationEvents");
        if (await Rows<ParkingMemberships>().AnyAsync(x => !Rows<MembershipHistory>().Any(h =>
            h.MembershipId == x.Id && h.Action == MembershipAction.Creation), ct)) warnings.Add("IncompleteCreationHistory");
        var period = Enum.GetValues<MembershipAction>().Select(action => new MembershipActivity(
            action,
            events.SingleOrDefault(x => x.Key == action)?.N ?? 0,
            fees.SingleOrDefault(x => x.Key == action)?.Total ?? 0,
            Link("Memberships", new MembershipFilters(View: action.ToString(), FromUtc: start, ToUtc: end)),
            MoneyLink(false, start, end, PaymentCategory.Membership, action: action),
            fees.SingleOrDefault(x => x.Key == action)?.Count ?? 0));
        return Reply(new MembershipSummaryData(
            new LiveMemberships(totals, inside),
            new MembershipPeriodData(period, fees.Sum(x => x.Total), (int?)null)));
    }

    private async Task<DashboardResponse?> Memberships(Guid? id)
    {
        var view = f.View ?? "All";
        var term = f.Search?.Trim();
        var plate = VehicleNumberNormalizer.NormalizeForComparison(term);
        if (view is "Creation" or "Renewal" or "History")
        {
            Sort("date");
            scope = Dated || view != "History" ? "Period" : "AllDates";
            var events = scope == "AllDates" ? Rows<MembershipHistory>() : Lifecycle();
            if (view != "History")
            {
                var action = Parse<MembershipAction>(view);
                events = events.Where(x => x.Action == action);
            }
            if (f.MembershipId != null) events = events.Where(x => x.MembershipId == f.MembershipId);
            if (f.PricingSchemeId != null) events = events.Where(x => x.PricingSchemeId == f.PricingSchemeId);
            if (!string.IsNullOrEmpty(term)) events = events.Where(x => x.MemberName.Contains(term));
            var ordered = Asc ? events.OrderBy(x => x.PerformedAtUtc) : events.OrderByDescending(x => x.PerformedAtUtc);
            var rows = await ordered.ThenBy(x => x.Id).Skip(f.Offset()).Take(f.PageSize).Select(x => new MembershipEvent(
                x.Id,
                x.MembershipId,
                x.Action,
                x.PricingSchemeId,
                x.PricingSchemeName,
                x.PerformedAtUtc,
                x.PerformedByUserId,
                EF.Functions.AtTimeZone(x.PeriodStartDate, "Egypt Standard Time"),
                EF.Functions.AtTimeZone(x.NewEndDate, "Egypt Standard Time"),
                (Guid?)x.Payment!.Id,
                (decimal?)x.Payment.Amount)).ToListAsync(ct);
            return Reply(rows, await events.CountAsync(ct));
        }
        Check(!Dated, "Dates apply to Creation, Renewal or History events.");
        Sort("endDate", "name", "createdAt");
        var q = MemberView(view);
        if ((id ?? f.MembershipId) is Guid key) q = q.Where(x => x.Id == key);
        if (f.PricingSchemeId != null) q = q.Where(x => x.PricingSchemeId == f.PricingSchemeId);
        if (!string.IsNullOrEmpty(term)) q = q.Where(x => x.Name.Contains(term) || x.CardNumber == term ||
            VehicleNumberComparison.NormalizeStoredValue(x.VehicleNumber)!.Contains(plate));
        var sorted = f.SortBy?.ToLowerInvariant() switch
        {
            "name" => Asc ? q.OrderBy(x => x.Name) : q.OrderByDescending(x => x.Name),
            "createdat" => Asc ? q.OrderBy(x => x.CreatedAt) : q.OrderByDescending(x => x.CreatedAt),
            _ => Asc ? q.OrderBy(x => x.EndDate) : q.OrderByDescending(x => x.EndDate)
        };
        var result = await sorted.ThenBy(x => x.Id).Skip(f.Offset()).Take(f.PageSize).Select(x => new MemberRow(
            x.Id,
            x.Name,
            x.PricingSchemeId,
            x.PricingScheme.Name,
            x.VehicleNumber,
            EF.Functions.AtTimeZone(x.CreatedAt, "Egypt Standard Time"),
            EF.Functions.AtTimeZone(x.EndDate, "Egypt Standard Time"),
            x.EndDate <= local ? "Expired" : x.CreatedAt > local ? "Upcoming" : "Active")).ToListAsync(ct);
        if (id == null) return Reply(result, await q.CountAsync(ct));
        if (result.Count == 0) return null;
        nav["vehiclesInside"] = Link("Tickets", new TicketFilters(View: "Inside", MembershipId: id));
        nav["history"] = Link("Memberships", new MembershipFilters(View: "History", MembershipId: id));
        nav["payments"] = Link("Payments", new MoneyFilters(MembershipId: id));
        nav["settlements"] = Link("Settlements", new MoneyFilters(MembershipId: id));
        nav["tickets"] = Link("Tickets", new TicketFilters(MembershipId: id));
        nav["inside"] = Link("Tickets", new TicketFilters(View: "Inside", MembershipId: id));
        warnings.Add("OnlyPersistedMembershipLinksIncluded");
        return Reply(new MemberDetail(result.Single(), await SessionView("Inside").CountAsync(x => x.MembershipId == id, ct)));
    }
}
