using NPark.Domain.Enums;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Services;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Services;

internal sealed class AdmissionCapacity(NParkDBContext db, IEntryLock locks, ParkingBusinessClock clock) : IAdmissionCapacity
{
    public async Task<bool> LockAsync(Guid gateId, CancellationToken ct)
    {
        var facility = await db.Set<ParkingGate>().Where(g => g.Id == gateId)
            .Select(g => (int?)g.ParkingSystemConfigurationId).SingleOrDefaultAsync(ct);
        // Leave an invalid gate to the caller's authorization checks.
        return facility == null || await locks.AdmissionAsync(facility.Value, ct);
    }

    // The operation is the durable commitment for both request-backed and pre-upgrade tickets.
    // Successful ACKs move to Inside in the same transaction. Terminal failures hold no slot.
    internal static IQueryable<GateOperation> Reservations(IQueryable<GateOperation> operations) =>
        operations.Where(o => o.Type == GateOperationType.Entry && o.TicketIdSnapshot != null &&
            (o.Status == GateOperationStatus.Pending || o.Status == GateOperationStatus.Published));

    public Task<Capacity> ReadAsync(CancellationToken ct) => ReadAsync(null, ct);

    private async Task<Capacity> ReadAsync(int? facility, CancellationToken ct)
    {
        var configs = await db.Set<ParkingSystemConfiguration>().AsNoTracking()
            .Select(c => new { c.Id, c.AllowedParkingSlots }).Take(2).ToArrayAsync(ct);
        var inside = await ParkingSessions.Inside(db, clock.UtcNow).CountAsync(ct);
        var reserved = await Reservations(db.Set<GateOperation>()).CountAsync(ct);
        // NPark's configuration writer supports one facility. Never pool or guess limits.
        if (configs.Length > 1 || facility.HasValue && configs.Length == 1 && configs[0].Id != facility)
            return new(null, inside, reserved, "Unavailable");
        if (configs.SingleOrDefault()?.AllowedParkingSlots is not int size)
            return new(null, inside, reserved, "NotConfigured");
        if (size <= 0) return new(null, inside, reserved, "Invalid");
        var used = inside + reserved;
        return new(size, inside, reserved, used > size ? "OverCapacity" : used == size ? "Full" :
            used * 100m >= size * 80m ? "NearlyFull" : "Available");
    }

    public async Task<Error?> CheckAsync(int configurationId, CancellationToken ct)
    {
        // Reentrant transaction-owned lock also protects future callers of the authorization service.
        if (!await locks.AdmissionAsync(configurationId, ct)) return IAdmissionCapacity.Busy;
        var capacity = await ReadAsync(configurationId, ct);
        if (!capacity.IsCapacityConfigured)
            return Error.Conflict("EntryCapacityUnavailable", "A single positive parking capacity is required.");
        return capacity.IsFull == true ? Error.Conflict("ParkingFull", "No admission slots are available.") : null;
    }
}
