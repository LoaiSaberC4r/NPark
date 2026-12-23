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

public sealed class MembershipMigrationTests
{
    private const string Baseline = "20261201143440_AddAcknowledgedEntryTicketIssuance";
    private const string Upgrade = "20261214161522_AddMembershipLifecycleFinancialIntegration";

    private const string Finance = "20261214200240_ParkingFinancialSettlementV2";

    // Seed through the pre-finance mappings, before the new columns exist.
    private sealed class LegacyContext(DbContextOptions<NParkDBContext> options) : NParkDBContext(options)
    {
        protected override void OnModelCreating(ModelBuilder model)
        {
            base.OnModelCreating(model);
            model.Entity<ParkingGate>().Ignore(g => g.OccupancyId).Ignore(g => g.OccupancySessionId);
            model.Ignore<PricingSchemeCategory>();
            model.Ignore<GateSettlement>();
            model.Entity<PricingScheme>().Ignore(x => x.Category).Ignore(x => x.CategoryId);
            model.Entity<TicketCollectionTransaction>().Ignore(t => t.GateSettlementId).Ignore(t => t.RequestId).Ignore(t => t.RequestFingerprint).Ignore(t => t.SettledAtUtc);
            model.Entity<TicketCollectionTransactionTicket>().Ignore(t => t.PaymentConfirmedAtUtc).Ignore(t => t.PricingModeSnapshot);
            model.Entity<TicketExceedTransaction>().Ignore(t => t.ExpectedValidExitDate);
        }
    }

    [SqlFact]
    public async Task MembershipUpgradeTwicePreservesLegacyMembersAndParkingLedger()
    {
        var sql = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("NPARK_TEST_SQL"))
            { InitialCatalog = "NParkMembershipTest_" + Guid.NewGuid().ToString("N") };
        await using var db = new NParkDBContext(new DbContextOptionsBuilder<NParkDBContext>().UseSqlServer(sql.ConnectionString).Options);
        try
        {
            await db.Database.MigrateAsync(Baseline);
            await using var legacy = new LegacyContext(new DbContextOptionsBuilder<NParkDBContext>().UseSqlServer(sql.ConnectionString).Options);
            var start = new DateTime(2026, 12, 1, 13, 24, 12).AddTicks(12345);
            var date = DateOnly.FromDateTime(start);
            var paid = DateTime.SpecifyKind(start.AddHours(-2), DateTimeKind.Utc);
            var plan = PricingScheme.CreateSubscription("Original", DurationType.Days, null, null, 70, 30, null);
            var config = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Enter, VehiclePassengerData.ScannerId,
                PrintType.QrCode, true, true, true, null);
            var role = Role.Create("Legacy", "Legacy", "Legacy role");
            var sanction = Sanction.Create("Original", "Legacy", 15);
            legacy.AddRange(config, role, plan, sanction);
            await legacy.SaveChangesAsync();
            var entry = ParkingGate.Create(1, GateType.Entrance, config.Id, controlIp: "1001");
            var exit = ParkingGate.Create(2, GateType.Exit, config.Id, controlIp: "1002");
            var user = User.Create("Original", "legacy@example.test", "legacy", "test", "123", "1");
            var supervisor = User.Create("Supervisor", "sup@example.test", "supervisor", "test", "234", "2");
            user.SetRole(role.Id);
            supervisor.SetRole(role.Id);
            var member = ParkingMemberships.Create("Original", "123", "234", "CAR 1", "Card", plan, start, start.AddDays(30));
            member.AddAttachment("original.png");
            var expired = ParkingMemberships.Create("Expired", "999", "888", "CAR 2", "Card2", plan, start.AddDays(-30), start);
            legacy.AddRange(entry, exit, user, supervisor, member, expired);
            await legacy.SaveChangesAsync();
            var active = Ticket.Create(start, 20, entry.Id, user.Id, date, PriceType.Enter);
            var past = Ticket.Create(start, 30, entry.Id, user.Id, date, PriceType.Enter);
            foreach (var ticket in new[] { active, past })
            {
                ticket.ConfirmBasePayment(user.Id, entry.Id, paid);
                ticket.ConfirmEntry(paid);
            }
            past.CompleteExit(exit.Id, start.AddHours(1));
            var archive = TicketArchive.CreateFromTicket(past, Guid.NewGuid());
            var penalty = TicketExceedTransaction.Create(active, 0, 15, exit.Id, user.Id, [sanction],
                paid, start, "original", SanctionClassification.Ordinary, null, null, "[]");
            var collection = TicketCollectionTransaction.Create(TicketCollectionTransactionType.EnterTickets,
                entry.Id, supervisor.Id, start.AddMinutes(1));
            collection.AddTicket(TicketCollectionTransactionTicket.CreateFromTicket(collection.Id, active));
            collection.BuildLinesFromTickets();
            active.SetCollected(supervisor.Id, collection.CollectedAt);
            legacy.AddRange(active, archive, penalty, collection);
            await legacy.SaveChangesAsync();
            legacy.ChangeTracker.Clear();

