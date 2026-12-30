namespace NPark.Application.Abstraction;

public enum SystemReadinessStatus
{
    Initializing,
    WaitingForDatabase,
    ApplyingMigrations,
    RepairingReservations,
    Seeding,
    Ready,
    Failed
}

public interface ISystemReadiness
{
    bool IsReady { get; }
    SystemReadinessStatus Status { get; }
    Task WaitUntilReadyAsync(CancellationToken cancellationToken);
}
