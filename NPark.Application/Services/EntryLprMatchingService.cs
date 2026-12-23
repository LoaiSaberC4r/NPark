using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Specification;
using Microsoft.Extensions.Options;
using NPark.Application.Options;
using NPark.Domain.Entities;

namespace NPark.Application.Services;

internal interface IEntryLprMatchingService
{
    Task<LprCapture?> FindAsync(ParkingGate gate, int controllerId, DateTime referenceUtc, CancellationToken ct);
}

internal sealed class EntryLprMatchingService(IUnitOfWork db, IOptions<LprCaptureOptions> options,
    ParkingBusinessClock clock) : IEntryLprMatchingService
{
    public async Task<LprCapture?> FindAsync(ParkingGate gate, int controllerId, DateTime referenceUtc, CancellationToken ct)
    {
        var lpr = options.Value;
        if (!gate.HasLpr || !lpr.Enabled)
            return null;

        var cutoff = clock.UtcNow.AddDays(-lpr.RetentionDays);
        if (lpr.MaxMatchingAgeSeconds is int age && referenceUtc.AddSeconds(-age) > cutoff)
            cutoff = referenceUtc.AddSeconds(-age);

        // Never skip an assigned latest capture to pick an earlier vehicle.
        var latest = await db.FirstOrDefaultWithSpecAsync(new LatestCapture(gate.Id, controllerId, referenceUtc, cutoff), ct);
        return latest?.TicketId == null ? latest : null;
    }

    private sealed class LatestCapture : Specification<LprCapture>
    {
        public LatestCapture(Guid gateId, int controllerId, DateTime referenceUtc, DateTime cutoff)
        {
            AddCriteria(x => x.ControllerId == controllerId && x.GateId == gateId &&
                x.CapturedAtUtc >= cutoff && x.CapturedAtUtc <= referenceUtc);
            AddOrderByDescending(x => x.CapturedAtUtc);
            AddOrderByDescending(x => x.Id);
        }
    }
}
