using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{


    private async Task<DashboardResponse> FinanceChart()
    {
        quality = await Quality(MoneyRows(false, start, end), MoneyRows(false, null, null));
        nav["excludedUndatedAllDates"] = Link("Payments", Dimensions() with { Undated = true });
        var previous = PreviousStart();
        var payments = await MoneyRows(false, previous, end)
            .GroupBy(x => new { Hour = x.ConfirmedAtUtc < start ? -1 : EF.Functions.DateDiffHour(start, x.ConfirmedAtUtc!.Value), x.Category })
            .Select(g => new { g.Key, Total = g.Sum(x => x.Amount) }).ToListAsync(ct);
        var settled = await MoneyRows(true, previous, end)
            .GroupBy(x => x.SettledAtUtc < start ? -1 : EF.Functions.DateDiffHour(start, x.SettledAtUtc!.Value))
            .Select(g => new { g.Key, Total = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Total, ct);
        var paid = payments.ToDictionary(x => (x.Key.Hour, x.Key.Category), x => x.Total);
        RevenueSeries Series(int[] indices)
        {
            decimal Sum(PaymentCategory category) => indices.Sum(i => paid.GetValueOrDefault((i, category)));
            return new(Sum(PaymentCategory.Base), Sum(PaymentCategory.Sanction), Sum(PaymentCategory.Membership),
                indices.Sum(i => settled.GetValueOrDefault(i)));
        }
        var current = Hours(start, end);
        var before = Series([-1]);
        var after = Series(current.Select(x => x.Index).ToArray());
        var points = Buckets(current).Select(bucket =>
        {
            var a = bucket[0].Start;
            var b = bucket[^1].End;
            return new FinancePoint(
                a,
                b,
                Series(bucket.Select(x => x.Index).ToArray()),
                MoneyLink(false, a, b),
                MoneyLink(true, a, b),
                Enum.GetValues<PaymentCategory>()
                    .Where(Supports)
                    .Select(c => new CategoryLink(c, MoneyLink(false, a, b, c))));
        }).ToArray();
        foreach (var category in Enum.GetValues<PaymentCategory>().Where(Supports))
        {
            nav[$"previous.{category}"] = MoneyLink(false, previous, start, category);
            nav[$"current.{category}"] = MoneyLink(false, start, end, category);
        }
        nav["previousPayments"] = MoneyLink(false, previous, start);
        nav["previousSettlements"] = MoneyLink(true, previous, start);
        nav["payments"] = MoneyLink(false, start, end);
        nav["settlements"] = MoneyLink(true, start, end);
        return Reply(new FinanceSeries(
            Granularity(),
            points,
            new RevenueComparison(
                Compare(after.BaseRevenue, before.BaseRevenue),
                Compare(after.SanctionRevenue, before.SanctionRevenue),
                Compare(after.MembershipRevenue, before.MembershipRevenue),
                Compare(after.TotalConfirmedRevenue, before.TotalConfirmedRevenue),
                Compare(after.Settlements, before.Settlements))));
    }

    private async Task<DashboardResponse> MembershipChart()
    {
        var plans = await Rows<PricingScheme>().Where(x => x.Type == PricingSchemeType.Subscription)
            .OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new { x.Id, x.Name }).ToListAsync(ct);
        var active = await MemberView("Active").GroupBy(x => x.PricingSchemeId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var events = await Lifecycle().GroupBy(x => new { x.PricingSchemeId, x.Action })
            .Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var fees = await MoneyRows(false, start, end).Where(x => x.Category == PaymentCategory.Membership && x.PricingSchemeId != null)
            .GroupBy(x => x.PricingSchemeId!.Value).Select(g => new { g.Key, Amount = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var hours = await Lifecycle().GroupBy(x => new { Hour = EF.Functions.DateDiffHour(start, x.PerformedAtUtc), x.Action })
            .Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var lookup = hours.ToDictionary(x => (x.Key.Hour, x.Key.Action), x => x.N);
        var breakdown = plans.Select(plan => new PlanActivity(
            plan.Id,
            plan.Name,
            active.GetValueOrDefault(plan.Id),
            Link("Memberships", new MembershipFilters(PricingSchemeId: plan.Id, View: "Active")),
            Enum.GetValues<MembershipAction>().Select(action => new LifecycleCount(
                action,
                events.SingleOrDefault(x => x.Key.PricingSchemeId == plan.Id && x.Key.Action == action)?.N ?? 0,
                Link("Memberships", new MembershipFilters(PricingSchemeId: plan.Id, View: action.ToString(), FromUtc: start, ToUtc: end)))),
            fees.GetValueOrDefault(plan.Id),
            Link("Payments", new MoneyFilters(PricingSchemeId: plan.Id,
                FromUtc: start,
                ToUtc: end,
                PaymentCategory: PaymentCategory.Membership))));
        var points = Buckets(Hours(start, end)).Select(bucket => new MembershipPoint(
            bucket[0].Start,
            bucket[^1].End,
            Enum.GetValues<MembershipAction>().Select(action => new LifecycleCount(
                action,
                bucket.Sum(h => lookup.GetValueOrDefault((h.Index, action))),
                Link("Memberships", new MembershipFilters(View: action.ToString(), FromUtc: bucket[0].Start, ToUtc: bucket[^1].End)))))).ToArray();
        var subscriberEntries = await TrafficRows("ConfirmedEntries", start, end).CountAsync(x => x.CustomerType == CustomerKind.Subscriber, ct);
        var subscriberExits = await TrafficRows("CompletedExits", start, end).CountAsync(x => x.CustomerType == CustomerKind.Subscriber, ct);
        var subscribersInside = await SessionView("Inside").CountAsync(x => x.CustomerType == CustomerKind.Subscriber, ct);
        nav["subscriberEntries"] = Movements("ConfirmedEntries", start, end, CustomerKind.Subscriber);
        nav["subscriberExits"] = Movements("CompletedExits", start, end, CustomerKind.Subscriber);
        nav["subscribersInside"] = TicketView("Inside", CustomerKind.Subscriber);
        warnings.Add("NoPersistedExpirationEvents");
        return Reply(new MembershipAnalyticsData(
            Granularity(),
            breakdown,
            points,
            subscriberEntries,
            subscriberExits,
            subscribersInside,
            (int?)null));
    }
}
