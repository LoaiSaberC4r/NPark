using BuildingBlock.Application.Repositories;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;

namespace NPark.Application.Feature.Finance;

internal sealed class ParkingSettlementWriter(IDbContextProvider provider)
{
    // Resolve and load tracked entities within the same serializable command. Each group costs one bounded query.
    private DbContext Db => provider.Context;

    internal Task<List<TicketExceedTransaction>> ApplyAsync(TicketCollectionTransaction batch, List<FinancialSource> rows, CancellationToken ct) =>
        ApplyAsync(rows, _ => batch, ct);

    // Resolve all employee batches in one pass per source. Keep SQL parameter lists bounded.
    internal async Task<List<TicketExceedTransaction>> ApplyAsync(List<FinancialSource> rows,
        Func<FinancialSource, TicketCollectionTransaction> destination, CancellationToken ct)
    {
        List<TicketExceedTransaction> exceeds = [];
        foreach (var group in rows.GroupBy(x => x.Source).OrderBy(g => g.Key))
        foreach (var chunk in group.Chunk(500))
        {
            var batches = chunk.ToDictionary(x => x.SourceRecordId, destination);
            var ids = batches.Keys.ToArray();
            switch (group.Key)
            {
                case PaymentSource.PendingEntry:
                    foreach (var p in await Db.Set<PendingEntryRequest>().Where(t => ids.Contains(t.TicketId)).ToListAsync(ct))
                    {
                        var batch = batches[p.TicketId];
                        batch.AddTicket(TicketCollectionTransactionTicket.CreateFromPendingEntry(batch.Id, p));
                        p.Settle(batch.CollectedBy, batch.CollectedAt);
                    }
                    break;
                case PaymentSource.Ticket:
                    foreach (var t in await Db.Set<Ticket>().Where(t => ids.Contains(t.Id)).ToListAsync(ct))
                    {
                        var batch = batches[t.Id];
                        batch.AddTicket(TicketCollectionTransactionTicket.CreateFromTicket(batch.Id, t));
                        t.SetCollected(batch.CollectedBy, batch.CollectedAt);
                    }
                    break;
                case PaymentSource.Archive:
                    foreach (var t in await Db.Set<TicketArchive>().Where(t => ids.Contains(t.Id)).ToListAsync(ct))
                    {
                        var batch = batches[t.Id];
                        batch.AddTicket(TicketCollectionTransactionTicket.CreateFromTicketArchive(batch.Id, t));
                        t.SetCollected(batch.CollectedBy, batch.CollectedAt);
                    }
                    break;
                case PaymentSource.Sanction:
                    var sanctions = await Db.Set<TicketExceedTransaction>().Where(t => ids.Contains(t.Id))
                        .OrderBy(t => t.CreatedAt).ThenBy(t => t.Id).ToListAsync(ct);
                    exceeds.AddRange(sanctions);
                    foreach (var t in sanctions)
                    {
                        var batch = batches[t.Id];
                        batch.AddTicket(TicketCollectionTransactionTicket.CreateFromExceedTransaction(batch.Id, t));
                        t.SetSupervisorCollected(batch.CollectedBy, batch.CollectedAt);
                    }
                    break;
            }
        }
        return exceeds;
    }
}
