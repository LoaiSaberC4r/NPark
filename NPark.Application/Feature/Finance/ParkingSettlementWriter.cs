using BuildingBlock.Application.Repositories;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.Finance;

internal sealed class ParkingSettlementWriter(IDbContextProvider provider)
{
    // Resolve and load tracked entities within the same serializable command. Each group costs one bounded query.
    private DbContext Db => provider.Context;

    internal async Task<List<TicketExceedTransaction>> ApplyAsync(TicketCollectionTransaction batch, List<FinancialSource> rows, CancellationToken ct)
    {
        List<TicketExceedTransaction> exceeds = [];
        foreach (var group in rows.GroupBy(x => x.Source).OrderBy(g => g.Key))
        {
            var ids = group.Select(x => x.SourceRecordId).ToArray();
            switch (group.Key)
            {
                case PaymentSource.PendingEntry:
                    foreach (var p in await Db.Set<PendingEntryRequest>().Where(t => ids.Contains(t.TicketId)).ToListAsync(ct))
                    {
                        batch.AddTicket(TicketCollectionTransactionTicket.CreateFromPendingEntry(batch.Id, p));
                        p.Settle(batch.CollectedBy, batch.CollectedAt);
                    }
                    break;
                case PaymentSource.Ticket:
                    foreach (var t in await Db.Set<Ticket>().Where(t => ids.Contains(t.Id)).ToListAsync(ct))
                    {
                        batch.AddTicket(TicketCollectionTransactionTicket.CreateFromTicket(batch.Id, t));
                        t.SetCollected(batch.CollectedBy, batch.CollectedAt);
                    }
                    break;
                case PaymentSource.Archive:
                    foreach (var t in await Db.Set<TicketArchive>().Where(t => ids.Contains(t.Id)).ToListAsync(ct))
                    {
                        batch.AddTicket(TicketCollectionTransactionTicket.CreateFromTicketArchive(batch.Id, t));
                        t.SetCollected(batch.CollectedBy, batch.CollectedAt);
                    }
                    break;
                case PaymentSource.Sanction:
                    exceeds = await Db.Set<TicketExceedTransaction>().Where(t => ids.Contains(t.Id))
                        .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id).ToListAsync(ct);
                    foreach (var t in exceeds)
                    {
                        batch.AddTicket(TicketCollectionTransactionTicket.CreateFromExceedTransaction(batch.Id, t));
                        t.SetSupervisorCollected(batch.CollectedBy, batch.CollectedAt);
                    }
                    break;
            }
        }
        return exceeds;
    }
}
