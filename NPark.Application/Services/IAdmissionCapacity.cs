using BuildingBlock.Domain.Results;

namespace NPark.Application.Services;

public sealed record Capacity(int? TotalCapacity, int VehiclesInside, int ReservedEntrySlots, string CapacityStatus)
{
    public bool IsCapacityConfigured => TotalCapacity.HasValue;
    public int OccupiedAndReservedSlots => VehiclesInside + ReservedEntrySlots;
    public int? AvailablePhysicalSpaces => TotalCapacity is int n ? Math.Max(0, n - VehiclesInside) : null;
    public int? AvailableAdmissionSlots => TotalCapacity is int n ? Math.Max(0, n - OccupiedAndReservedSlots) : null;
    public decimal? OccupancyPercentage => TotalCapacity is int n ? Math.Round(100m * VehiclesInside / n, 2) : null;
    public bool? IsFull => IsCapacityConfigured ? AvailableAdmissionSlots == 0 : null;
    public bool? IsOverCapacity => IsCapacityConfigured ? OccupiedAndReservedSlots > TotalCapacity : null;
    public int? OverCapacityCount => TotalCapacity is int n ? Math.Max(0, OccupiedAndReservedSlots - n) : null;
}

public interface IAdmissionCapacity
{
    // Lock before serializable idempotency and QR range reads. A replay never needs a new slot.
    Task<bool> LockAsync(Guid gateId, CancellationToken ct);
    Task<Error?> CheckAsync(int configurationId, CancellationToken ct);
    Task<Capacity> ReadAsync(CancellationToken ct);

    static Error Busy => Error.Conflict("EntryCapacityBusy", "An admission decision is in progress.");
}
