using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Infrastructure.Options;

namespace NPark.Infrastructure.Services.Startup;

internal sealed class DatabaseInitializer(NParkDBContext db, IConfiguration configuration,
    DatabaseStartupRetryOptions retry, ILogger<DatabaseInitializer> logger)
{
    private const string ApplyMigrationsKey = "Database:ApplyMigrationsOnStartup";

    internal async Task<bool> HasPendingMigrationsAsync(CancellationToken ct)
    {
        var applyMigrations = configuration.GetValue(ApplyMigrationsKey, false);
        await ProbeAsync(applyMigrations, ct);
        logger.LogInformation("Checking for pending NPark database migrations.");
        var pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToArray();
        if (pending.Length == 0)
        {
            logger.LogInformation("The NPark database schema is up to date.");
        }
        else
        {
            logger.LogInformation("Found {MigrationCount} pending NPark migrations: {Migrations}",
                pending.Length, string.Join(", ", pending));
            if (!applyMigrations)
            {
                logger.LogWarning("Automatic NPark database migrations are disabled. " +
                    "Apply migrations manually or enable {Setting}.", ApplyMigrationsKey);
                throw new InvalidOperationException("Pending NPark database migrations exist and automatic migrations are disabled.");
            }
        }
        return pending.Length > 0;
    }

    private async Task ProbeAsync(bool applyMigrations, CancellationToken ct)
    {
        // Avoid the pool's login-failure blocking period without changing the application's connection.
        var settings = new SqlConnectionStringBuilder(db.Database.GetConnectionString())
        {
            ConnectTimeout = retry.ConnectionTimeoutSeconds,
            ConnectRetryCount = 0,
            Pooling = false
        };
        if (string.IsNullOrWhiteSpace(settings.DataSource))
            throw new InvalidOperationException("A SQL Server data source is required.");

        try
        {
            await using var connection = new SqlConnection(settings.ConnectionString);
            await connection.OpenAsync(ct);
        }
        catch (SqlException error) when (settings.InitialCatalog.Length > 0 &&
            error.Errors.Cast<SqlError>().Any(e => e.Number == 4060))
        {
            // A database that is recovering can reject logins just like a missing database.
            // Let EF provision a missing catalog only when startup migrations are enabled.
            var catalog = settings.InitialCatalog;
            settings.InitialCatalog = "master";
            await using var server = new SqlConnection(settings.ConnectionString);
            await server.OpenAsync(ct);
            await using var command = new SqlCommand("SELECT state_desc FROM sys.databases WHERE name = @name", server)
            {
                CommandTimeout = retry.ConnectionTimeoutSeconds
            };
            command.Parameters.Add("@name", SqlDbType.NVarChar, 128).Value = catalog;
            var state = await command.ExecuteScalarAsync(ct);
            if (state is "RECOVERING")
                throw new TimeoutException("The application database is recovering.");
            if (state is not null || !applyMigrations)
                throw;
        }
    }

    internal async Task MigrateAsync(CancellationToken ct)
    {
        logger.LogInformation("Applying NPark database migrations.");
        await db.Database.MigrateAsync(ct);
        var remaining = (await db.Database.GetPendingMigrationsAsync(ct)).ToArray();
        if (remaining.Length > 0)
            throw new InvalidOperationException($"Pending NPark database migrations remain after migration: {string.Join(", ", remaining)}.");

        logger.LogInformation("NPark database migrations completed successfully.");
    }

    internal async Task ReleaseHistoricalReservationsAsync(CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var operations = db.Set<GateOperation>();
        var terminal = await operations.Where(x => (x.ReservedControllerId != null || x.ReservedTicketId != null) &&
                (x.Status == GateOperationStatus.Completed || x.Status == GateOperationStatus.Failed ||
                 x.Status == GateOperationStatus.TimedOut || x.Status == GateOperationStatus.Unknown))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ReservedControllerId, (int?)null)
                .SetProperty(x => x.ReservedTicketId, (Guid?)null), ct);
        var acknowledged = await operations.Where(x => x.Status == GateOperationStatus.Acknowledged &&
                x.AckStatusCode == 0 && x.ReservedControllerId != null)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ReservedControllerId, (int?)null), ct);
        await transaction.CommitAsync(ct);
        if (terminal > 0 || acknowledged > 0)
            logger.LogInformation("Historical gate reservations released. TerminalOperations={TerminalOperations}, " +
                "AcknowledgedControllers={AcknowledgedControllers}", terminal, acknowledged);
    }
}
