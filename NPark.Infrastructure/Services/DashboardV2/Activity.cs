using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private sealed class Fact
    {
        public string Kind { get; init; } = "";
        public DateTime? At { get; init; }
        public string Resource { get; init; } = "";
        public Guid Id { get; init; }
        public Guid? GateId { get; init; }
        public Guid? UserId { get; init; }
        public decimal? Amount { get; init; }
        public GateOperationStatus? Status { get; init; }
        public string Evidence { get; init; } = "";
        public PaymentCategory? Category { get; init; }
        public Guid? EventSourceId { get; init; }
        public string Key => $"{Kind}:{Category}:{EventSourceId ?? Id:N}";
        public DrillDown LinkToRecord() => Resource switch
        {
            "Payments" => Link("Payments", new MoneyFilters(SourceRecordId: Id, PaymentCategory: Category)),
            "Settlements" => Link("Settlements", new MoneyFilters(SettlementId: Id)),
            "Overview" or "Gates" or "ParkingConfiguration" => Link(Resource, new NavigationFilters()),
            _ => Detail(Resource, Id)
        };
    }

    private IQueryable<Fact> OperationFailures(IQueryable<GateOperation> ops) =>
        ops.Where(x => x.Status >= GateOperationStatus.Failed).Select(x => new Fact
        {
            Kind = x.Status == GateOperationStatus.Failed ? "GateFailed" : x.Status == GateOperationStatus.TimedOut ? "GateTimedOut" : "GateUnknown",
            At = x.AcknowledgedAtUtc ?? (x.ReconciledAtUtc == null ? x.ModifiedOnUtc : null),
            Resource = "GateOperation",
            Id = x.Id,
            EventSourceId = null,
            GateId = x.GateId,
            UserId = x.UserId,
            Amount = null,
            Status = x.Status,
            Evidence = x.AcknowledgedAtUtc != null ? "Ack" : "AuditStamp",
            Category = null
        });

    private async Task<DashboardResponse?> Activity(Guid? ticket)
    {
        Sort("occurredAtUtc");
        var timeline = ticket.HasValue;
        var requests = Rows<PendingEntryRequest>();
        var sessions = Sessions();
        var ops = Rows<GateOperation>();
        var paid = Payments();
        var settlements = SettlementLines();
        if (timeline)
        {
            if (!await SessionView("All").AnyAsync(x => x.TicketId == ticket, ct)) return null;
            requests = requests.Where(x => x.TicketId == ticket);
            sessions = sessions.Where(x => x.TicketId == ticket);
            ops = ops.Where(x => x.TicketIdSnapshot == ticket);
            paid = paid.Where(x => x.ReferenceId == ticket && x.Category != PaymentCategory.Membership);
            settlements = settlements.Where(x => x.ReferenceId == ticket && x.Category != PaymentCategory.Membership);
        }
        var events = requests.Select(x => new Fact
        {
            Kind = "EntryRequestCreated",
            At = x.CreatedAtUtc,
            Resource = "EntryRequest",
            Id = x.Id,
            EventSourceId = null,
            GateId = x.GateId,
            UserId = x.UserId,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        });
        events = events.Concat(sessions.Where(x => !x.LegacyEntry && x.RecordType != "PendingEntryRequest").Select(x => new Fact
        {
            Kind = "EntryConfirmed",
            At = x.EntryConfirmedAtUtc,
            Resource = "Ticket",
            Id = x.TicketId,
            EventSourceId = x.TicketId,
            GateId = x.EntryGateId,
            UserId = x.EntryEmployeeId,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        events = events.Concat(sessions.Where(x => x.RecordType == "PendingEntryRequest").Select(x => new Fact
        {
            Kind = "EntryConfirmed",
            At = x.EntryConfirmedAtUtc,
            Resource = "EntryRequest",
            Id = x.EntryRequestId!.Value,
            EventSourceId = x.TicketId,
            GateId = x.EntryGateId,
            UserId = x.EntryEmployeeId,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        events = events.Concat(sessions.Select(x => new Fact
        {
            Kind = "TicketIssued",
            At = x.IssuedAtUtc,
            Resource = "Ticket",
            Id = x.TicketId,
            EventSourceId = null,
            GateId = x.EntryGateId,
            UserId = x.EntryEmployeeId,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        events = events.Concat(sessions.Where(x => !x.LegacyExit).Select(x => new Fact
        {
            Kind = "ExitConfirmed",
            At = x.ExitConfirmedAtUtc,
            Resource = "Ticket",
            Id = x.TicketId,
            EventSourceId = null,
            GateId = x.ExitGateId,
            UserId = x.ExitEmployeeId,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        events = events.Concat(sessions.Select(x => new Fact
        {
            Kind = "TicketArchived",
            At = x.ArchivedAtUtc,
            Resource = "Ticket",
            Id = x.TicketId,
            EventSourceId = null,
            GateId = x.ExitGateId,
            UserId = x.ExitEmployeeId,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        events = events.Concat(paid.Select(x => new Fact
        {
            Kind = x.Category == PaymentCategory.Sanction ? "SanctionPaymentConfirmed" : "CustomerPaymentConfirmed",
            At = x.ConfirmedAtUtc,
            Resource = "Payments",
            Id = x.SourceRecordId,
            EventSourceId = null,
            GateId = x.PaymentGateId,
            UserId = x.CashierId,
            Amount = x.Amount,
            Status = null,
            Evidence = "Payment",
            Category = x.Category
        }));
        // A receipt can span more than one payment location. Preserve a single
        // event and omit the gate when no unique gate applies to all lines.
        var receipts = settlements.GroupBy(x => new { x.SettlementId, x.SettledAtUtc, x.SupervisorId })
            .Select(g => new
            {
                g.Key, Amount = g.Sum(x => x.Amount),
                GateId = g.Count(x => x.PaymentGateId == null) == 0 && g.Min(x => x.PaymentGateId) == g.Max(x => x.PaymentGateId)
                    ? g.Max(x => x.PaymentGateId) : null
            });
        events = events.Concat(receipts.Select(x => new Fact
        {
            Kind = "SupervisorSettlementCompleted",
            At = x.Key.SettledAtUtc,
            Resource = "Settlements",
            Id = x.Key.SettlementId!.Value,
            EventSourceId = null,
            GateId = x.GateId,
            UserId = x.Key.SupervisorId,
            Amount = x.Amount,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        events = events.Concat(OperationFailures(ops));
        if (!timeline)
        {
            events = events.Concat(Rows<MembershipHistory>().Select(x => new Fact
            {
                Kind = x.Action == MembershipAction.Creation ? "MembershipCreated" : "MembershipRenewed",
                At = x.PerformedAtUtc,
                Resource = "Membership",
                Id = x.MembershipId,
                EventSourceId = x.Id,
                GateId = null,
                UserId = x.PerformedByUserId,
                Amount = null,
                Status = null,
                Evidence = "Persisted",
                Category = null
            }));
            events = events.Where(x => x.At >= start && x.At < end);
        }
        else
        {
            events = events.Concat(ops.Select(x => new Fact
            {
                Kind = x.Type == GateOperationType.Exit ? "ExitAttempt" : "OperationCreated",
                At = x.CreatedAtUtc,
                Resource = "GateOperation",
                Id = x.Id,
                EventSourceId = null,
                GateId = x.GateId,
                UserId = x.UserId,
                Amount = null,
                Status = x.Status,
                Evidence = "Persisted",
                Category = null
            }));
            events = events.Concat(ops.Select(x => new Fact
            {
                Kind = "CommandPublished",
                At = x.PublishedAtUtc,
                Resource = "GateOperation",
                Id = x.Id,
                EventSourceId = null,
                GateId = x.GateId,
                UserId = x.UserId,
                Amount = null,
                Status = x.Status,
                Evidence = "Persisted",
                Category = null
            }));
            events = events.Concat(ops.Where(x => x.CompletionMode == GateOperationCompletionMode.Hardware && x.AckStatusCode != null).Select(x => new Fact
            {
                Kind = x.Type == GateOperationType.Exit ? "ExitAcknowledged" : "HardwareAcknowledged",
                At = x.AcknowledgedAtUtc,
                Resource = "GateOperation",
                Id = x.Id,
                EventSourceId = null,
                GateId = x.GateId,
                UserId = x.UserId,
                Amount = null,
                Status = x.Status,
                Evidence = "Persisted",
                Category = null
            }));
            events = events.Concat(ops.Where(x => x.CompletionMode == GateOperationCompletionMode.Software).Select(x => new Fact
            {
                Kind = "SoftwareExitCompleted",
                At = x.CompletedAtUtc,
                Resource = "GateOperation",
                Id = x.Id,
                EventSourceId = null,
                GateId = x.GateId,
                UserId = x.UserId,
                Amount = null,
                Status = x.Status,
                Evidence = "Persisted",
                Category = null
            }));
            events = events.Concat(Rows<TicketExceedTransaction>().Where(x => x.TicketIdSnapshot == ticket && x.PenaltyThroughDate != null && x.PaymentStatus == SanctionPaymentStatus.Confirmed).Select(x => new Fact
            {
                Kind = "ExitValidityRenewed",
                At = x.PaymentConfirmedAtUtc,
                Resource = "Payments",
                Id = x.Id,
                EventSourceId = null,
                GateId = x.PaymentGateId,
                UserId = x.PaymentCashierId,
                Amount = null,
                Status = null,
                Evidence = "PenaltyCoverage",
                Category = PaymentCategory.Sanction
            }));
            events = events.Where(x => x.At != null);
        }
        var sorted = Asc || timeline && f.SortDirection == null ? events.OrderBy(x => x.At) : events.OrderByDescending(x => x.At);
        var rows = await sorted.ThenBy(x => x.Kind).ThenBy(x => x.Category).ThenBy(x => x.Id).ThenBy(x => x.EventSourceId)
            .Skip(f.Offset()).Take(f.PageSize).ToListAsync(ct);
        warnings.Add("OnlyTimestampedEventsIncluded");
        return Reply(rows.Select(x => new DashboardEvent(
            x.Key + ":" + x.At!.Value.Ticks,
            x.Kind,
            x.At,
            x.Resource,
            x.Id,
            x.GateId,
            x.UserId,
            x.Status,
            x.Evidence,
            x.Amount,
            x.Amount.HasValue ? "EGP" : null,
            timeline && x.Resource == "Settlements"
                ? Link("Settlements", new MoneyFilters(SettlementId: x.Id, TicketId: ticket))
                : x.LinkToRecord())), await events.CountAsync(ct));
    }
}
