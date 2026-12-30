using System.Collections.Concurrent;
using System.Data.Common;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using NPark.Api.Middlewares;
using NPark.Application.Abstraction;
using NPark.Application.Bootstrap;
using NPark.Application.Feature.MqttNetworkManagement;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Infrastructure;
using NPark.Infrastructure.Bootstrap;
using NPark.Infrastructure.Services.Mqtt;
using Xunit;

namespace NPark.Tests;

[CollectionDefinition("Database startup configuration", DisableParallelization = true)]
public sealed class DatabaseStartupConfigurationCollection;

[Collection("Database startup configuration")]
public sealed class DatabaseStartupTests
{
    private const string Setting = "Database:ApplyMigrationsOnStartup";
    private const string EnvironmentSetting = "Database__ApplyMigrationsOnStartup";
    private const string Baseline = "20260505150257_AddingSuperVisorRecord";
    private const string Unavailable = "Server=tcp:127.0.0.1,1;Database=NParkStartupTest_Unreachable;" +
        "Integrated Security=True;TrustServerCertificate=True;Connect Timeout=1;Connect Retry Count=0";
    private static readonly TimeSpan TimeoutLimit = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Testing", true)]
    [InlineData("Production", false)]
    [InlineData("Default", false)]
    public void AppSettingsProvideTheExpectedEnvironmentDefault(string environment, bool expected)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .AddJsonFile($"appsettings.{environment}.json", optional: true)
            .Build();