            var script = db.GetService<IMigrator>().GenerateScript(Baseline, Upgrade, MigrationsSqlGenerationOptions.Idempotent);
            Assert.DoesNotMatch(@"(?im)^\s*(DROP|TRUNCATE|DELETE|UPDATE|ALTER)\s", script);
            await db.Database.OpenConnectionAsync();
            try
            {
                for (var i = 0; i < 2; i++)
                    foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                        if (!string.IsNullOrWhiteSpace(batch)) await db.Database.ExecuteSqlRawAsync(batch);
            }
            finally { await db.Database.CloseConnectionAsync(); }

            Assert.Equal(Upgrade, (await db.Database.GetAppliedMigrationsAsync()).Last());
            var delta = db.GetService<IMigrator>().GenerateScript(Upgrade, Finance, MigrationsSqlGenerationOptions.Idempotent);
            Assert.DoesNotMatch(@"(?im)^\s*(DROP|TRUNCATE|DELETE|UPDATE)\s", delta);
            await db.Database.OpenConnectionAsync();
            try
            {
                for (var i = 0; i < 2; i++)
                    foreach (var batch in Regex.Split(delta, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                        if (!string.IsNullOrWhiteSpace(batch)) await db.Database.ExecuteSqlRawAsync(batch);
            }
            finally { await db.Database.CloseConnectionAsync(); }
            Assert.Equal(Finance, (await db.Database.GetAppliedMigrationsAsync()).Last());
            await db.Database.MigrateAsync();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            Assert.False(db.Database.HasPendingModelChanges());
            var saved = await db.Set<ParkingMemberships>().Include(x => x.Attachments).SingleAsync(x => x.Id == member.Id);
            Assert.Equal((plan.Id, start, start.AddDays(30), "Card"), (saved.PricingSchemeId, saved.CreatedAt, saved.EndDate, saved.CardNumber));
            Assert.Equal(member.Attachments.Single().Id, Assert.Single(saved.Attachments).Id);
            Assert.Equal(start, (await db.Set<ParkingMemberships>().SingleAsync(x => x.Id == expired.Id)).EndDate);
            var live = await db.Set<Ticket>().SingleAsync();
            var archived = await db.Set<TicketArchive>().SingleAsync();
            var fine = await db.Set<TicketExceedTransaction>().SingleAsync();
            var settled = await db.Set<TicketCollectionTransaction>().Include(x => x.Tickets).SingleAsync();
            Assert.Equal((active.Id, archive.Id, penalty.Id, collection.Id), (live.Id, archived.Id, fine.Id, settled.Id));
            Assert.Equal((20m, 30m, 15m, 20m), (live.Price, archived.Price, fine.ExceedAmount, settled.TotalAmountCollected));
            Assert.Equal(active.RowVersion, live.RowVersion);
            Assert.Equal(archive.RowVersion, archived.RowVersion);
            Assert.False(archived.IsCollected);
            Assert.Null(settled.RequestId);
            Assert.Null(settled.GateSettlementId);
            Assert.Null(settled.Tickets.Single().PaymentConfirmedAtUtc);
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
                "UPDATE dbo.TicketCollectionTransactions SET TotalAmountCollected=0"));
            Assert.Equal(penalty.RowVersion, fine.RowVersion);
            Assert.Equal(paid, live.BasePaymentConfirmedAtUtc);
            Assert.Equal(paid, archived.BasePaymentConfirmedAtUtc);
            Assert.Equal(paid, fine.PaymentConfirmedAtUtc);
            Assert.Equal(collection.Tickets.Single().Id, Assert.Single(settled.Tickets).Id);
            Assert.Empty(await db.Set<MembershipHistory>().ToListAsync());
            Assert.Empty(await db.Set<MembershipTransaction>().ToListAsync());
            Assert.Empty(await db.Set<MembershipSettlement>().ToListAsync());
            Assert.Equal(13, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.foreign_keys
                WHERE OBJECT_NAME(parent_object_id) LIKE 'Membership%' AND is_disabled = 0 AND delete_referential_action = 0
                """).SingleAsync());
            Assert.Equal(3, await db.Database.SqlQueryRaw<int>("""
                SELECT COUNT(*) AS [Value] FROM sys.triggers WHERE name LIKE 'TR_Membership%' AND is_disabled = 0
                """).SingleAsync());
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
