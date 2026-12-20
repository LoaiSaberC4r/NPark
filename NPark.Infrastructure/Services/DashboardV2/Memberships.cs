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
            nav[view] = Link("Memberships", new { view });
        }
        var inside = await SessionView("Inside").CountAsync(x => x.CustomerType == CustomerKind.Subscriber, ct);
        nav["subscriberVehiclesInside"] = TicketView("Inside", CustomerKind.Subscriber);
        var events = await Lifecycle().GroupBy(x => x.Action).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var fees = await Rows<MembershipTransaction>().Where(x => x.PaymentConfirmedAtUtc >= start && x.PaymentConfirmedAtUtc < end)
            .GroupBy(x => x.TransactionType).Select(g => new { g.Key, Total = g.Sum(x => x.Amount) }).ToListAsync(ct);
        nav["membershipRevenue"] = MoneyLink(false, start, end, PaymentCategory.Membership);
        warnings.Add("NoPersistedExpirationEvents");
        if (await Rows<ParkingMemberships>().AnyAsync(x => !Rows<MembershipHistory>().Any(h =>
            h.MembershipId == x.Id && h.Action == MembershipAction.Creation), ct)) warnings.Add("IncompleteCreationHistory");
        var period = Enum.GetValues<MembershipAction>().Select(action => new
        {
            action,
            count = events.SingleOrDefault(x => x.Key == action)?.N ?? 0,
            revenue = fees.SingleOrDefault(x => x.Key == action)?.Total ?? 0,
            drillDown = Link("Memberships", new { view = action.ToString(), fromUtc = start, toUtc = end }),
            payments = MoneyLink(false, start, end, PaymentCategory.Membership, action: action)
        });
        return Reply(new
        {
            live = new { memberships = totals, subscriberVehiclesInside = inside },
            period = new { lifecycle = period, membershipRevenue = fees.Sum(x => x.Total), expirationEvents = (int?)null }
        });
    }

    private async Task<DashboardResponse?> Memberships(Guid? id)
    {
        var view = f.View ?? "All";
        var term = f.Search?.Trim();
        var plate = VehicleNumberNormalizer.NormalizeForComparison(term);
        if (view is "Creation" or "Renewal" or "History")
        {
            Sort("date");
            scope = Dated || view != "History" ? "Period" : "Live";
            var events = scope == "Live" ? Rows<MembershipHistory>() : Lifecycle();
            if (view != "History")
            {
                var action = Parse<MembershipAction>(view);
                events = events.Where(x => x.Action == action);
            }
            if (f.MembershipId != null) events = events.Where(x => x.MembershipId == f.MembershipId);
            if (f.PricingSchemeId != null) events = events.Where(x => x.PricingSchemeId == f.PricingSchemeId);
            if (!string.IsNullOrEmpty(term)) events = events.Where(x => x.MemberName.Contains(term));
            var ordered = Asc ? events.OrderBy(x => x.PerformedAtUtc) : events.OrderByDescending(x => x.PerformedAtUtc);
            var rows = await ordered.ThenBy(x => x.Id).Skip(f.Offset()).Take(f.PageSize).Select(x => new
            {
                x.Id,
                x.MembershipId,
                x.Action,
                x.PricingSchemeId,
                x.PricingSchemeName,
                x.PerformedAtUtc,
                x.PerformedByUserId,
                periodStart = EF.Functions.AtTimeZone(x.PeriodStartDate, "Egypt Standard Time"),
                endDate = EF.Functions.AtTimeZone(x.NewEndDate, "Egypt Standard Time"),
                paymentId = (Guid?)x.Payment!.Id,
                amount = (decimal?)x.Payment.Amount
            }).ToListAsync(ct);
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
        var result = await sorted.ThenBy(x => x.Id).Skip(f.Offset()).Take(f.PageSize).Select(x => new
        {
            x.Id,
            x.Name,
            x.PricingSchemeId,
            plan = x.PricingScheme.Name,
            x.VehicleNumber,
            createdAt = EF.Functions.AtTimeZone(x.CreatedAt, "Egypt Standard Time"),
            endDate = EF.Functions.AtTimeZone(x.EndDate, "Egypt Standard Time"),
            status = x.EndDate <= local ? "Expired" : x.CreatedAt > local ? "Upcoming" : "Active"
        }).ToListAsync(ct);
        if (id == null) return Reply(result, await q.CountAsync(ct));
        if (result.Count == 0) return null;
        nav["history"] = Link("Memberships", new { view = "History", membershipId = id });
        nav["payments"] = Link("Payments", new { membershipId = id });
        nav["settlements"] = Link("Settlements", new { membershipId = id });
        nav["tickets"] = Link("Tickets", new { membershipId = id });
        nav["inside"] = Link("Tickets", new { view = "Inside", membershipId = id });
        warnings.Add("OnlyPersistedMembershipLinksIncluded");
        return Reply(new { membership = result.Single(), vehiclesInside = await SessionView("Inside").CountAsync(x => x.MembershipId == id, ct) });
    }
}
