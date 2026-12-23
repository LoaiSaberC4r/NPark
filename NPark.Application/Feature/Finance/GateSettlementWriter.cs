using System.Text.Json;
using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.Finance;

internal sealed class GateSettlementWriter(IDbContextProvider provider, ParkingSettlementWriter parking, ParkingBusinessClock clock)
{
    // Stage only. TransactionBehavior owns SaveChanges, commit verification and rollback.
    public async Task<Result<GateSettlementReceipt>> StageAsync(Guid supervisor, Guid requestId, string fingerprint,
        GateSettlementPreview preview, List<FinancialSource> rows, CancellationToken ct)
    {
        var db = provider.Context;
        var id = Guid.NewGuid();
        var utc = clock.UtcNow;
        var local = clock.ToBusinessTime(utc);
        var date = DateOnly.FromDateTime(local);
        var gate = preview.GateId;
        var name = await db.Set<User>().Where(x => x.Id == supervisor).Select(x => x.Name).SingleAsync(ct);
        var parkingRows = rows.Where(x => x.Category != PaymentCategory.Membership).ToList();
        var batches = parkingRows.Select(x => x.EmployeeUserId!.Value).Distinct().ToDictionary(x => x, _ =>
            TicketCollectionTransaction.Confirm(gate, supervisor, local, utc, Guid.NewGuid(), fingerprint, id));
        await parking.ApplyAsync(parkingRows, x => batches[x.EmployeeUserId!.Value], ct);

        var coverage = new Dictionary<(PaymentCategory, Guid), (Guid Batch, Guid? Employee, Guid Reference, decimal Amount)>();
        foreach (var batch in batches.Values)
        {
            batch.BuildLinesFromTickets();
            foreach (var item in batch.Tickets)
                coverage.Add(((PaymentCategory)item.FinancialItemType, item.SourceRecordId),
                    (batch.Id, item.ResponsibleUserId, item.TicketIdSnapshot, item.AmountCollected));
            db.Add(batch);
        }

        var memberships = new List<MembershipSettlement>();
        if (preview.MembershipCount > 0)
        {
            // The same serializable transaction and gate lock still protect this complete population.
            var payments = await db.Set<MembershipTransaction>()
                .Where(x => x.GateId == gate && x.SettlementId == null && x.Amount > 0).ToListAsync(ct);
            var employees = await db.Set<User>().AsNoTracking()
                .Where(u => db.Set<MembershipTransaction>().Any(x => x.ReceivedByUserId == u.Id &&
                    x.GateId == gate && x.SettlementId == null)).ToDictionaryAsync(u => u.Id, ct);
            foreach (var group in payments.GroupBy(x => x.ReceivedByUserId))
            {
                var batch = MembershipSettlement.Confirm(Guid.NewGuid(), fingerprint, supervisor, name, gate,
                    employees[group.Key], utc, date, group.ToList(), id);
                foreach (var payment in batch.Transactions)
                    coverage.Add((PaymentCategory.Membership, payment.Id),
                        (batch.Id, payment.ReceivedByUserId, payment.MembershipId, payment.Amount));
                memberships.Add(batch);
                db.Add(batch);
            }
        }

        if (coverage.Count != rows.Count || rows.Count != preview.TotalPaymentCount ||
            rows.Any(p => !coverage.TryGetValue((p.Category, p.SourceRecordId), out var item) ||
                p.EmployeeUserId != item.Employee || p.ReferenceId != item.Reference || p.Amount != item.Amount ||
                p.GateId != gate || p.Settled || p.Ambiguous) ||
            batches.Values.Any(b => b.Lines.Count != 1) ||
            batches.Values.Sum(b => b.TotalAmountCollected) + memberships.Sum(b => b.TotalAmount) != preview.TotalOutstandingAmount ||
            preview.BaseAmount + preview.SanctionAmount + preview.MembershipAmount != preview.TotalOutstandingAmount ||
            preview.NewMembershipAmount + preview.RenewalAmount != preview.MembershipAmount ||
            preview.BaseCount + preview.SanctionCount + preview.MembershipCount != rows.Count ||
            preview.NewMembershipCount + preview.RenewalCount != preview.MembershipCount)
            return Result<GateSettlementReceipt>.Fail(DrawerErrors.Conflict("DrawerSnapshotChanged"));

        var items = rows.Select(p =>
        {
            var batchId = coverage[(p.Category, p.SourceRecordId)].Batch;
            return new GateSettlementItem(p.Line(clock) with { Settled = true, SettlementId = batchId },
                p.Action?.ToString(), batchId);
        }).ToArray();
        var receipt = new GateSettlementReceipt(id, requestId, gate, supervisor, name, utc, date, preview.Currency,
            preview.TotalOutstandingAmount, rows.Count, preview.Employees,
            batches.Values.Select(b => b.Id).ToArray(), memberships.Select(b => b.Id).ToArray(), items);
        db.Add(GateSettlement.Confirm(id, requestId, fingerprint, gate, supervisor, utc, date,
            receipt.TotalAmount, rows.Count, JsonSerializer.Serialize(receipt)));
        return Result<GateSettlementReceipt>.Ok(receipt);
    }
}
