using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Infrastructure;
using Xunit;

namespace NPark.Tests;

public sealed class PricingSchemeMigrationTests
{
    private const string Baseline = "20261126140423_AddGateOperationCompletionMode";
    private const string Migration = "20261201132947_SeparatePricingSchemeTypes";
    private static readonly DateTime Stamp = new(2026, 11, 28, 10, 0, 0, DateTimeKind.Utc);

    [SqlFact]
    public async Task PRC050_And_053_To_056_IdempotentUpgradeAndDownPreserveExistingRows() // BR-PRC-021
    {
        await using var db = OpenDisposableDatabase();
        try
        {
            await db.Database.MigrateAsync(Baseline);
            var entrance = await AddLegacySchemeAsync(db, "Entrance", true, false, 1, 1, null, 20.50m);
            var subscription = await AddLegacySchemeAsync(db, "Member", false, false, 1, 30, null, 500m);
            var exit = await AddLegacySchemeAsync(db, "Exit", false, true, 2, null, 1, 25.75m);
            var membership = await AddLegacyMembershipAsync(db, subscription);
            var order = await AddLegacyOrderAsync(db, exit, 1);
            var attachment = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.ParkingMembershipsAttachments (Id, FilePath, ParkingMembershipsId, CreatedOnUtc)
                VALUES ({attachment}, 'preserved.png', {membership}, {Stamp});
                """);

            var config = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Enter,
                VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
            db.Add(config);
            await db.SaveChangesAsync();
            // Use the pre-occupancy schema, just like the legacy pricing and membership inserts.
            var gateId = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.ParkingGate (Id, GateNumber, GateType, ParkingSystemConfigurationId, CreatedOnUtc, ControlIp)
                VALUES ({gateId}, 1, {(int)GateType.Entrance}, {config.Id}, {Stamp}, '43210');
                """);
            var role = Role.Create("Migration role", "Migration role", "Test role");
            db.Add(role);
            var cashier = User.Create("Migration Cashier", "cashier@example.test", "cashier", "fixture", "1", "1");
            cashier.SetRole(role.Id);
            db.Add(cashier);
            await db.SaveChangesAsync();
            var ticket = Ticket.Create(Stamp, 20.50m, gateId, cashier.Id, DateOnly.FromDateTime(Stamp), PriceType.Enter);
            ticket.ConfirmEntry(Stamp);
            ticket.ConfirmBasePayment(cashier.Id, gateId, Stamp);
            db.Add(ticket);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.ParkingSystemConfigurations SET PricingSchemaId = {entrance} WHERE Id = {config.Id}
                """);

            var script = db.GetService<IMigrator>().GenerateScript(Baseline, Migration, MigrationsSqlGenerationOptions.Idempotent);
            await ExecuteMigrationScriptAsync(db, script);
            await ExecuteMigrationScriptAsync(db, script);
            Assert.Equal(Migration, (await db.Database.GetAppliedMigrationsAsync()).Last());
            // This historical schema predates CategoryId.
            var schemes = await db.Set<PricingScheme>().AsNoTracking()
                .Select(x => new { x.Id, x.Type, x.Salary }).ToDictionaryAsync(x => x.Id);
            Assert.Equal(3, schemes.Count);
            Assert.Equal((PricingSchemeType.Entrance, 20.50m), (schemes[entrance].Type, schemes[entrance].Salary));
            Assert.Equal((PricingSchemeType.Subscription, 500m), (schemes[subscription].Type, schemes[subscription].Salary));
            Assert.Equal((PricingSchemeType.Exit, 25.75m), (schemes[exit].Type, schemes[exit].Salary));
            var savedMember = await db.Set<ParkingMemberships>().Include(x => x.Attachments).SingleAsync();
            Assert.Equal((membership, subscription, Stamp, Stamp.AddDays(30), "membership-card"),
                (savedMember.Id, savedMember.PricingSchemeId, savedMember.CreatedAt, savedMember.EndDate, savedMember.CardNumber));
            Assert.Equal(attachment, Assert.Single(savedMember.Attachments).Id);
            Assert.Equal(order, (await db.Set<OrderPricingSchema>().SingleAsync()).Id);
            Assert.Equal(entrance, (await db.Set<ParkingSystemConfiguration>().AsNoTracking().SingleAsync()).PricingSchemaId);
            var savedTicket = await db.Set<Ticket>().AsNoTracking().SingleAsync();
            Assert.Equal((ticket.Id, Stamp, 20.50m, BasePaymentStatus.Paid, (DateTime?)Stamp),
                (savedTicket.Id, savedTicket.StartDate, savedTicket.Price, savedTicket.BasePaymentStatus, savedTicket.BasePaymentConfirmedAtUtc));
            Assert.Equal(ticket.RowVersion, savedTicket.RowVersion);

            var constraint = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE dbo.PricingSchemes SET PricingSchemeType = 2 WHERE Id = {exit}"));
            Assert.Equal(547, constraint.Number);
            await db.Database.MigrateAsync(Baseline);
            await AssertLegacySchemaAsync(db);
            Assert.Equal(3, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM dbo.PricingSchemes").SingleAsync());
            Assert.Equal(500m, await db.Database.SqlQuery<decimal>(
                $"SELECT Salary AS [Value] FROM dbo.PricingSchemes WHERE Id = {subscription}").SingleAsync());
            Assert.Equal(attachment, await db.Database.SqlQuery<Guid>(
                $"SELECT Id AS [Value] FROM dbo.ParkingMembershipsAttachments WHERE ParkingMembershipsId = {membership}").SingleAsync());
            Assert.Equal(20.50m, await db.Database.SqlQuery<decimal>(
                $"SELECT Price AS [Value] FROM dbo.Tickets WHERE Id = {ticket.Id}").SingleAsync());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [SqlFact]
    public async Task PRC051_IncompatibleHistoricalRelationshipsAndFlagsRollBackMigration()
    {
        await using var db = OpenDisposableDatabase();
        try
        {
            await db.Database.MigrateAsync(Baseline);
            var entrance = await AddLegacySchemeAsync(db, "Entrance", true, false, 1, 1, null, 20m);
            var membership = await AddLegacyMembershipAsync(db, entrance);
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
            Assert.Equal(51120, error.Number);
            Assert.Contains(entrance.ToString(), error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("memberships=1", error.Message);
            await AssertLegacySchemaAsync(db);
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE dbo.ParkingMemberships WHERE Id = {membership}");

            var nonRepeated = await AddLegacySchemeAsync(db, "Subscription linked to exit", false, false, 2, null, 1, 25m);
            var order = await AddLegacyOrderAsync(db, nonRepeated, 1);
            error = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
            Assert.Equal(51120, error.Number);
            Assert.Contains("exit orders=1", error.Message);
            await AssertLegacySchemaAsync(db);
            await db.Database.ExecuteSqlInterpolatedAsync($"DELETE dbo.OrderPricingSchemas WHERE Id = {order}; DELETE dbo.PricingSchemes WHERE Id = {nonRepeated};");

            var invalid = await AddLegacySchemeAsync(db, "Invalid legacy flags", true, true, 2, null, 0, 20m);
            error = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
            Assert.Equal(51120, error.Number);
            Assert.Contains(invalid.ToString(), error.Message, StringComparison.OrdinalIgnoreCase);
            await AssertLegacySchemaAsync(db);
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    [SqlFact]
    public async Task PRC052_UnusedHistoricalPricingRequiresExplicitSameSessionApproval()
    {
        await using var db = OpenDisposableDatabase();
        try
        {
            await db.Database.MigrateAsync(Baseline);
            var unused = await AddLegacySchemeAsync(db, "Unused", false, false, 1, 30, null, 80m);
            var config = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Enter,
                VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
            db.Add(config);
            await db.SaveChangesAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                UPDATE dbo.ParkingSystemConfigurations SET PricingSchemaId = {unused} WHERE Id = {config.Id}
                """);
            var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
            Assert.Equal(51120, error.Number);
            Assert.Contains("deprecated configurations=1", error.Message);
            await AssertLegacySchemaAsync(db);

