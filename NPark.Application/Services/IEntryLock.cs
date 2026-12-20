namespace NPark.Application.Services;

// Locks are owned by the caller's SQL transaction and released on commit or rollback.
public interface IEntryLock
{
    Task<bool> AdmissionAsync(int configurationId, CancellationToken ct);
    Task<bool> MappingAsync(CancellationToken ct);
    Task<bool> OccupancyAsync(Guid userId, Guid gateId, CancellationToken ct);
    Task<bool> VehicleAsync(string? vehicleNumber, CancellationToken ct);
}
