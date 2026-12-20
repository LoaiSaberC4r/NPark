using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private sealed record RevenueSeries(decimal BaseRevenue, decimal SanctionRevenue, decimal MembershipRevenue, decimal Settlements)
    {
        public decimal TotalConfirmedRevenue => BaseRevenue + SanctionRevenue + MembershipRevenue;
    }

    private async Task<DashboardResponse> FinanceChart()
    {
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
            return new
            {
                fromUtc = a,
                toUtc = b,
                values = Series(bucket.Select(x => x.Index).ToArray()),
                payments = MoneyLink(false, a, b),
                settlements = MoneyLink(true, a, b),
                categories = Enum.GetValues<PaymentCategory>()
                    .Where(c => f.PaymentCategory == null || f.PaymentCategory == c)
                    .Select(c => new { category = c, drillDown = MoneyLink(false, a, b, c) })
            };
        }).ToArray();
        nav["previousPayments"] = MoneyLink(false, previous, start);
        nav["previousSettlements"] = MoneyLink(true, previous, start);
        nav["payments"] = MoneyLink(false, start, end);
        nav["settlements"] = MoneyLink(true, start, end);
        return Reply(new
        {
            granularity = Granularity(),
            points,
            comparison = new
            {
                baseRevenue = Compare(after.BaseRevenue, before.BaseRevenue),
                sanctionRevenue = Compare(after.SanctionRevenue, before.SanctionRevenue),
                membershipRevenue = Compare(after.MembershipRevenue, before.MembershipRevenue),
                totalConfirmedRevenue = Compare(after.TotalConfirmedRevenue, before.TotalConfirmedRevenue),
                settlements = Compare(after.Settlements, before.Settlements)
            }
        });
    }

    private async Task<DashboardResponse> MembershipChart()
    {
        var plans = await Rows<PricingScheme>().Where(x => x.Type == PricingSchemeType.Subscription)
            .OrderBy(x => x.Name).ThenBy(x => x.Id).Select(x => new { x.Id, x.Name }).ToListAsync(ct);
        var active = await MemberView("Active").GroupBy(x => x.PricingSchemeId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var events = await Lifecycle().GroupBy(x => new { x.PricingSchemeId, x.Action })
            .Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var fees = await Rows<MembershipTransaction>().Where(x => x.PaymentConfirmedAtUtc >= start && x.PaymentConfirmedAtUtc < end)
            .GroupBy(x => x.History.PricingSchemeId).Select(g => new { g.Key, Amount = g.Sum(x => x.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var hours = await Lifecycle().GroupBy(x => new { Hour = EF.Functions.DateDiffHour(start, x.PerformedAtUtc), x.Action })
            .Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        var lookup = hours.ToDictionary(x => (x.Key.Hour, x.Key.Action), x => x.N);
        var breakdown = plans.Select(plan => new
        {
            pricingSchemeId = plan.Id,
            plan.Name,
            active = active.GetValueOrDefault(plan.Id),
            activeDrillDown = Link("Memberships", new { pricingSchemeId = plan.Id, view = "Active" }),
            lifecycle = Enum.GetValues<MembershipAction>().Select(action => new
            {
                action,
                count = events.SingleOrDefault(x => x.Key.PricingSchemeId == plan.Id && x.Key.Action == action)?.N ?? 0,
                drillDown = Link("Memberships", new { pricingSchemeId = plan.Id, view = action.ToString(), fromUtc = start, toUtc = end })
            }),
            confirmedRevenue = fees.GetValueOrDefault(plan.Id),
            payments = Link("Payments", new { pricingSchemeId = plan.Id, fromUtc = start, toUtc = end, paymentCategory = "Membership" })
        });
        var points = Buckets(Hours(start, end)).Select(bucket => new
        {
            fromUtc = bucket[0].Start,
            toUtc = bucket[^1].End,
            lifecycle = Enum.GetValues<MembershipAction>().Select(action => new
            {
                action,
                count = bucket.Sum(h => lookup.GetValueOrDefault((h.Index, action))),
                drillDown = Link("Memberships", new { view = action.ToString(), fromUtc = bucket[0].Start, toUtc = bucket[^1].End })
            })
        }).ToArray();
        var subscriberEntries = await TrafficRows("ConfirmedEntries", start, end).CountAsync(x => x.CustomerType == CustomerKind.Subscriber, ct);
        var subscriberExits = await TrafficRows("CompletedExits", start, end).CountAsync(x => x.CustomerType == CustomerKind.Subscriber, ct);
        var subscribersInside = await SessionView("Inside").CountAsync(x => x.CustomerType == CustomerKind.Subscriber, ct);
        nav["subscriberEntries"] = Movements("ConfirmedEntries", start, end, CustomerKind.Subscriber);
        nav["subscriberExits"] = Movements("CompletedExits", start, end, CustomerKind.Subscriber);
        nav["subscribersInside"] = TicketView("Inside", CustomerKind.Subscriber);
        warnings.Add("NoPersistedExpirationEvents");
        return Reply(new
        {
            granularity = Granularity(),
            breakdown,
            points,
            subscriberEntries,
            subscriberExits,
            subscribersInside,
            expirationTrend = (int?)null
        });
    }
}
