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

    private IQueryable<PendingEntryRequest> RequestView(string view)
    {
        var q = Rows<PendingEntryRequest>();
        var sessions = Sessions();
        return view switch
        {
            "All" => q,
            "Pending" => q.Where(x => x.Status == EntryRequestStatus.Prepared || x.Status == EntryRequestStatus.InProgress),
            "InProgress" => q.Where(x => x.Status == EntryRequestStatus.InProgress),
            "AcknowledgedAwaitingIssuance" => q.Where(x => x.Status == EntryRequestStatus.Acknowledged &&
                sessions.Any(s => s.RecordType == "PendingEntryRequest" && s.EntryRequestId == x.Id)),
            "PaidUnissued" => q.Where(x => x.Status != EntryRequestStatus.Issued && x.PaymentConfirmedAtUtc != null && x.BaseAmount > 0),
            "AttemptFailed" => q.Where(x => x.Status == EntryRequestStatus.AttemptFailed),
            "Issued" => q.Where(x => x.Status == EntryRequestStatus.Issued),
            _ => throw new InvalidDashboardFilter("Unknown entry request view.")
        };
    }

    private async Task<DashboardResponse?> Entries(Guid? id)
    {
        Sort("createdAtUtc", "completedAtUtc", "baseAmount");
        var q = RequestView(f.View ?? "All");
        if (id != null) q = q.Where(x => x.Id == id);
        if (Dated) q = q.Where(x => x.CreatedAtUtc >= start && x.CreatedAtUtc < end);
        if (f.Status != null)
        {
            var status = Parse<EntryRequestStatus>(f.Status);
            q = q.Where(x => x.Status == status);
        }
        if (f.TicketId != null) q = q.Where(x => x.TicketId == f.TicketId);
        if (f.MembershipId != null) q = q.Where(x => x.SubscriberId == f.MembershipId);
        if (f.CashierId != null) q = q.Where(x => x.UserId == f.CashierId);
        if (f.GateId != null) q = q.Where(x => x.GateId == f.GateId);
        if (f.CustomerType != null) q = q.Where(x =>
            (x.SubscriberId == null ? CustomerKind.Visitor : CustomerKind.Subscriber) == f.CustomerType);
        if (f.PaymentConfirmed != null) q = q.Where(x => (x.PaymentConfirmedAtUtc != null) == f.PaymentConfirmed);
        if (f.ResourcesReserved != null) q = q.Where(x => x.ResourcesReserved == f.ResourcesReserved);
        if (f.Search?.Trim() is { Length: > 0 } term)
        {
            Guid.TryParse(term, out var key);
            var plate = VehicleNumberNormalizer.NormalizeForComparison(term);
            q = q.Where(x => x.Id == key || x.TicketId == key || x.CardNumber == term ||
                VehicleNumberComparison.NormalizeStoredValue(x.VehicleNumber)!.Contains(plate));
        }
        var sorted = f.SortBy?.ToLowerInvariant() switch
        {
            "completedatutc" => Asc ? q.OrderBy(x => x.CompletedAtUtc) : q.OrderByDescending(x => x.CompletedAtUtc),
            "baseamount" => Asc ? q.OrderBy(x => x.BaseAmount) : q.OrderByDescending(x => x.BaseAmount),
            _ => Asc ? q.OrderBy(x => x.CreatedAtUtc) : q.OrderByDescending(x => x.CreatedAtUtc)
        };
        var rows = await sorted.ThenBy(x => x.Id).Skip(f.Offset()).Take(f.PageSize).Select(x => new EntryRequestRow(
            x.Id,
            x.TicketId,
            x.VehicleNumber,
            x.SubscriberId,
            x.GateId,
            x.UserId,
            x.ControllerId,
            x.Status,
            x.PricingMode,
            x.PricingSchemeId,
            x.BaseAmount,
            x.PaymentConfirmedAtUtc,
            x.SettledBy,
            db.Set<TicketCollectionTransactionTicket>().Where(d => d.SourceRecordId == x.TicketId &&
                d.FinancialItemType == FinancialItemType.BaseTicketPayment).Select(d => d.Transaction.GateSettlementId ?? (Guid?)d.TicketCollectionTransactionId).FirstOrDefault(),
            x.ResourcesReserved,
            x.CurrentOperationId,
            x.CreatedAtUtc,
            x.CompletedAtUtc,
            x.LprCaptureId)).ToListAsync(ct);
        if (id == null) return Reply(rows, await q.CountAsync(ct));
        if (rows.Count == 0) return null;
        var row = rows.Single();
        nav["attempts"] = Link("GateOperations", new OperationFilters(EntryRequestId: id));
        nav["gate"] = Detail("Gate", row.GateId);
        if (canReadEmployees) nav["user"] = Detail("Employee", row.UserId);
        if (row.CurrentOperationId is Guid operationId) nav["currentOperation"] = Detail("GateOperation", operationId);
        if (row.SettlementId is Guid settlementId) nav["settlement"] = Link("Settlements", new MoneyFilters(SettlementId: settlementId));
        nav["payments"] = Link("Payments", new MoneyFilters(TicketId: row.TicketId));
        if (row.Status == EntryRequestStatus.Issued && (await ExistingTickets([row.TicketId])).Count > 0) nav["ticket"] = Detail("Ticket", row.TicketId);
        if (row.MembershipId is Guid member) nav["membership"] = Detail("Membership", member);
        return Reply(row);
    }

    // One grouped query per page, independent of sanction count. The session SQL never computes revenue.
    private async Task AttachPayments(IReadOnlyList<TicketSession> rows)
    {
        if (rows.Count == 0) return;
        var ids = rows.Select(x => x.TicketId).ToArray();
        var totals = await Payments().Where(p => p.Category != PaymentCategory.Membership && ids.Contains(p.ReferenceId))
            .GroupBy(p => p.ReferenceId).Select(g => new
            {
                Id = g.Key,
                Base = g.Sum(p => p.Category == PaymentCategory.Base ? p.Amount : 0),
                Sanction = g.Sum(p => p.Category == PaymentCategory.Sanction ? p.Amount : 0),
                Status = g.Max(p => p.Category == PaymentCategory.Base ? (int?)p.SettlementStatus : null),
                Receipt = g.Max(p => p.Category == PaymentCategory.Base ? p.SettlementId : null)
            }).ToDictionaryAsync(x => x.Id, ct);
        foreach (var row in rows)
        {
            if (!totals.TryGetValue(row.TicketId, out var total)) continue;
            row.ConfirmedBaseAmount = total.Base;
            row.ConfirmedSanctionAmount = total.Sanction;
            row.SettlementStatus = (SettlementState?)total.Status;
            row.BaseSettlementId = total.Receipt;
        }
    }

    private async Task<DashboardResponse?> Tickets(Guid? id)
    {
        if (id == null)
        {
            Sort("eventTime", "durationMinutes", "ticketId");
            var q = FilteredSessions();
            var basis = f.View;
            var sorted = f.SortBy?.ToLowerInvariant() switch
            {
                "durationminutes" => Asc ? q.OrderBy(x => x.DurationMinutes) : q.OrderByDescending(x => x.DurationMinutes),
                "ticketid" => Asc ? q.OrderBy(x => x.TicketId) : q.OrderByDescending(x => x.TicketId),
                _ => Asc ? q.OrderBy(x => basis == "Issued" ? x.IssuedAtUtc : basis == "CompletedExits" ?
                    x.ExitConfirmedAtUtc : x.EntryConfirmedAtUtc) : q.OrderByDescending(x => basis == "Issued" ?
                    x.IssuedAtUtc : basis == "CompletedExits" ? x.ExitConfirmedAtUtc : x.EntryConfirmedAtUtc)
            };
            var rows = await sorted.ThenBy(x => x.TicketId).Skip(f.Offset()).Take(f.PageSize).ToListAsync(ct);
            legacy = rows.Count(x => x.LegacyEntry || x.LegacyExit);
            if (f.AsOfUtc != null)
            {
                // The current ticket and settlement state may post-date a historical snapshot.
                return Reply(rows.Select(x => new HistoricalVehicle(
                    x.TicketId,
                    x.RecordType,
                    x.EntryRequestId,
                    x.VehicleNumber,
                    x.CustomerType,
                    x.MembershipId,
                    x.EntryGateId,
                    x.EntryConfirmedAtUtc,
                    x.LegacyEntry,
                    x.DurationMinutes,
                    x.Inside,
                    x.DrillDown)), await q.CountAsync(ct));
            }
            await AttachPayments(rows);
            return Reply(rows, await q.CountAsync(ct));
        }
        var ticket = await SessionView("All").SingleOrDefaultAsync(x => x.TicketId == id, ct);
        if (ticket == null) return null;
        await AttachPayments([ticket]);
        if (ticket.LegacyEntry || ticket.LegacyExit) legacy++;
        if (ticket.IssuedAtUtc == null) warnings.Add("IssuanceTimeMissing");
        var payments = await Payments().Where(x => x.Category != PaymentCategory.Membership && x.ReferenceId == id)
            .OrderBy(x => x.Category).ThenByDescending(x => x.ConfirmedAtUtc).ThenBy(x => x.SourceRecordId).Take(10).ToListAsync(ct);
        await ResolveLinks(payments, false);
        var operations = await Rows<GateOperation>().Where(x => x.TicketIdSnapshot == id)
            .OrderByDescending(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(10)
            .Select(x => new RelatedOperation(x.Id, x.Status, x.Type, x.CompletionMode, x.ErrorCode, x.CreatedAtUtc)).ToListAsync(ct);
        var attachments = await Rows<TicketAttachment>().Where(x => x.TicketId == id).Select(x => x.Id)
            .Concat(Rows<TicketArchiveAttachment>().Where(x => x.TicketArchiveId == id).Select(x => x.Id))
            .OrderBy(x => x).Take(10).ToListAsync(ct);
        var captures = await Rows<LprCapture>().Where(x => x.TicketId == id).Select(x => x.Id)
            .Union(Rows<LprCaptureArchive>().Where(x => x.TicketId == id).Select(x => x.Id))
            .Union(Rows<LprCaptureReceipt>().Where(x => x.TicketId == id).Select(x => x.CaptureId))
            .OrderBy(x => x).Take(10).ToListAsync(ct);
        nav["timeline"] = Detail("Timeline", ticket.TicketId);
        nav["payments"] = Link("Payments", new MoneyFilters(TicketId: id));
        nav["sanctions"] = Link("Payments", new MoneyFilters(TicketId: id, PaymentCategory: PaymentCategory.Sanction));
        nav["settlements"] = Link("Settlements", new MoneyFilters(TicketId: id));
        nav["operations"] = Link("GateOperations", new OperationFilters(TicketId: id));
        if (ticket.EntryRequestId is Guid request) nav["entryRequest"] = Detail("EntryRequest", request);
        if (ticket.MembershipId is Guid member) nav["membership"] = Detail("Membership", member);
        if (canReadEmployees) nav["entryEmployee"] = Detail("Employee", ticket.EntryEmployeeId);
        if (canReadEmployees && ticket.ExitEmployeeId is Guid employee) nav["exitEmployee"] = Detail("Employee", employee);
        if (ticket.EntryOperationId is Guid entryOperation) nav["entryOperation"] = Detail("GateOperation", entryOperation);
        if (ticket.ExitOperationId is Guid exitOperation) nav["exitOperation"] = Detail("GateOperation", exitOperation);
        nav["entryGate"] = Detail("Gate", ticket.EntryGateId);
        if (ticket.ExitGateId is Guid exit) nav["exitGate"] = Detail("Gate", exit);
        return Reply(new TicketDetail(
            ticket,
            !string.IsNullOrEmpty(ticket.CardNumber),
            payments,
            operations,
            attachments,
            captures));
    }
}
