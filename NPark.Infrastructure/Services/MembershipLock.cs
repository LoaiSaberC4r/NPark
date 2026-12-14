using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.ParkingMembershipsManagement;

namespace NPark.Infrastructure.Services;

internal sealed class MembershipLock(NParkDBContext db) : IMembershipLock
{
    // Serialize retries before reading an absent key. Transaction-owned locks also work across API instances.
    public async Task LockAsync(string key, CancellationToken ct)
    {
        var resource = "NPark:Membership:" + key;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @rc int;
            EXEC @rc = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=10000;
            IF @rc < 0 THROW 51001, 'Membership operation busy', 1;
            """, ct);
    }
}
