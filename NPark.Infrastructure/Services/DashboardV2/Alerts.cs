using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private async Task<DashboardResponse> Alerts()
    {
        Sort("occurredAtUtc");
        var operations = Outcomes(start, end);
        var delay = now.AddSeconds(-settings.CompletionDelaySeconds);
        var delayed = Rows<GateOperation>().Where(x => x.Status == GateOperationStatus.Acknowledged &&
            x.AckStatusCode == 0 && x.AcknowledgedAtUtc < delay &&
            (x.Type == GateOperationType.Entry || x.Type == GateOperationType.Exit));
        var faults = OperationFailures(operations);
        var ackDue = now.AddSeconds(-gateOptions.Value.AckTimeoutSeconds);
        var dispatchDue = now.AddSeconds(-gateOptions.Value.DispatchWaitTimeoutSeconds);
        var overdue = OperationView(Rows<GateOperation>(), "Pending")
            .Where(x => x.CompletionMode == GateOperationCompletionMode.Hardware &&
                ((x.PublishedAtUtc ?? x.DispatchStartedAtUtc) <= ackDue ||
                 x.DispatchStartedAtUtc == null && x.CreatedAtUtc <= dispatchDue));
        faults = faults.Concat(overdue.Select(x => new Fact
        {
            Kind = "OperationOverdue",
            At = null,
            Resource = "GateOperation",
            Id = x.Id,
            EventSourceId = null,
            GateId = x.GateId,
            UserId = x.UserId,
            Amount = null,
            Status = x.Status,
            Evidence = "Deadline",
            Category = null
        }));
        var repeated = operations.Where(x => x.Status == GateOperationStatus.Failed || x.Status == GateOperationStatus.TimedOut)
            .GroupBy(x => x.GateId).Where(g => g.Count() >= settings.RepeatedFailures)
            .Select(g => new { GateId = g.Key, At = g.Max(x => x.AcknowledgedAtUtc ?? x.ModifiedOnUtc) });
        faults = faults.Concat(repeated.Select(x => new Fact
        {
            Kind = "RepeatedFailures",
            At = x.At,
            Resource = "Gate",
            Id = x.GateId,
            EventSourceId = null,
            GateId = x.GateId,
            UserId = null,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        faults = faults.Concat(delayed.Select(x => new Fact
        {
            Kind = x.Type == GateOperationType.Entry ? "EntryCompletionDelayed" : "ExitArchiveDelayed",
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
        faults = faults.Concat(RequestView("PaidUnissued").Select(x => new Fact
        {
            Kind = "PaidUnissued",
            At = x.PaymentConfirmedAtUtc,
            Resource = "EntryRequest",
            Id = x.Id,
            EventSourceId = null,
            GateId = x.GateId,
            UserId = x.UserId,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        faults = faults.Concat(SessionView("ExpiredExitValidity").Select(x => new Fact
        {
            Kind = "ExpiredExitValidity",
            At = null,
            Resource = "Ticket",
            Id = x.TicketId,
            EventSourceId = null,
            GateId = x.EntryGateId,
            UserId = null,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        faults = faults.Concat(SessionView("LongStay").Where(x => x.RecordType != "PendingEntryRequest").Select(x => new Fact
        {
            Kind = "LongStay",
            At = x.EntryConfirmedAtUtc!.Value.AddMinutes(settings.LongStayMinutes),
            Resource = "Ticket",
            Id = x.TicketId,
            EventSourceId = null,
            GateId = x.EntryGateId,
            UserId = null,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        faults = faults.Concat(SessionView("LongStay").Where(x => x.RecordType == "PendingEntryRequest").Select(x => new Fact
        {
            Kind = "LongStay",
            At = x.EntryConfirmedAtUtc!.Value.AddMinutes(settings.LongStayMinutes),
            Resource = "EntryRequest",
            Id = x.EntryRequestId!.Value,
            EventSourceId = null,
            GateId = x.EntryGateId,
            UserId = null,
            Amount = null,
            Status = null,
            Evidence = "Persisted",
            Category = null
        }));
        faults = faults.Concat(Payments().Where(x => x.Ambiguous || x.Unattributed || x.SettlementStatus == SettlementState.Unresolved).Select(x => new Fact
        {
            Kind = "AttributionReview",
            At = x.ConfirmedAtUtc,
            Resource = "Payments",
            Id = x.SourceRecordId,
            EventSourceId = null,
            GateId = x.PaymentGateId,
            UserId = x.CashierId,
            Amount = null,
            Status = null,
            Evidence = "Payment",
            Category = x.Category
        }));
        var system = new List<Fact>();
        var capacity = await CapacityNow(await SessionView("Inside").CountAsync(ct));
        if (capacity.CapacityStatus != "Available")
            system.Add(new() { Kind = capacity.CapacityStatus, Resource = "ParkingConfiguration" });
        system.Add(new() { Kind = "AdmissionCapacityUnavailable", Resource = "Overview" });
        if (!broker.Ready) system.Add(new() { Kind = "MqttAckDisconnected", Resource = "Gates" });
        var controllers = await Rows<ParkingGate>().Select(x => new { x.Id, x.ControlIp }).ToListAsync(ct);
        var acks = await Rows<GateOperation>().Where(x => x.CompletionMode == GateOperationCompletionMode.Hardware &&
            x.AckStatusCode != null && x.AcknowledgedAtUtc != null).GroupBy(x => new { x.GateId, x.ControllerId })
            .Select(g => new { g.Key, Last = g.Max(x => x.AcknowledgedAtUtc) }).ToListAsync(ct);
        foreach (var g in controllers.OrderBy(x => x.Id))
        {
            int? controller = ushort.TryParse(g.ControlIp, out var parsed) && parsed > 0 && parsed.ToString() == g.ControlIp ? parsed : null;
            var last = acks.SingleOrDefault(x => x.Key.GateId == g.Id && x.Key.ControllerId == controller)?.Last;
            var health = Health(controller, last);
            if (health != "Unknown" || last == null)
                system.Add(new() { Kind = "Controller" + health, Resource = "Gate", Id = g.Id, GateId = g.Id });
        }
        var count = await faults.CountAsync(ct);
        var sorted = Asc ? faults.OrderBy(x => x.At) : faults.OrderByDescending(x => x.At);
        var page = system.Skip(f.Offset()).Take(f.PageSize).ToList();
        if (page.Count < f.PageSize)
            page.AddRange(await sorted.ThenBy(x => x.Kind).ThenBy(x => x.Category).ThenBy(x => x.Id).ThenBy(x => x.EventSourceId)
                .Skip(Math.Max(0, f.Offset() - system.Count)).Take(f.PageSize - page.Count).ToListAsync(ct));
        return Reply(page.Select(x => new
        {
            alertId = x.Key,
            alertType = x.Kind,
            title = System.Text.RegularExpressions.Regex.Replace(x.Kind, "(?<!^)[A-Z]", " $0"),
            severity = x.Kind is "Full" or "OverCapacity" or "MqttAckDisconnected" or "AttributionReview" ? "Critical" : "Warning",
            reasonCode = x.Kind,
            occurredAtUtc = x.At,
            detectedAtUtc = now,
            relatedEntityType = x.Resource,
            relatedEntityId = x.Id == Guid.Empty ? (Guid?)null : x.Id,
            classification = x.Kind is "GateFailed" or "GateTimedOut" or "GateUnknown" or "RepeatedFailures" ? "Historical" : "Current",
            drillDown = x.Kind == "RepeatedFailures" ? Link("Gate", new { fromUtc = start, toUtc = end }, x.Id) : x.LinkToRecord()
        }), count + system.Count);
    }
}
