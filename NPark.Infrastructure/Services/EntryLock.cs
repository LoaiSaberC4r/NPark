using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Domain.Shared;

namespace NPark.Infrastructure.Services;

internal sealed class EntryLock(NParkDBContext db) : IEntryLock
{
    public Task<bool> AdmissionAsync(int configurationId, CancellationToken ct) =>
        AcquireAsync($"admission:{configurationId}", ct);

    public Task<bool> MappingAsync(CancellationToken ct) => AcquireAsync("controller-mapping", ct);

    public async Task<bool> OccupancyAsync(Guid userId, Guid gateId, CancellationToken ct) =>
        await AcquireAsync($"cashier:{userId:N}", ct) && await AcquireAsync($"gate:{gateId:N}", ct);

    public Task<bool> VehicleAsync(string? vehicleNumber, CancellationToken ct)
    {
        var plate = VehicleNumberNormalizer.NormalizeForComparison(vehicleNumber);
        if (plate.Length == 0) return Task.FromResult(true);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.Unicode.GetBytes(plate)));
        return AcquireAsync($"vehicle:{key}", ct);
    }

    private async Task<bool> AcquireAsync(string key, CancellationToken ct)
    {
        var resource = "NPark:Entry:" + key;
        var result = await db.Database.SqlQuery<int>($"""
            DECLARE @rc int;
            EXEC @rc = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive',
                @LockOwner='Transaction', @LockTimeout=10000;
            SELECT @rc AS [Value];
            """).ToListAsync(ct);
        return result.Single() >= 0;
    }
}
