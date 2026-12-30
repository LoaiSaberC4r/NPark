using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction;
using NPark.Infrastructure.Options;

namespace NPark.Infrastructure.Services.Startup;

internal sealed class DatabaseInitializationService(IServiceScopeFactory scopes, SystemReadiness readiness,
    DatabaseStartupRetryOptions retry, TimeProvider time, IHostApplicationLifetime lifetime,
    ILogger<DatabaseInitializationService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // On .NET 8, even synchronous connection setup would otherwise delay host startup.
        await Task.Yield();
        using var shutdown = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, lifetime.ApplicationStopping);
        var ct = shutdown.Token;
        try
        {
            logger.LogInformation("NPark database initialization started.");
            await InitializeAsync(ct);
            ct.ThrowIfCancellationRequested();
            readiness.SetStatus(SystemReadinessStatus.Ready);
            logger.LogInformation("NPark system is ready.");
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            logger.LogInformation("NPark database initialization was canceled during shutdown.");
        }
        catch (Exception error)
        {
            var phase = readiness.Status;
            readiness.SetStatus(SystemReadinessStatus.Failed);
            // Configuration parsing exceptions can contain raw settings.
            logger.LogCritical(error as SqlException,
                "NPark database initialization failed. Phase={Phase}, ErrorType={ErrorType}. Business processing is disabled.",
                phase, error.GetType().Name);
        }
    }

    private async Task InitializeAsync(CancellationToken ct)
    {
        var started = time.GetTimestamp();
        var lastWarning = TimeSpan.Zero;
        readiness.SetStatus(SystemReadinessStatus.WaitingForDatabase);
        for (long attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var initializer = scope.ServiceProvider.GetRequiredService<DatabaseInitializer>();
                var pending = await initializer.HasPendingMigrationsAsync(ct);
                if (attempt > 1)
                    logger.LogInformation("Database connectivity restored after {Attempts} attempts and {ElapsedSeconds} seconds.",
                        attempt, time.GetElapsedTime(started).TotalSeconds);

                // From the first possible write onward, even a transport error has an uncertain outcome.
                ct.ThrowIfCancellationRequested();
                if (pending)
                {
                    readiness.SetStatus(SystemReadinessStatus.ApplyingMigrations);
                    await initializer.MigrateAsync(ct);
                }

                ct.ThrowIfCancellationRequested();
                readiness.SetStatus(SystemReadinessStatus.RepairingReservations);
                await initializer.ReleaseHistoricalReservationsAsync(ct);
                logger.LogInformation("Historical gate reservation repair completed.");

                ct.ThrowIfCancellationRequested();
                readiness.SetStatus(SystemReadinessStatus.Seeding);
                await scope.ServiceProvider.GetRequiredService<IEnsureSeeding>().SeedDatabaseAsync(ct);
                logger.LogInformation("NPark database seeding completed.");
                return;
            }
            catch (Exception error) when (!ct.IsCancellationRequested &&
                readiness.Status == SystemReadinessStatus.WaitingForDatabase && StartupConnectivity.IsTemporary(error))
            {
                var elapsed = time.GetElapsedTime(started);
                if (attempt == 1 || elapsed - lastWarning >= TimeSpan.FromSeconds(retry.LogWarningIntervalSeconds))
                {
                    lastWarning = elapsed;
                    logger.LogWarning("Database unavailable during startup. Attempt={Attempt}, RetrySeconds={RetrySeconds}, " +
                        "ElapsedSeconds={ElapsedSeconds}, ErrorType={ErrorType}, SqlNumber={SqlNumber}",
                        attempt, retry.IntervalSeconds, elapsed.TotalSeconds, error.GetType().Name, (error as SqlException)?.Number);
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(retry.IntervalSeconds), time, ct);
        }
    }
}