        Assert.Equal(expected, configuration.GetValue<bool>(Setting));
    }

    [SqlFact]
    public async Task EnabledStartupMigratesThenSeedsBeforeAnyWorkerStarts()
    {
        await using var database = await StartupDatabase.CreateAtBaselineAsync();
        await using var baselineDb = database.Open();
        var pending = (await baselineDb.Database.GetPendingMigrationsAsync()).ToArray();
        Assert.NotEmpty(pending);
        var seedingBegan = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishSeeding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new StartupProbe(async db =>
        {
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
            Assert.All(pending, migration => Assert.Contains(migration, applied));
            seedingBegan.SetResult();
            await finishSeeding.Task;
        });
        using var host = CreateHost(database.ConnectionString, true, probe);
        await host.StartAsync();
        var readiness = host.Services.GetRequiredService<ISystemReadiness>();
        try
        {
            await seedingBegan.Task.WaitAsync(TimeoutLimit);
            Assert.Equal(SystemReadinessStatus.Seeding, readiness.Status);
            Assert.False(probe.WorkerStarted);
        }
        finally
        {
            finishSeeding.TrySetResult();
        }

        await probe.WaitForWorkerAsync();
        Assert.True(readiness.IsReady);
        Assert.All(pending, migration => Assert.Contains(probe.Logs, l => l.Message.Contains(migration)));
        Assert.Contains(probe.Logs, l => l.Message.Contains("migrations completed successfully"));
        await host.StopAsync();
    }

    [SqlFact]
    public async Task UpToDateDatabaseSeedsWithEitherSettingAndMigrationsAreNotReapplied()
    {
        await using var database = await StartupDatabase.CreateAtBaselineAsync();
        await using var db = database.Open();
        await db.Database.MigrateAsync();
        var originalHistory = (await db.Database.GetAppliedMigrationsAsync()).ToArray();

        foreach (var enabled in new[] { true, true, false })
        {
            var probe = new StartupProbe();
            using var host = CreateHost(database.ConnectionString, enabled, probe);
            await host.StartAsync();
            await probe.WaitForWorkerAsync();
            Assert.True(probe.SeedingFinished);
            Assert.True(probe.WorkerStarted);
            Assert.Contains(probe.Logs, l => l.Message.Contains("schema is up to date"));
            Assert.DoesNotContain(probe.Logs, l => l.Message.Contains("Applying NPark database migrations"));
            Assert.Equal(originalHistory, (await db.Database.GetAppliedMigrationsAsync()).ToArray());
            await host.StopAsync();
        }
    }

    [SqlFact]
    public async Task StartupReleasesHistoricalReservationsBeforeWorkersAndRepairsOnlyOnce()
    {
        await using var database = await StartupDatabase.CreateAtBaselineAsync();
        var now = DateTime.UtcNow.AddDays(1);
        var states = new[] { GateOperationStatus.TimedOut, GateOperationStatus.Unknown, GateOperationStatus.Failed,
            GateOperationStatus.Completed, GateOperationStatus.Acknowledged, GateOperationStatus.Pending };
        var operations = states.Select((_, i) => new GateOperation(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
            (ushort)(i + 1), GateOperationType.Exit, now)).ToArray();
        await using (var db = database.Open())
        {
            await db.Database.MigrateAsync();
            db.AddRange(operations);
            await db.SaveChangesAsync();
            for (var i = 0; i < operations.Length - 1; i++)
            {
                var ack = states[i] switch
                {
                    GateOperationStatus.Completed or GateOperationStatus.Acknowledged => (byte?)0,
                    GateOperationStatus.Failed => (byte?)1,
                    _ => null
                };
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    UPDATE [GateOperations] SET [Status] = {(int)states[i]}, [PublishedAtUtc] = {now}, [ErrorCode] = 'LegacyEvidence',
                        [AcknowledgedAtUtc] = {(ack.HasValue ? now : (DateTime?)null)}, [AckStatusCode] = {ack}
                    WHERE [Id] = {operations[i].Id}
                    """);
            }
        }

        Dictionary<Guid, byte[]>? versions = null;
        for (var pass = 0; pass < 2; pass++)
        {
            var probe = new StartupProbe(async db =>
            {
                var current = await db.Set<GateOperation>().AsNoTracking().ToDictionaryAsync(x => x.Id);
                Assert.Equal(operations.Length, current.Count);
                for (var i = 0; i < operations.Length; i++)
                {
                    var original = operations[i];
                    var row = current[original.Id];
                    Assert.Equal((states[i], original.CommandId, original.ControllerId, original.GateId, original.TicketIdSnapshot),
                        (row.Status, row.CommandId, row.ControllerId, row.GateId, row.TicketIdSnapshot));
                    Assert.Equal(i == 5 ? original.ControllerId : (int?)null, row.ReservedControllerId);
                    Assert.Equal(i >= 4 ? original.TicketIdSnapshot : null, row.ReservedTicketId);
                    Assert.Equal(i < 5 ? now : (DateTime?)null, row.PublishedAtUtc);
                    Assert.Equal(i is 2 or 3 or 4 ? now : (DateTime?)null, row.AcknowledgedAtUtc);
                    Assert.Equal(i < 5 ? "LegacyEvidence" : null, row.ErrorCode);
                    Assert.Null(row.ReconciledAtUtc);
                    if (versions is not null)
                        Assert.Equal(versions[row.Id], row.RowVersion);
                }
                versions = current.ToDictionary(x => x.Key, x => x.Value.RowVersion);
            });
            using var host = CreateHost(database.ConnectionString, false, probe);
            await host.StartAsync();
            await probe.WaitForWorkerAsync();
            await host.StopAsync();
        }
    }

    [SqlFact]
    public async Task DisabledOrMissingSettingFailsReadinessAndBlocksSeedingWhenMigrationsArePending()
    {
        await using var database = await StartupDatabase.CreateAtBaselineAsync();
        await using var db = database.Open();
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToArray();
        Assert.NotEmpty(pending);

        foreach (var enabled in new bool?[] { false, null })
        {
            var probe = new StartupProbe();
            using var host = CreateHost(database.ConnectionString, enabled, probe);
            await host.StartAsync();
            await probe.WaitForFailureAsync(host);
            Assert.Contains(probe.Logs, l => l.Message.Contains(Setting));
            Assert.All(pending, migration => Assert.Contains(probe.Logs, l => l.Message.Contains(migration)));
            Assert.Contains(probe.Logs, l => l.Level == LogLevel.Warning && l.Message.Contains("disabled"));
            Assert.False(probe.SeedingStarted);
            Assert.False(probe.WorkerStarted);
            await host.StopAsync();
        }

        Assert.Equal(pending, (await db.Database.GetPendingMigrationsAsync()).ToArray());
    }

    [SqlFact]
    public async Task EnvironmentVariableOverridesDisabledSetting()
    {
        await using var database = await StartupDatabase.CreateAtBaselineAsync();
        var probe = new StartupProbe();
        var original = Environment.GetEnvironmentVariable(EnvironmentSetting);
        IHost host;
        try
        {
            Environment.SetEnvironmentVariable(EnvironmentSetting, "true");
            host = CreateHost(database.ConnectionString, false, probe, useEnvironmentVariables: true);
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvironmentSetting, original);
        }

        using (host)
        {
            await host.StartAsync();
            await probe.WaitForWorkerAsync();
            await using var db = database.Open();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.True(probe.SeedingFinished);
            await host.StopAsync();
        }
    }

    [SqlFact]
    public async Task CancellationDuringMigrationStopsInitialization()
    {
        await using var database = await StartupDatabase.CreateAtBaselineAsync();
        await using var db = database.Open();
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToArray();
        Assert.NotEmpty(pending);
        var interceptor = new PauseMigrationCommand();
        var probe = new StartupProbe();
        using var host = CreateHost(database.ConnectionString, true, probe, interceptor);
        await host.StartAsync();
        try
        {
            await interceptor.MigrationStarted.Task.WaitAsync(TimeoutLimit);
            Assert.Equal(SystemReadinessStatus.ApplyingMigrations, host.Services.GetRequiredService<ISystemReadiness>().Status);
        }
        finally
        {
            await host.StopAsync().WaitAsync(TimeoutLimit);
        }
        Assert.Contains(probe.Logs, l => l.Level == LogLevel.Information && l.Message.Contains("was canceled"));
        Assert.False(probe.SeedingStarted);
        Assert.False(probe.WorkerStarted);
        Assert.Equal(pending, (await db.Database.GetPendingMigrationsAsync()).ToArray());
    }

    [Theory]
    [InlineData(Unavailable)]
    [InlineData(@"Server=tcp:127.0.0.1\NParkMissing;Database=NParkStartupTest_Discovery;Integrated Security=True")]
    public async Task UnavailableDatabaseRetriesWithoutBlockingHostAndShutdownCancelsDelay(string unavailable)
    {
        var probe = new StartupProbe();
        var clock = new RetryClock();
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        Configure(builder, unavailable, true, probe);
        builder.Services.AddSingleton<TimeProvider>(clock);
        using var host = builder.Build();
        await host.StartAsync().WaitAsync(TimeoutLimit);
        var readiness = host.Services.GetRequiredService<ISystemReadiness>();
        var first = await clock.NextDelayAsync();
        Assert.Equal(SystemReadinessStatus.WaitingForDatabase, readiness.Status);
        Assert.False(readiness.IsReady);
        var dispatcher = host.Services.GetRequiredService<IGateOperationDispatcher>();
        Assert.Same(dispatcher, Assert.Single(host.Services.GetServices<IHostedService>().OfType<IGateOperationDispatcher>()));
        first.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        var second = await clock.NextDelayAsync();
        Assert.Single(probe.Logs, l => l.Level == LogLevel.Warning && l.Message.Contains("Database unavailable"));
        await host.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(second.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan));
        Assert.Contains(probe.Logs, l => l.Message.Contains("was canceled"));
        Assert.DoesNotContain(probe.Logs, l => l.Level == LogLevel.Critical);
        Assert.False(probe.SeedingStarted);
        Assert.False(probe.WorkerStarted);
    }

    [SqlFact]
    public async Task ATimeoutDuringSeedingIsNeverReplayed()
    {
        await using var database = new StartupDatabase();
        var probe = new StartupProbe(_ => throw new TimeoutException("Unknown write outcome"));
        using var host = CreateHost(database.ConnectionString, true, probe);
        await host.StartAsync();
        await probe.WaitForFailureAsync(host);
        Assert.Equal(1, probe.SeedCount);
        Assert.False(probe.WorkerStarted);
        Assert.DoesNotContain(probe.Logs, l => l.Message.Contains("Database unavailable"));
        await host.StopAsync();
    }

    [SqlFact]
    public async Task DelayedDatabaseRecoversOnSameHostAndReleasesWorkersAndAuthenticatedRequestsOnce()
    {
        await using var database = new StartupDatabase();
        var probe = new StartupProbe();
        var clock = new RetryClock();
        var attempts = 0;
        await using var app = CreateWebHost(database.ConnectionString, probe, services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            // Only the first initialization scope targets a closed loopback port.
            services.ConfigureDbContext<NParkDBContext>(options =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                    options.UseSqlServer(Unavailable);
            });
        });
        await app.StartAsync();
        var delay = await clock.NextDelayAsync();
        var readiness = app.Services.GetRequiredService<ISystemReadiness>();
        using var cancel = new CancellationTokenSource();
        var canceledWait = readiness.WaitUntilReadyAsync(cancel.Token);
        var otherWait = readiness.WaitUntilReadyAsync(CancellationToken.None);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledWait);
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/business");
        preflight.Headers.Add("Origin", "https://client.test");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(preflight)).StatusCode);
        await CheckUnavailableAsync(client, failed: false);
        Assert.Equal(1, attempts);
        Assert.False(probe.SeedingStarted);
        Assert.False(probe.WorkerStarted);
        Assert.Equal(0, probe.BusinessCalls);

        delay.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        await probe.WaitForWorkerAsync();
        await otherWait.WaitAsync(TimeoutLimit);
        Assert.True(readiness.WaitUntilReadyAsync(CancellationToken.None).IsCompletedSuccessfully);
        Assert.Equal(1, probe.SeedCount);
        Assert.Single(probe.Logs, l => l.Message.Contains("connectivity restored"));
        await using var db = database.Open();
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        await CheckHealthyAsync(client, "/health/live", "Healthy");
        await CheckHealthyAsync(client, "/health/ready", "Ready");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/business")).StatusCode);
        var secret = app.Configuration["Jwt:Secret"]!;
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken("test", "test", expires: DateTime.UtcNow.AddMinutes(1), signingCredentials: credentials);
        client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/business")).StatusCode);
        Assert.Equal(1, probe.BusinessCalls);
        await app.StopAsync();
        Assert.Single(probe.Logs, l => l.Message.Contains("system is ready"));
    }

    [Fact]
    public async Task InvalidConfigurationKeepsLivenessAndReturnsPermanentFailureWithoutRetryAdvice()
    {
        var probe = new StartupProbe();
        await using var app = CreateWebHost("InvalidSetting=private-value", probe);
        await app.StartAsync();
        await probe.WaitForFailureAsync(app);
        using var client = new HttpClient { BaseAddress = new Uri(Assert.Single(app.Urls)) };
        await CheckUnavailableAsync(client, failed: true);
        Assert.False(probe.SeedingStarted);
        Assert.False(probe.WorkerStarted);
        Assert.Equal(0, probe.BusinessCalls);
        await app.StopAsync();
    }

    private static async Task CheckHealthyAsync(HttpClient client, string path, string expected)
    {
        using var response = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(JsonSerializer.Serialize(new { status = expected }), await response.Content.ReadAsStringAsync());
    }

    private static async Task CheckUnavailableAsync(HttpClient client, bool failed)
    {
        await CheckHealthyAsync(client, "/health/live", "Healthy");
        foreach (var path in new[] { "/health/ready", "/business", "/health/live/extra", "/hubs/lpr/negotiate" })
        {
            using var response = path.EndsWith("/negotiate", StringComparison.Ordinal)
                ? await client.PostAsync(path, null) : await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal(failed ? null : TimeSpan.FromSeconds(7), response.Headers.RetryAfter?.Delta);
            var content = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("private-value", content);
            var body = JsonSerializer.Deserialize<JsonElement>(content);
            Assert.Equal(failed ? "DatabaseInitializationFailed" : "DatabaseNotReady", body.GetProperty("reasonCode").GetString());
            Assert.Equal(!failed, body.TryGetProperty("retryAfterSeconds", out var seconds));
            if (!failed)
                Assert.Equal(7, seconds.GetInt32());
            if (path == "/health/ready")
                Assert.Equal(failed ? "Failed" : "NotReady", body.GetProperty("status").GetString());
            else
            {
                Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
                Assert.Equal(503, body.GetProperty("status").GetInt32());
                Assert.Equal("about:blank", body.GetProperty("type").GetString());
            }
        }
    }

    private static WebApplication CreateWebHost(string connectionString, StartupProbe probe,
        Action<IServiceCollection>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        Configure(builder, connectionString, true, probe);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        configure?.Invoke(builder.Services);
        builder.Services.AddCors();
        var app = builder.Build();
        app.UseCors(policy => policy.AllowAnyOrigin().AllowAnyMethod());
        app.UseMiddleware<SystemReadinessMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapGet("/business", () => Interlocked.Increment(ref probe.BusinessCalls)).RequireAuthorization();
        return app;
    }

    internal static IHost CreateHost(string connectionString, bool? enabled, StartupProbe probe,
        DbCommandInterceptor? interceptor = null, bool useEnvironmentVariables = false)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        Configure(builder, connectionString, enabled, probe, useEnvironmentVariables);
        if (interceptor is not null)
            builder.Services.ConfigureDbContext<NParkDBContext>(options => options.AddInterceptors(interceptor));
        return builder.Build();
    }

    private static void Configure(IHostApplicationBuilder builder, string connectionString, bool? enabled, StartupProbe probe,
        bool useEnvironmentVariables = false)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Database"] = connectionString,
            ["Database:StartupRetry:ConnectionTimeoutSeconds"] = "1",
            ["Database:StartupRetry:IntervalSeconds"] = "7",
            ["Jwt:Issuer"] = "test",
            ["Jwt:Audience"] = "test",
            ["Jwt:Secret"] = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
            ["Mqtt:Host"] = "127.0.0.1",
            ["Mqtt:Port"] = "1",
            ["Mqtt:ClientId"] = "npark-startup-test",
            ["Mqtt:UseTls"] = "false",
            ["MqttHeartbeat:Enabled"] = "false",
            ["MqttNetworkSubscriber:Enabled"] = "false"
        };
        if (enabled.HasValue)
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { [Setting] = enabled.Value.ToString() });
        if (useEnvironmentVariables)
            builder.Configuration.AddEnvironmentVariables();
        // Never allow an inherited environment variable to redirect test SQL or MQTT.
        builder.Configuration.AddInMemoryCollection(settings);

        builder.Logging.SetMinimumLevel(LogLevel.Information).AddProvider(new StartupLoggerProvider(probe));
        builder.Services.Configure<HostOptions>(options => options.ServicesStartConcurrently = true);
        builder.Services.AddHostedService(sp => new WorkerProbe(probe, sp.GetRequiredService<ISystemReadiness>()));
        builder.Services.AddApplicationBootstrap();
        builder.Services.InfrastructureInjection(builder.Configuration);
        builder.Services.AddSingleton<IMqttCaptureSignalRNotifier, UnusedCaptureNotifier>();
        builder.Services.AddScoped<IEnsureSeeding>(services => new SeederProbe(
            services.GetRequiredService<NParkDBContext>(), probe));
    }

    internal sealed class StartupProbe(Func<NParkDBContext, Task>? seed = null)
    {
        private readonly TaskCompletionSource worker = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<StartupLog> Failure { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ConcurrentQueue<StartupLog> Logs { get; } = new();
        public int BusinessCalls;
        public int SeedCount;
        public bool SeedingStarted => SeedCount > 0;
        public bool SeedingFinished { get; private set; }
        public bool WorkerStarted => worker.Task.IsCompleted;

        public async Task WaitForWorkerAsync()
        {
            await Task.WhenAny(worker.Task, Failure.Task).WaitAsync(TimeoutLimit);
            Assert.False(Failure.Task.IsCompleted, string.Join(Environment.NewLine, Logs));
            await worker.Task;
        }

        public async Task<StartupLog> WaitForFailureAsync(IHost host)
        {
            var failure = await Failure.Task.WaitAsync(TimeoutLimit);
            Assert.Equal(SystemReadinessStatus.Failed, host.Services.GetRequiredService<ISystemReadiness>().Status);
            Assert.False(host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested);
            return failure;
        }

        public async Task SeedAsync(NParkDBContext db)
        {
            Interlocked.Increment(ref SeedCount);
            if (seed is not null)
                await seed(db);
            SeedingFinished = true;
        }

        public void StartWorker()
        {
            if (SeedingFinished)
                worker.SetResult();
            else
                worker.SetException(new InvalidOperationException("Worker started before seeding finished."));
        }
    }

    internal sealed record StartupLog(LogLevel Level, string Message, Exception? Exception);

    private sealed class StartupLoggerProvider(StartupProbe probe) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) =>
            new StartupLogger(probe, categoryName.StartsWith("NPark.Infrastructure.Services.Startup.", StringComparison.Ordinal));

        public void Dispose() { }
    }

    private sealed class StartupLogger(StartupProbe probe, bool record) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => record;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!record) return;
            var entry = new StartupLog(logLevel, formatter(state, exception), exception);
            probe.Logs.Enqueue(entry);
            if (logLevel == LogLevel.Critical)
                probe.Failure.TrySetResult(entry);
        }
    }

    private sealed class SeederProbe(NParkDBContext db, StartupProbe probe) : IEnsureSeeding
    {
        public Task SeedDatabaseAsync(CancellationToken cancellationToken = default) => probe.SeedAsync(db);
    }

    private sealed class WorkerProbe(StartupProbe probe, ISystemReadiness readiness) : BackgroundService
    {
        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            await readiness.WaitUntilReadyAsync(stoppingToken);
            probe.StartWorker();
        }
    }

    private sealed class RetryClock : TimeProvider
    {
        private readonly Channel<ITimer> delays = Channel.CreateUnbounded<ITimer>();

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != TimeSpan.FromSeconds(7))
                return base.CreateTimer(callback, state, dueTime, period);
            var timer = base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
            delays.Writer.TryWrite(timer);
            return timer;
        }

        public Task<ITimer> NextDelayAsync() => delays.Reader.ReadAsync().AsTask().WaitAsync(TimeoutLimit);
    }

    private sealed class UnusedCaptureNotifier : IMqttCaptureSignalRNotifier
    {
        public Task NotifyCaptureDetectedAsync(MqttCaptureDetectedResponse payload, CancellationToken cancellationToken)
            => Task.CompletedTask;
    }

    private sealed class PauseMigrationCommand : DbCommandInterceptor
    {
        public TaskCompletionSource MigrationStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("DROP INDEX [IX_TicketExceedTransactions_TicketIdSnapshot]",
                StringComparison.Ordinal))
            {
                MigrationStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return result;
        }
    }

    private sealed class StartupDatabase : IAsyncDisposable
    {
        private readonly string name = "NParkStartupTest_" + Guid.NewGuid().ToString("N");
        private readonly string serverConnection = new SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("NPARK_TEST_SQL")) { InitialCatalog = "master" }.ConnectionString;

        public string ConnectionString =>
            new SqlConnectionStringBuilder(serverConnection) { InitialCatalog = name }.ConnectionString;

        public NParkDBContext Open() =>
            new(new DbContextOptionsBuilder<NParkDBContext>().UseSqlServer(ConnectionString).Options);

        public static async Task<StartupDatabase> CreateAtBaselineAsync()
        {
            var database = new StartupDatabase();
            try
            {
                await using var db = database.Open();
                await db.Database.MigrateAsync(Baseline);
                return database;
            }
            catch
            {
                await database.DisposeAsync();
                throw;
            }
        }

        public async ValueTask DisposeAsync()
        {
            // This name is generated by the fixture and never comes from the configured connection string.
            using var pool = new SqlConnection(ConnectionString);
            SqlConnection.ClearPool(pool);
            await using var connection = new SqlConnection(serverConnection);
            await connection.OpenAsync();
            await using var command = new SqlCommand($"DROP DATABASE IF EXISTS [{name}];", connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
