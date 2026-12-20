using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Text.Json;
using BuildingBlock.Domain.Results;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private sealed class DashboardSqlProbe : DbCommandInterceptor
    {
        public readonly ConcurrentQueue<double> Durations = new();
        public readonly ConcurrentQueue<int> Errors = new();

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            Durations.Enqueue(data.Duration.TotalMilliseconds);
            return ValueTask.FromResult(result);
        }

        public override Task CommandFailedAsync(DbCommand command, CommandErrorEventData data, CancellationToken cancellationToken = default)
        {
            if (data.Exception is SqlException sql) Errors.Enqueue(sql.Number);
            return Task.CompletedTask;
        }
    }

    [SqlFact]
    public async Task DashboardSharedDatabaseContention()
    {
        const int rounds = 20;
        var probe = new DashboardSqlProbe();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 600,
            entranceSettings: SoftwareExitSettings(), sqlProbe: probe);
        var seed = await fixture.SeedAsync(true);
        await SetPricingModeAsync(fixture, PriceType.Exit);
        using var admin = await DashboardAdmin(fixture);
        using var exitCashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        using var entryCashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        await using var db = fixture.OpenDb();
        // Optional comparison on this fixture's disposable LocalDB catalog only.
        if (Environment.GetEnvironmentVariable("NPARK_TEST_DASHBOARD_SNAPSHOT") == "1")
        {
            var connection = db.Database.GetDbConnection();
            Assert.StartsWith(@"(localdb)\", connection.DataSource, StringComparison.OrdinalIgnoreCase);
            Assert.Matches("^NParkV2Test_[a-f0-9]{32}$", connection.Database);
            await db.Database.ExecuteSqlRawAsync("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON");
        }
        var isolation = await db.Database.SqlQuery<int>($"SELECT CAST(snapshot_isolation_state AS int) [Value] FROM sys.databases WHERE database_id=DB_ID()").SingleAsync();
        output.WriteLine($"Dashboard snapshot isolation enabled={isolation == 1}");
        var clock = fixture.Clock;
        var departures = new List<Ticket>();
        var collections = new List<Ticket>();
        var fines = new List<Ticket>();
        var used = new HashSet<string> { seed.UniqueCode };
        for (var n = 0; n < 2000; n++)
        {
            var at = clock.UtcNow.AddMinutes(-n - 1);
            var ticket = Ticket.Create(clock.ToBusinessTime(at), 20, seed.EntryGate, seed.EntryCashier, clock.BusinessDate, PriceType.Enter);
            if (!used.Add(ticket.UniqueCode)) { n--; continue; }
            ticket.ConfirmEntry(at);
            ticket.ConfirmBasePayment(seed.EntryCashier, seed.EntryGate, at);
            if (n < 70)
            {
                db.Add(ticket);
                if (n < rounds) departures.Add(ticket);
                else if (n < 2 * rounds) collections.Add(ticket);
                else if (n < 3 * rounds) fines.Add(ticket);
            }
            else
            {
                var op = new GateOperation(Guid.NewGuid(), ticket.Id, seed.ExitGate, seed.ExitCashier, 54321,
                    GateOperationType.Exit, at.AddMinutes(29), completionMode: GateOperationCompletionMode.Software);
                op.CompleteSoftwareExit(at.AddMinutes(30));
                ticket.CompleteExit(seed.ExitGate, clock.ToBusinessTime(at.AddMinutes(30)));
                db.AddRange(op, TicketArchive.CreateFromTicket(ticket, op.Id));
            }
        }
        await db.SaveChangesAsync();
        await ReadDashboard(admin, "overview");
        await ReadDashboard(admin, "finance/summary");
        const string waitSql = """
            SELECT COALESCE(SUM(row_lock_wait_in_ms + page_lock_wait_in_ms),0) AS [Value]
            FROM sys.dm_db_index_operational_stats(DB_ID(), NULL, NULL, NULL)
            """;
        var baseline = await db.Database.SqlQueryRaw<long>(waitSql).SingleAsync();
        var samples = new ConcurrentDictionary<string, ConcurrentQueue<double>>();
        var conflicts = new ConcurrentQueue<string>();
        var deadlocks = 0;
        var roundsWithRecovery = new List<double>();
        probe.Durations.Clear();
        probe.Errors.Clear();

        async Task<T> Measure<T>(string name, Func<Task<T>> execute)
        {
            var timer = Stopwatch.StartNew();
            var result = await execute();
            samples.GetOrAdd(name, _ => new()).Enqueue(timer.Elapsed.TotalMilliseconds);
            return result;
        }

        // Finish failed attempts only after the overlapping batch, keeping the same idempotency keys.
        async Task<T> Complete<T>(string name, Task<Result<T>> task, Func<Task<Result<T>>> retry)
        {
            var result = await task;
            if (result.IsFailure && result.Errors.Any(x => x.Code == "Common.Conflict"))
            {
                if (result.Errors.Any(x => x.Source == "SQLServer")) Interlocked.Increment(ref deadlocks);
                conflicts.Enqueue(name);
                result = await retry();
            }
            return Success(result);
        }
        async Task<JsonElement?> DashboardRead(string path)
        {
            using var response = await admin.GetAsync(Dashboard + path);
            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                var error = problem.RootElement.GetProperty("errors")[0];
                Assert.Equal("Common.Conflict", error.GetProperty("code").GetString());
                if (error.GetProperty("message").GetString() == "A concurrent database operation conflicted with this request.")
                    Interlocked.Increment(ref deadlocks);
                conflicts.Enqueue(path);
                return null;
            }
            response.EnsureSuccessStatusCode();
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.Clone();
        }
        for (var n = 0; n < rounds; n++)
        {
            var add = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), VehicleNumber = "CT " + (1000 + n) };
            var exit = new ExitTicketCommand { TicketId = departures[n].Id, RequestId = Guid.NewGuid() };
            var pay = Payment(seed, seed.OrdinaryId, 25, "mixed-" + n) with { TicketId = fines[n].Id };
            var settlement = new ConfirmParkingSettlement(Guid.NewGuid(), seed.EntryCashier, [new("Base", collections[n].Id)], 20);
            var enter = () => fixture.SendAsync(add, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
            var leave = () => fixture.SendAsync(exit, seed.ExitGate, seed.ExitCashier, "ExitCashier");
            var confirm = () => fixture.PayAsync(pay, seed);
            var collect = () => fixture.SendAsync(settlement, seed.EntryGate, seed.Supervisor, "Supervisor");
            var round = Stopwatch.StartNew();
            var overview = Measure("overview", () => DashboardRead("overview"));
            var finance = Measure("finance", () => DashboardRead("finance/summary"));
            var arrival = Measure("entry", enter);
            var departure = Measure("exit", leave);
            var payment = Measure("payment", confirm);
            var receipt = Measure("settlement", collect);
            await Task.WhenAll(overview, finance, arrival, departure, payment, receipt);
            var board = await overview ?? await ReadDashboard(admin, "overview");
            Assert.InRange(Data(board).GetProperty("capacity").GetProperty("occupiedAndReservedSlots").GetInt32(), 70, 72);
            var financial = await finance ?? await ReadDashboard(admin, "finance/summary");
            var revenue = Data(financial);
            Assert.Equal(revenue.GetProperty("totalConfirmedRevenue").GetDecimal(),
                revenue.GetProperty("paymentCohort").EnumerateArray().Sum(x => x.GetProperty("amount").GetDecimal()));
            var prepared = await Complete("entry", arrival, enter);
            await Complete("exit", departure, leave);
            await Complete("payment", payment, confirm);
            await Complete("settlement", receipt, collect);
            roundsWithRecovery.Add(round.Elapsed.TotalMilliseconds);
            await AcknowledgeEntryInDatabaseAsync(fixture, seed, prepared);
        }
        var waits = await db.Database.SqlQueryRaw<long>(waitSql).SingleAsync() - baseline;
        void Report(string name, IEnumerable<double> values)
        {
            var times = values.Order().ToArray();
            double P(double fraction) => times[(int)Math.Ceiling(fraction * times.Length) - 1];
            output.WriteLine($"{name} n={times.Length} P50={P(.5):F1} P95={P(.95):F1} max={times[^1]:F1} ms");
        }
        foreach (var sample in samples.OrderBy(x => x.Key)) Report(sample.Key, sample.Value);
        Report("round through recovery", roundsWithRecovery);
        Report("SQL reader", probe.Durations);
        output.WriteLine($"Row/page wait delta={waits} ms, mapped SQL deadlocks={deadlocks}, " +
            $"timeouts={probe.Errors.Count(x => x == -2)}, conflicts={conflicts.Count} [{string.Join(",", conflicts)}]");
        Assert.DoesNotContain(-2, probe.Errors);
        var final = Data(await ReadDashboard(admin, "overview")).GetProperty("capacity");
        Assert.Equal(71, final.GetProperty("vehiclesInside").GetInt32());
        Assert.Equal(0, final.GetProperty("reservedEntrySlots").GetInt32());
        Assert.Equal(rounds, await db.Set<TicketExceedTransaction>().CountAsync());
        Assert.Equal(rounds, await db.Set<TicketCollectionTransaction>().CountAsync());
    }
}
