using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Finance;

namespace NPark.Infrastructure.Services;

// Share transaction-owned SQL Server locks across legacy/V2 calls and across API processes.
internal sealed class ParkingFinanceLock(NParkDBContext db) : IParkingFinanceLock
{
    public Task TicketAsync(Guid id, CancellationToken ct) => AcquireAsync($"ticket:{id:N}", ct);
    public Task GateAsync(Guid id, CancellationToken ct) => AcquireAsync($"settle:{id:N}", ct);
    public Task RequestAsync(Guid id, CancellationToken ct) => AcquireAsync($"request:{id:N}", ct);

    private async Task AcquireAsync(string key, CancellationToken ct)
    {
        var resource = "NPark:Finance:" + key;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @rc int;
            EXEC @rc = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=10000;
            IF @rc < 0 THROW 51001, 'Parking operation busy', 1;
            """, ct);
    }
}
