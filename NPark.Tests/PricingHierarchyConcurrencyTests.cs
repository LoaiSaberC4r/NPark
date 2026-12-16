using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NPark.Domain.Entities;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlFact]
    public async Task PricingHierarchyDatabaseGuardsAgainstOutOfBandWrites()
    {
        await using var fixture = await Fixture.StartAsync();
        var (entrance, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var category = PricingSchemeCategory.Create("Parent", entrance.Type);
        db.Add(category);
        await db.SaveChangesAsync();
        var id = category.Id;

        async Task Reject(FormattableString sql, int number)
        {
            var ex = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(sql));
            Assert.Equal(number, ex.Number);
        }
        await Reject($"UPDATE PricingSchemes SET CategoryId={id} WHERE Id={plan.Id}", 547);
        await Reject($"UPDATE PricingSchemeCategories SET PricingSchemeType=4 WHERE Id={id}", 547);
        await Reject($"""
            INSERT PricingSchemeCategories (Id,Name,PricingSchemeType,CreatedOnUtc)
            VALUES (NEWID(),{category.Name},1,SYSUTCDATETIME())
            """, 2601);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE PricingSchemes SET CategoryId={id} WHERE Id={entrance.Id}");
        await Reject($"DELETE FROM PricingSchemeCategories WHERE Id={id}", 547);
        var duplicate = PricingScheme.CreateEntrance(entrance.Name, 10);
        db.Add(duplicate);
        await db.SaveChangesAsync();
        await Reject($"UPDATE PricingSchemes SET CategoryId={id} WHERE Id={duplicate.Id}", 2601);
        Assert.Equal(1, await db.Set<PricingScheme>().CountAsync(x => x.CategoryId == id));
    }

    [SqlFact]
    public async Task PricingHierarchyConcurrentCreationRenameAndDeleteAreAtomic()
    {
        await using var fixture = await Fixture.StartAsync();
        var seed = await fixture.SeedAsync();
        using var admin = await PricingAdminAsync(fixture, seed);
        await using var db = fixture.OpenDb();

        static async Task OneWinner(Task<HttpResponseMessage> left, Task<HttpResponseMessage> right)
        {
            var responses = await Task.WhenAll(left, right);
            Assert.Single(responses, r => r.IsSuccessStatusCode);
            var conflict = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            var body = await conflict.Content.ReadAsStringAsync();
            Assert.DoesNotContain("SqlException", body);
            Assert.DoesNotContain("UX_Pricing", body);
            Assert.DoesNotContain("stackTrace", body);
        }

        Task<HttpResponseMessage> Create() => admin.PostAsJsonAsync(Categories + "Add", new { name = "Race", pricingSchemeType = 1 });
        await OneWinner(Create(), Create());
        var parent = (await db.Set<PricingSchemeCategory>().AsNoTracking().SingleAsync()).Id;
        Task<HttpResponseMessage> Leaf(Guid categoryId, string name) =>
            admin.PostAsJsonAsync(EntranceCreate, new { categoryId, name, salary = 20 });
        await OneWinner(Leaf(parent, "One"), Leaf(parent, "One"));
        var first = (await db.Set<PricingScheme>().AsNoTracking().SingleAsync()).Id;
        var second = (await (await Leaf(parent, "Two")).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Task<HttpResponseMessage> Rename(Guid id, decimal price) => admin.PutAsJsonAsync(Pricing + "Update",
            new { id, name = "Shared", price });
        await OneWinner(Rename(first, 30), Rename(second, 40));
        var rows = await db.Set<PricingScheme>().AsNoTracking().ToListAsync();
        var winner = Assert.Single(rows, row => row.Name == "Shared");
        Assert.Equal(winner.Id == first ? 30 : 40, winner.Salary);
        Assert.Equal(20, Assert.Single(rows, row => row.Name != "Shared").Salary);

        var other = await AddCategoryAsync(admin, "Different");
        Task<HttpResponseMessage> RenameCategory(Guid id) => admin.PutAsJsonAsync(Categories + "Update", new { id, name = "Shared" });
        await OneWinner(RenameCategory(parent), RenameCategory(other));
        Assert.Equal(1, await db.Set<PricingSchemeCategory>().CountAsync(x => x.Name == "Shared"));

        foreach (var moving in new[] { false, true })
        {
            var target = await AddCategoryAsync(admin, "Target" + moving);
            var writer = moving
                ? admin.PutAsJsonAsync(Pricing + "Update", new { id = first, name = "Move", categoryId = target, price = 60 })
                : Leaf(target, "New");
            var delete = admin.DeleteAsync(Categories + "Delete?Id=" + target);
            await Task.WhenAll(writer, delete);
            var saved = await writer;
            var deleted = await delete;
            Assert.NotEqual(saved.IsSuccessStatusCode, deleted.IsSuccessStatusCode);
            Assert.Equal(saved.IsSuccessStatusCode, await db.Set<PricingSchemeCategory>().AnyAsync(x => x.Id == target));
            Assert.Equal(saved.IsSuccessStatusCode ? 1 : 0, await db.Set<PricingScheme>().CountAsync(x => x.CategoryId == target));
            if (saved.IsSuccessStatusCode)
                Assert.Equal(HttpStatusCode.Conflict, deleted.StatusCode);
            else
                Assert.True(saved.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Conflict);
        }
    }
}
