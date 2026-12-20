using Microsoft.EntityFrameworkCore;
using NPark.Application.Abstraction;
using NPark.Application.Feature.Finance;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Services.Lpr;

internal sealed class LprReceiptLookup(NParkDBContext db, IParkingFinanceLock finance) : ILprReceiptLookup
{
    public async Task<IReadOnlyList<LprCaptureReceipt>> LockAndFindAsync(
        Guid externalId, Guid gateId, string receiptIdentity, CancellationToken ct)
    {
        // All writers hold this exclusive UUID lock until commit. Limit read locks to the
        // query so scanning legacy sender IDs cannot deadlock unrelated receipt inserts.
        await finance.RequestAsync(externalId, ct);
        return await db.Set<LprCaptureReceipt>()
            .FromSqlRaw("SELECT * FROM [LprCaptureReceipts] WITH (READCOMMITTEDLOCK)")
            .Where(x => x.ExternalId == externalId && (x.GateId == gateId || x.DeviceId == receiptIdentity))
            .Take(2).ToListAsync(ct);
    }
}
