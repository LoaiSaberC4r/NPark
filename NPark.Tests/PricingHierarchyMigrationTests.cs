using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NPark.Domain.Entities;
using NPark.Domain.FileNames;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlFact]
    public async Task PricingHierarchyIdempotentUpgradeAndDisposableRollbackPreserveReferences()
    {
        const string previous = "20261214200240_ParkingFinancialSettlementV2";
        const string current = "20261216111533_AddPricingSchemeHierarchy";
        await using var fixture = await Fixture.StartAsync(recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync();
        var (entrance, plan, exit) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        var receipt = Success(await fixture.SendAsync(Register(plan.Id), seed.EntryGate, admin.Id, "Admin", "CreateMemberships"));
        var ticket = await db.Set<Ticket>().AsNoTracking().SingleAsync();
        var tier = OrderPricingSchema.Create((await db.Set<PricingScheme>().FindAsync(exit.Id))!, 1);
        db.Add(tier);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // Rehearse from a populated pre-hierarchy schema in the fixture database only.
        await db.Database.MigrateAsync(previous);
        Assert.Equal(previous, (await db.Database.GetAppliedMigrationsAsync()).Last());
        var script = db.GetService<IMigrator>().GenerateScript(previous, current, MigrationsSqlGenerationOptions.Idempotent);
        Assert.DoesNotMatch(@"(?im)^\s*(UPDATE|DELETE|TRUNCATE|DROP)\s", script);
        await db.Database.OpenConnectionAsync();
        try
        {
            for (var pass = 0; pass < 2; pass++)
                foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase))
                    if (!string.IsNullOrWhiteSpace(batch))
                        await db.Database.ExecuteSqlRawAsync(batch);
        }
        finally { await db.Database.CloseConnectionAsync(); }

        Assert.Single(await db.Database.GetAppliedMigrationsAsync(), id => id == current);
        Assert.Equal(current, (await db.Database.GetAppliedMigrationsAsync()).Last());
        await db.Database.MigrateAsync(); // Bring later, independent migrations back before using the current model.
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Empty(await db.Set<PricingSchemeCategory>().ToListAsync());
        var leaves = await db.Set<PricingScheme>().ToDictionaryAsync(x => x.Id);
        Assert.Equal(3, leaves.Count);
        foreach (var scheme in new[] { entrance, plan, exit })
        {
            var saved = leaves[scheme.Id];
            Assert.Null(saved.CategoryId);
            Assert.Equal((scheme.Name, scheme.Salary, scheme.Type), (saved.Name, saved.Salary, saved.Type));
        }
        var savedMember = await db.Set<ParkingMemberships>().SingleAsync();
        Assert.Equal((receipt.MembershipId, receipt.NewEndDate, plan.Id),
            (savedMember.Id, savedMember.EndDate, savedMember.PricingSchemeId));
        var savedOrder = await db.Set<OrderPricingSchema>().SingleAsync();
        Assert.Equal((tier.Id, 1, exit.Id), (savedOrder.Id, savedOrder.Count, savedOrder.PricingSchemaId));
        var payment = await db.Set<MembershipTransaction>().SingleAsync();
        Assert.Equal((receipt.TransactionId, receipt.Amount, receipt.HistoryId),
            (payment.Id, payment.Amount, payment.MembershipHistoryId));
        var history = await db.Set<MembershipHistory>().SingleAsync();
        Assert.Equal((plan.Id, plan.Salary), (history.PricingSchemeId, history.PricingSchemePrice));
        var savedTicket = await db.Set<Ticket>().AsNoTracking().SingleAsync();
        Assert.Equal((ticket.Id, ticket.Price, ticket.BasePaymentConfirmedAtUtc),
            (savedTicket.Id, savedTicket.Price, savedTicket.BasePaymentConfirmedAtUtc));
        Assert.Equal(ticket.RowVersion, savedTicket.RowVersion);

        var category = PricingSchemeCategory.Create("Temporary", plan.Type);
        db.Add(category);
        leaves[plan.Id].AssignCategory(category);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync(previous);
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("""
            SELECT CASE WHEN COL_LENGTH('dbo.PricingSchemes','CategoryId') IS NULL
                AND OBJECT_ID('dbo.PricingSchemeCategories') IS NULL THEN 1 ELSE 0 END AS [Value]
            """).SingleAsync());
        Assert.Equal(3, await db.Set<PricingScheme>().CountAsync());
        Assert.Equal(receipt.TransactionId, (await db.Set<MembershipTransaction>().SingleAsync()).Id);
        await db.Database.MigrateAsync();
        Assert.Empty(await db.Set<PricingSchemeCategory>().ToListAsync());
        Assert.Null((await db.Set<PricingScheme>().FindAsync(plan.Id))!.CategoryId);
    }
}
