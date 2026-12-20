using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;
using NPark.Domain.Enums;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{

    private IQueryable<GateOperation> Outcomes(DateTime from, DateTime to) =>
        Rows<GateOperation>().Where(o => o.Status != GateOperationStatus.Pending && o.Status != GateOperationStatus.Published)
            .Where(o => (o.CompletedAtUtc ?? o.AcknowledgedAtUtc ?? (o.ReconciledAtUtc == null ? o.ModifiedOnUtc : null)) >= from &&
                (o.CompletedAtUtc ?? o.AcknowledgedAtUtc ?? (o.ReconciledAtUtc == null ? o.ModifiedOnUtc : null)) < to);

    private IQueryable<GateOperation> OperationView(IQueryable<GateOperation> q, string? view) => view switch
    {
        null or "All" => q,
        "Pending" => q.Where(o => o.Status == GateOperationStatus.Pending || o.Status == GateOperationStatus.Published),
        "PendingExit" or "ExitAwaitingArchive" => q.Join(SessionView(view), o => (Guid?)o.Id,
            session => session.ExitOperationId, (operation, _) => operation),
        "HardwareOutcomes" => q.Where(o => o.CompletionMode == GateOperationCompletionMode.Hardware &&
            (o.Status == GateOperationStatus.Failed || o.Status == GateOperationStatus.TimedOut ||
             (o.Status == GateOperationStatus.Acknowledged || o.Status == GateOperationStatus.Completed) && o.AckStatusCode == 0)),
        "Latency" => q.Where(o => o.CompletionMode == GateOperationCompletionMode.Hardware &&
            o.AcknowledgedAtUtc >= o.DispatchStartedAtUtc && o.AckStatusCode != null),
        _ => throw new InvalidDashboardFilter("Unknown operation view.")
    };

    private async Task<DashboardResponse?> Gates(Guid? id)
    {
        var configured = await Rows<ParkingGate>().Where(x => id == null || x.Id == id).OrderBy(x => x.GateNumber)
            .ThenBy(x => x.Id).Select(x => new
            {
                x.Id,
                x.GateNumber,
                x.GateType,
                x.ControlIp,
                x.IsOccupied,
                x.IsAssigned,
                x.HasScanner,
                x.ParkingSystemConfigurationId
            }).ToListAsync(ct);
        if (id != null && configured.Count == 0) return null;
        var all = Rows<GateOperation>().Where(x => id == null || x.GateId == id);
        var evidence = await all.Where(x => x.CompletionMode == GateOperationCompletionMode.Hardware &&
            x.AcknowledgedAtUtc != null && x.AckStatusCode != null).GroupBy(x => new { x.GateId, x.ControllerId })
            .Select(g => new
            {
                g.Key,
                Last = g.Max(x => x.AcknowledgedAtUtc),
                Success = g.Max(x => x.AckStatusCode == 0 ? x.AcknowledgedAtUtc : null)
            }).ToListAsync(ct);
        var active = await all.Where(x => x.ReservedControllerId != null || x.ReservedTicketId != null)
            .GroupBy(x => x.GateId).Select(g => new
            {
                g.Key,
                Count = g.Count(),
                Controller = g.Count(x => x.ReservedControllerId != null),
                Current = g.OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id)
                    .Select(x => new { x.Id, x.Status, x.Type, x.CreatedAtUtc }).First()
            }).ToDictionaryAsync(x => x.Key, ct);
        var outcomes = Outcomes(start, end).Where(x => id == null || x.GateId == id);
        var summary = await outcomes.GroupBy(x => new { x.GateId, x.Status }).Select(g => new
        { g.Key, N = g.Count() }).ToListAsync(ct);
        var hardware = await OperationView(outcomes, "HardwareOutcomes").GroupBy(x => x.GateId)
            .Select(g => new { g.Key, Total = g.Count(), Success = g.Count(x => x.AckStatusCode == 0) }).ToDictionaryAsync(x => x.Key, ct);
        var latency = await OperationView(outcomes, "Latency").GroupBy(x => x.GateId)
            .Select(g => new
            {
                g.Key,
                N = g.Count(),
                Average = g.Average(x => (double?)EF.Functions.DateDiffMillisecond(x.DispatchStartedAtUtc, x.AcknowledgedAtUtc)),
                Max = g.Max(x => EF.Functions.DateDiffMillisecond(x.DispatchStartedAtUtc, x.AcknowledgedAtUtc))
            })
            .ToDictionaryAsync(x => x.Key, ct);
        var entries = await TrafficRows("ConfirmedEntries", start, end).Where(x => id == null || x.EntryGateId == id).GroupBy(x => x.EntryGateId)
            .Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var exits = await TrafficRows("CompletedExits", start, end).Where(x => x.ExitGateId != null && (id == null || x.ExitGateId == id))
            .GroupBy(x => x.ExitGateId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var paid = await Payments().Where(x => x.ConfirmedAtUtc >= start && x.ConfirmedAtUtc < end &&
                x.PaymentGateId != null && (id == null || x.PaymentGateId == id))
            .GroupBy(x => new { x.PaymentGateId, x.Category }).Select(g => new { g.Key, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct);
        warnings.Add("ControllerLivenessUnavailable");
        if (await all.AnyAsync(x => x.Status >= GateOperationStatus.Failed && x.AcknowledgedAtUtc == null, ct))
            warnings.Add("TerminalTimeUsesUnreconciledAuditStampOrExcluded");
        var rows = configured.Select(g =>
        {
            int? controller = ushort.TryParse(g.ControlIp, out var parsed) && parsed > 0 && parsed.ToString() == g.ControlIp ? parsed : null;
            var ack = evidence.SingleOrDefault(x => x.Key.GateId == g.Id && x.Key.ControllerId == controller);
            var current = active.GetValueOrDefault(g.Id);
            var hw = hardware.GetValueOrDefault(g.Id);
            var times = latency.GetValueOrDefault(g.Id);
            var gateId = g.Id;
            DrillDown OperationsLink(string? status = null, string? view = null) => Link("GateOperations",
                new { gateId, fromUtc = start, toUtc = end, dateBasis = "Outcome", status, view });
            return new
            {
                gateId,
                g.GateNumber,
                g.GateType,
                g.ParkingSystemConfigurationId,
                g.HasScanner,
                g.IsAssigned,
                g.IsOccupied,
                controllerId = controller,
                controllerStatus = Health(controller, ack?.Last),
                lastEvidenceUtc = ack?.Last,
                operations = Link("GateOperations", new { gateId }),
                ackEvidence = ack == null ? null : Link("GateOperations", new
                {
                    gateId,
                    controllerId = controller,
                    completionMode = "Hardware",
                    dateBasis = "Acknowledged",
                    fromUtc = DateTime.SpecifyKind(ack.Last!.Value, DateTimeKind.Utc),
                    toUtc = DateTime.SpecifyKind(ack.Last.Value.AddTicks(1), DateTimeKind.Utc)
                }),
                lastAckUtc = ack?.Last,
                lastSuccessfulAckUtc = ack?.Success,
                currentOperation = current?.Current,
                reservations = current?.Count ?? 0,
                controllerReserved = current?.Controller > 0,
                reservedOperations = Link("GateOperations", new { gateId, resourcesReserved = true }),
                confirmedEntries = entries.GetValueOrDefault(gateId),
                completedExits = exits.GetValueOrDefault(gateId),
                entryDrillDown = Link("Tickets", new { gateId, view = "ConfirmedEntries", fromUtc = start, toUtc = end }),
                exitDrillDown = Link("Tickets", new { gateId, view = "CompletedExits", fromUtc = start, toUtc = end }),
                outcomes = Enum.GetValues<GateOperationStatus>().Where(s => s >= GateOperationStatus.Acknowledged)
                    .Select(s => new
                    {
                        status = s,
                        count = summary.SingleOrDefault(x => x.Key.GateId == gateId && x.Key.Status == s)?.N ?? 0,
                        drillDown = OperationsLink(s.ToString())
                    }),
                hardware = new
                {
                    successes = hw?.Success ?? 0,
                    denominator = hw?.Total ?? 0,
                    successRate = Rate(hw?.Success ?? 0, hw?.Total ?? 0),
                    drillDown = OperationsLink(view: "HardwareOutcomes")
                },
                latency = new
                {
                    samples = times?.N ?? 0,
                    averageMs = times?.Average,
                    maximumMs = times?.Max,
                    drillDown = OperationsLink(view: "Latency")
                },
                revenue = Enum.GetValues<PaymentCategory>().Select(paymentCategory => new
                {
                    paymentCategory,
                    amount = paid.SingleOrDefault(x => x.Key.PaymentGateId == gateId && x.Key.Category == paymentCategory)?.Amount ?? 0,
                    drillDown = Link("Payments", new { paymentGateId = gateId, paymentCategory, fromUtc = start, toUtc = end })
                }),
                drillDown = Link("Gate", new { fromUtc = start, toUtc = end }, gateId)
            };
        }).ToList();
        return Reply(new
        {
            mqttAckSubscriptionReady = broker.Ready,
            gateOptions.Value.EnableExitGateMqtt,
            gateOptions.Value.AckTimeoutSeconds,
            gateOptions.Value.DispatchWaitTimeoutSeconds,
            settings.StaleMinutes,
            gates = rows
        });
    }

    private string Health(int? controller, DateTime? last) =>
        controller == null ? "Unavailable" : last < now.AddMinutes(-settings.StaleMinutes) ? "Stale" : "Unknown";

    private async Task<DashboardResponse?> Operations(Guid? id)
    {
        Sort("createdAtUtc", "commandId");
        Check(f.DateBasis == null || Dated, "dateBasis requires a range.");
        var q = Rows<GateOperation>();
        if (Dated) q = f.DateBasis switch
        {
            OperationDate.Outcome => Outcomes(start, end),
            OperationDate.Acknowledged => q.Where(x => x.AcknowledgedAtUtc >= start && x.AcknowledgedAtUtc < end),
            OperationDate.Completed => q.Where(x => x.CompletedAtUtc >= start && x.CompletedAtUtc < end),
            OperationDate.Published => q.Where(x => x.PublishedAtUtc >= start && x.PublishedAtUtc < end),
            _ => q.Where(x => x.CreatedAtUtc >= start && x.CreatedAtUtc < end)
        };
        q = OperationView(q, f.View);
        if (id.HasValue) q = q.Where(x => x.Id == id);
        if (f.Status != null)
        {
            var status = Parse<GateOperationStatus>(f.Status);
            q = q.Where(x => x.Status == status);
        }
        if (f.OperationType != null) q = q.Where(x => x.Type == f.OperationType);
        if (f.CompletionMode != null) q = q.Where(x => x.CompletionMode == f.CompletionMode);
        if (f.GateId != null) q = q.Where(x => x.GateId == f.GateId);
        if (f.ControllerId != null) q = q.Where(x => x.ControllerId == f.ControllerId);
        if (f.TicketId != null) q = q.Where(x => x.TicketIdSnapshot == f.TicketId);
        if (f.EntryRequestId != null) q = q.Where(x => x.EntryRequestId == f.EntryRequestId);
        if (f.UserId != null) q = q.Where(x => x.UserId == f.UserId);
        if (f.ErrorCode != null) q = q.Where(x => x.ErrorCode == f.ErrorCode);
        if (f.ResourcesReserved != null) q = q.Where(x => (x.ReservedControllerId != null || x.ReservedTicketId != null) == f.ResourcesReserved);
        var sorted = f.SortBy?.ToLowerInvariant() == "commandid"
            ? Asc ? q.OrderBy(x => x.CommandId) : q.OrderByDescending(x => x.CommandId)
            : Asc ? q.OrderBy(x => x.CreatedAtUtc) : q.OrderByDescending(x => x.CreatedAtUtc);
        var rows = await sorted.ThenBy(x => x.Id).Skip(f.Offset()).Take(f.PageSize).Select(x => new
        {
            x.Id,
            commandId = x.CommandId.ToString(),
            operationType = x.Type,
            x.CompletionMode,
            x.Status,
            x.GateId,
            x.ControllerId,
            ticketId = x.TicketIdSnapshot,
            x.EntryRequestId,
            x.UserId,
            x.ErrorCode,
            x.AckStatusCode,
            x.CreatedAtUtc,
            x.DispatchStartedAtUtc,
            x.PublishedAtUtc,
            x.AcknowledgedAtUtc,
            x.CompletedAtUtc,
            x.ReservedControllerId,
            x.ReservedTicketId,
            x.ReconciledAtUtc,
            x.ReconciledBy,
            x.RetryCount,
            x.Source,
            ackLatencyMs = EF.Functions.DateDiffMillisecond(x.DispatchStartedAtUtc, x.AcknowledgedAtUtc),
            durationSeconds = EF.Functions.DateDiffSecond(x.CreatedAtUtc, x.CompletedAtUtc)
        }).ToListAsync(ct);
        if (id == null) return Reply(rows, await q.CountAsync(ct));
        if (rows.Count == 0) return null;
        var row = rows.Single();
        nav["gate"] = Detail("Gate", row.GateId);
        if (row.UserId is Guid operatorId) nav["user"] = Detail("Employee", operatorId);
        if (row.EntryRequestId is Guid request) nav["entryRequest"] = Detail("EntryRequest", request);
        if (row.ticketId is Guid ticket && await SessionView("All").AnyAsync(x => x.TicketId == ticket, ct))
            nav["ticket"] = Detail("Ticket", ticket);
        return Reply(row);
    }
}
