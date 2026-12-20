using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Services.DashboardV2;

internal sealed partial class DashboardReader
{
    private async Task<Dictionary<Guid, string>> UserNames(IEnumerable<Guid?> keys)
    {
        var ids = keys.OfType<Guid>().Distinct().ToArray();
        return ids.Length == 0 ? [] : await Rows<User>().Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.Name, ct);
    }

    private Task<Dictionary<Guid, string>> ExistingUsers(IEnumerable<Guid?> ids) =>
        canReadEmployees ? UserNames(ids) : Task.FromResult(new Dictionary<Guid, string>());

    private async Task<HashSet<Guid>> ExistingTickets(Guid[] ids) =>
        !canReadDetails || ids.Length == 0 ? [] : (await Rows<Ticket>().Where(x => ids.Contains(x.Id)).Select(x => x.Id)
            .Union(Rows<TicketArchive>().Where(x => ids.Contains(x.Id)).Select(x => x.Id)).ToListAsync(ct)).ToHashSet();

    private async Task<HashSet<Guid>> ReceiptIds(List<Money> lines, bool receipts)
    {
        if (!canReadDetails && financeActor is not { Global: false }) return [];
        var ids = lines.Select(x => x.SettlementId).OfType<Guid>().Distinct().ToArray();
        if (ids.Length == 0 || receipts) return ids.ToHashSet();
        return (await ScopedMoney(true).Where(x => x.SettlementId != null && ids.Contains(x.SettlementId.Value))
            .Select(x => x.SettlementId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
    }

    // Receipt snapshots outlive their source. Resolve the bounded page in batches and keep the
    // original snapshot even when a canonical source or an administrative target no longer exists.
    private async Task ResolveLinks(List<Money> lines, bool receipts)
    {
        if (lines.Count == 0) return;
        var ids = lines.Select(x => x.SourceRecordId).ToArray();
        var matches = receipts ? await ScopedMoney(false).Where(x => ids.Contains(x.SourceRecordId))
            .Select(x => new { x.Category, x.SourceRecordId, x.ReferenceId, x.SettlementId }).ToListAsync(ct) : null;
        var authorizedReceipts = await ReceiptIds(lines, receipts);
        var tickets = await ExistingTickets(lines.Where(x => x.Category != PaymentCategory.Membership)
            .Select(x => x.ReferenceId).ToArray());
        var memberIds = lines.Where(x => x.Category == PaymentCategory.Membership).Select(x => x.ReferenceId).ToArray();
        var members = canReadDetails && memberIds.Length > 0
            ? await Rows<ParkingMemberships>().Where(x => memberIds.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct) : [];
        var gates = lines.Select(x => x.PaymentGateId).OfType<Guid>().Distinct().ToArray();
        var existingGates = canReadDetails && gates.Length > 0
            ? await Rows<ParkingGate>().Where(x => gates.Contains(x.Id)).Select(x => x.Id).ToListAsync(ct) : [];
        var users = await ExistingUsers(lines.SelectMany(x => new[] { x.CashierId, x.SupervisorId }));
        foreach (var line in lines)
        {
            if (line.ConfirmedAtUtc is DateTime paid)
                line.BusinessDate = DateOnly.FromDateTime(clock.ToBusinessTime(paid));
            if (matches == null || matches.Any(x => x.Category == line.Category && x.SourceRecordId == line.SourceRecordId &&
                x.ReferenceId == line.ReferenceId && x.SettlementId == line.SettlementId))
                line.Payment = Link("Payments", new MoneyFilters(PaymentCategory: line.Category, SourceRecordId: line.SourceRecordId));
            else warnings.Add("PaymentSourceUnavailable");

            if (line.SettlementId is Guid batch && authorizedReceipts.Contains(batch))
                line.Settlement = Link("Settlements", new MoneyFilters(SettlementId: batch));
            if (!canReadDetails) continue;
            if (line.EntryRequestId is Guid entry) line.EntryRequest = Detail("EntryRequest", entry);
            line.Related = line.Category == PaymentCategory.Membership
                ? members.Contains(line.ReferenceId) ? Detail("Membership", line.ReferenceId) : null
                : tickets.Contains(line.ReferenceId) ? Detail("Ticket", line.ReferenceId) : line.EntryRequest;
            if (line.Related == null) warnings.Add("RelatedEntityUnavailable");
            if (line.PaymentGateId is Guid gate && existingGates.Contains(gate)) line.Gate = Detail("Gate", gate);
            if (line.CashierId is Guid cashier && users.ContainsKey(cashier)) line.Cashier = Detail("Employee", cashier);
            if (line.SupervisorId is Guid supervisor && users.ContainsKey(supervisor)) line.Supervisor = Detail("Employee", supervisor);
        }
    }
}
