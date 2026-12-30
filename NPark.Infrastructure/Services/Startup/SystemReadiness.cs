using NPark.Application.Abstraction;

namespace NPark.Infrastructure.Services.Startup;

internal sealed class SystemReadiness : ISystemReadiness
{
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile SystemReadinessStatus status = SystemReadinessStatus.Initializing;

    public bool IsReady => status == SystemReadinessStatus.Ready;
    public SystemReadinessStatus Status => status;

    public async Task WaitUntilReadyAsync(CancellationToken cancellationToken)
    {
        await ready.Task.WaitAsync(cancellationToken);
        // Cancellation can race with release, including when the task was already complete.
        cancellationToken.ThrowIfCancellationRequested();
    }

    // The initialization service is the sole writer. On failure, waiters remain blocked until shutdown.
    internal void SetStatus(SystemReadinessStatus next)
    {
        status = next;
        if (next == SystemReadinessStatus.Ready)
            ready.SetResult();
    }
}