            var script = db.GetService<IMigrator>().GenerateScript(Baseline, Migration, MigrationsSqlGenerationOptions.Idempotent);
            await db.Database.OpenConnectionAsync();
            try
            {
                await db.Database.ExecuteSqlRawAsync("""
                    CREATE TABLE #NParkApprovedPricingSubscriptions (PricingSchemeId uniqueidentifier NOT NULL PRIMARY KEY);
                    """);
                await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT #NParkApprovedPricingSubscriptions VALUES ({unused});
                    """);
                await ExecuteMigrationScriptAsync(db, script);
                var plan = await db.Set<PricingScheme>().Select(x => new { x.Id, x.Type, x.Salary }).SingleAsync();
                Assert.Equal((unused, PricingSchemeType.Subscription, 80m), (plan.Id, plan.Type, plan.Salary));
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }

    private static NParkDBContext OpenDisposableDatabase()
    {
        var connection = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("NPARK_TEST_SQL"))
            { InitialCatalog = "NParkPricingTest_" + Guid.NewGuid().ToString("N") };
        return new NParkDBContext(new DbContextOptionsBuilder<NParkDBContext>().UseSqlServer(connection.ConnectionString).Options);
    }

    private static async Task ExecuteMigrationScriptAsync(NParkDBContext db, string script)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(batch))
                    await db.Database.ExecuteSqlRawAsync(batch);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static async Task AssertLegacySchemaAsync(NParkDBContext db)
    {
        Assert.Equal(Baseline, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
            "SELECT COALESCE(COL_LENGTH('dbo.PricingSchemes', 'PricingSchemeType'), 0) AS [Value]").SingleAsync());
    }

    private static async Task<Guid> AddLegacySchemeAsync(NParkDBContext db, string name,
        bool isEntrance, bool isRepeated, int duration, int? days, int? hours, decimal salary)
    {
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.PricingSchemes (Id, Name, DurationType, IsRepeated, Salary, TotalDays, TotalHours, IsEnterPriceSchema, CreatedOnUtc)
            VALUES ({id}, {name}, {duration}, {isRepeated}, {salary}, {days}, {hours}, {isEntrance}, {Stamp});
            """);
        return id;
    }

    private static async Task<Guid> AddLegacyMembershipAsync(NParkDBContext db, Guid scheme)
    {
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.ParkingMemberships (Id, Name, Phone, NationalId, VehicleNumber, CardNumber,
                PricingSchemeId, CreatedAt, EndDate, CreatedOnUtc)
            VALUES ({id}, 'Legacy member', '01000000000', '10000000000001', 'CAR', 'membership-card',
                {scheme}, {Stamp}, {Stamp.AddDays(30)}, {Stamp});
            """);
        return id;
    }

    private static async Task<Guid> AddLegacyOrderAsync(NParkDBContext db, Guid scheme, int position)
    {
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT dbo.OrderPricingSchemas (Id, PricingSchemaId, [Count], CreatedOnUtc)
            VALUES ({id}, {scheme}, {position}, {Stamp});
            """);
        return id;
    }
}
