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

    private IQueryable<TicketSession> Sessions(DateTime? at = null) => ParkingSessions.Query(db, now, at);

    // Share the live predicates between the grouped Overview read and its paged drill-downs.
    private sealed class LiveSession
    {
        public required TicketSession Row { get; init; }
        public bool Active { get; init; }
        public bool Unconfirmed { get; init; }
        public bool Overnight { get; init; }
        public bool Expired { get; init; }
        public bool LongStay { get; init; }
    }

    private IQueryable<LiveSession> LiveSessions()
    {
        var midnight = clock.StartOfDayUtc(today);
        return Sessions().Where(x => x.RecordType != "ArchivedTicket").Select(x => new LiveSession
        {
            Row = x,
            Active = x.RecordType == "Ticket",
            Unconfirmed = x.LifecycleStatus == "Unconfirmed",
            Overnight = x.Inside && x.EntryConfirmedAtUtc < midnight,
            Expired = x.Inside && x.ValidExitDate < today,
            LongStay = x.Inside && x.DurationMinutes >= settings.LongStayMinutes
        });
    }

    private IQueryable<TicketSession> SessionView(string view, DateTime? at = null)
    {
        var q = Sessions(at);
        return view switch
        {
            "All" => q.Where(x => x.RecordType != "PendingEntryRequest"),
            "Inside" when at.HasValue => q.Where(x => x.EntryConfirmedAtUtc <= at &&
                (x.ExitConfirmedAtUtc == null || x.ExitConfirmedAtUtc > at)),
            "Inside" => ParkingSessions.Inside(db, now),
            "Active" => LiveSessions().Where(x => x.Active).Select(x => x.Row),
            "Unconfirmed" => LiveSessions().Where(x => x.Unconfirmed).Select(x => x.Row),
            "Issued" => q.Where(x => x.IssuedAtUtc != null),
            "ConfirmedEntries" => q.Where(x => x.EntryConfirmedAtUtc != null),
            "CompletedExits" => q.Where(x => x.RecordType == "ArchivedTicket" && x.ExitConfirmedAtUtc != null),
            "Overnight" => LiveSessions().Where(x => x.Overnight).Select(x => x.Row),
            "ExpiredExitValidity" => LiveSessions().Where(x => x.Expired).Select(x => x.Row),
            "LongStay" => LiveSessions().Where(x => x.LongStay).Select(x => x.Row),
            "PendingExit" or "ExitAwaitingArchive" => LiveSessions().Where(x => x.Row.LifecycleStatus == view).Select(x => x.Row),
            _ => throw new InvalidDashboardFilter("Unknown ticket view.")
        };
    }

    private IQueryable<TicketSession> TrafficRows(string view, DateTime a, DateTime b)
    {
        var q = SessionView(view);
        if (f.CustomerType.HasValue) q = q.Where(x => x.CustomerType == f.CustomerType);
        if (f.GateId.HasValue) q = view == "CompletedExits" ? q.Where(x => x.ExitGateId == f.GateId)
            : q.Where(x => x.EntryGateId == f.GateId);
        return view switch
        {
            "Issued" => q.Where(x => x.IssuedAtUtc >= a && x.IssuedAtUtc < b),
            "CompletedExits" => q.Where(x => x.ExitConfirmedAtUtc >= a && x.ExitConfirmedAtUtc < b),
            _ => q.Where(x => x.EntryConfirmedAtUtc >= a && x.EntryConfirmedAtUtc < b)
        };
    }

    private IQueryable<TicketSession> FilteredSessions()
    {
        var view = f.View ?? "All";
        var eventView = view is "ConfirmedEntries" or "CompletedExits" or "Issued";
        Check((!Dated && f.HourOfDay == null && f.Weekday == null || eventView) &&
            (f.GateId == null ? f.GateRole == null : eventView ? f.GateRole == null : f.GateRole != null) &&
            (f.AsOfUtc == null || view == "Inside" && f.AsOfUtc <= now && !Dated && f.AsOfUtc.Value.Year >= 1901),
            "Use a movement view for dates, an explicit gateRole for other gate filters and Inside for asOfUtc.");
        var q = eventView ? TrafficRows(view, start, end) : SessionView(view, f.AsOfUtc?.UtcDateTime);
        if (eventView) scope = "Period";
        if (f.EnteredBeforeUtc is { } before)
        {
            Check(view == "Inside" && f.AsOfUtc == null, "enteredBeforeUtc applies to vehicles currently inside.");
            var cutoff = before.UtcDateTime;
            q = q.Where(x => x.EntryConfirmedAtUtc < cutoff);
        }
        if (f.MissingIssuance.HasValue)
        {
            Check(view == "ConfirmedEntries", "Missing issuance evidence applies to confirmed entries.");
            q = q.Where(x => x.RecordType != "PendingEntryRequest" && (x.IssuedAtUtc == null) == f.MissingIssuance);
        }
        if (f.AsOfUtc != null)
        {
            scope = "AsOf";
            Check(f.BasePaymentStatus == null && f.SettlementStatus == null && f.CashierId == null &&
                f.GateRole is null or GateRole.Entry, "Historical occupancy supports entry evidence only.");
        }
        if (f.TicketId != null) q = q.Where(x => x.TicketId == f.TicketId);
        if (f.MembershipId != null) q = q.Where(x => x.MembershipId == f.MembershipId);
        if (f.CustomerType != null) q = q.Where(x => x.CustomerType == f.CustomerType);
        if (f.GateRole == GateRole.Entry) q = q.Where(x => x.EntryGateId == f.GateId);
        if (f.GateRole == GateRole.Exit) q = q.Where(x => x.ExitGateId == f.GateId);
        if (f.GateRole == GateRole.Payment) q = q.Where(x => x.BasePaymentGateId == f.GateId);
        if (f.CashierId != null) q = q.Where(x => x.BasePaymentCashierId == f.CashierId);
        if (f.BasePaymentStatus != null) q = q.Where(x => x.BasePaymentStatus == f.BasePaymentStatus);
        if (f.SettlementStatus != null)
        {
            var bases = Payments().Where(x => x.Category == PaymentCategory.Base && x.SettlementStatus == f.SettlementStatus);
            q = q.Where(x => bases.Any(payment => payment.SourceRecordId == x.TicketId));
        }
        if (f.InvalidDuration.HasValue) q = q.Where(x => (x.DurationMinutes == null) == f.InvalidDuration);
        if (f.LegacyDuration.HasValue) q = q.Where(x => (x.LegacyEntry || x.LegacyExit) == f.LegacyDuration);
        if (f.MinimumDurationMinutes != null) q = q.Where(x => x.DurationMinutes >= f.MinimumDurationMinutes);
        if (f.MaximumDurationMinutes != null) q = q.Where(x => x.DurationMinutes < f.MaximumDurationMinutes);
        if (f.HourOfDay != null || f.Weekday != null)
        {
            var sunday = new DateTime(1900, 1, 7);
            var timed = q.Select(x => new
            {
                Row = x,
                Local =
                (view == "Issued" ? x.IssueLocal : view == "CompletedExits" ? x.ExitLocal : x.EntryLocal)!.Value
            });
            if (f.HourOfDay != null) timed = timed.Where(x => x.Local.Hour == f.HourOfDay);
            if (f.Weekday != null) timed = timed.Where(x => EF.Functions.DateDiffDay(sunday, x.Local) % 7 == (int)f.Weekday);
            q = timed.Select(x => x.Row);
        }
        if (f.Search?.Trim() is { Length: > 0 } term)
        {
            Guid.TryParse(term, out var key);
            var plate = VehicleNumberNormalizer.NormalizeForComparison(term);
            q = q.Where(x => x.TicketId == key || x.TicketCode == term || x.CardNumber == term ||
                VehicleNumberComparison.NormalizeStoredValue(x.VehicleNumber)!.Contains(plate));
        }
        return q;
    }
}
