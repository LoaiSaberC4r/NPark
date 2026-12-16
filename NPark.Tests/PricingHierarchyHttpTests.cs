using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi.Models;
using NPark.Api.Attribute;
using NPark.Api.Controllers;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using Swashbuckle.AspNetCore.Swagger;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const string Pricing = "/api/PricingSchema/";
    private const string Categories = "/api/PricingSchemeCategory/";
    private const string EntranceCreate = Pricing + "create-enter-pricing-schema";
    private static readonly string[] SelectionRoutes = ["enter-price-schema-for-selection", "GetWithoudPagination", "GetRepeated"];

    private static async Task<HttpClient> PricingAdminAsync(Fixture fixture, Seed seed)
    {
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(user => user.RoleId == SystemRoles.AdminRoleId);
        return await fixture.CreateHttpClientAsync(seed.EntryGate, admin.Id);
    }

    private static async Task<Guid> AddCategoryAsync(HttpClient admin, string name, int type = 1)
    {
        var response = await admin.PostAsJsonAsync(Categories + "Add", new { name, pricingSchemeType = type });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var category = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(name.Trim(), category.GetProperty("name").GetString());
        Assert.Equal(type, category.GetProperty("pricingSchemeType").GetInt32());
        Assert.Equal(0, category.GetProperty("childrenCount").GetInt32());
        return category.GetProperty("id").GetGuid();
    }

    [SqlFact]
    public async Task PricingHierarchyManagementProtectsNamesAssignmentsAndPermissions()
    {
        await using var fixture = await Fixture.StartAsync();
        var seed = await fixture.SeedAsync();
        using var admin = await PricingAdminAsync(fixture, seed);
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        using var anonymous = new HttpClient { BaseAddress = admin.BaseAddress };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(Categories + "GetAll")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(Categories + "GetAll")).StatusCode);
        var payload = new { name = "Civilian", pricingSchemeType = 1 };
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync(Categories + "Add", payload)).StatusCode);
        const HttpStatusCode invalid = HttpStatusCode.UnprocessableEntity;
        await AssertPricingProblemAsync(await admin.PostAsJsonAsync(Categories + "Add", payload with { name = " " }),
            invalid, "Validation.PricingCategory.Name.Invalid");
        await AssertPricingProblemAsync(await admin.PostAsJsonAsync(Categories + "Add", payload with { pricingSchemeType = 99 }),
            invalid, "Validation.PricingCategory.Type.Invalid");
        await AssertPricingProblemAsync(await admin.GetAsync(Categories + "GetAll?pricingSchemeType=99"),
            invalid, "Validation.PricingCategory.Type.Invalid");
        var a = await AddCategoryAsync(admin, " Civilian ");
        var b = await AddCategoryAsync(admin, "Military");
        var subscription = await AddCategoryAsync(admin, "Civilian", 2);
        var exit = await AddCategoryAsync(admin, "Civilian", 3);
        var rename = new { id = a, name = "Cars" };
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PutAsJsonAsync(Categories + "Update", rename)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.DeleteAsync(Categories + "Delete?Id=" + a)).StatusCode);
        await AssertPricingProblemAsync(await admin.PostAsJsonAsync(Categories + "Add", payload),
            HttpStatusCode.Conflict, "PricingCategory.Name.AlreadyExists");
        await AssertPricingProblemAsync(await admin.PutAsJsonAsync(Categories + "Update", rename with { name = " Military " }),
            HttpStatusCode.Conflict, "PricingCategory.Name.AlreadyExists");
        await AssertPricingProblemAsync(await admin.PutAsJsonAsync(Categories + "Update", new { id = a, name = "Car", pricingSchemeType = 3 }),
            invalid, "PricingCategory.Type.Immutable");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(Categories + "Update", rename)).StatusCode);

        var car = new { name = " Car ", salary = 20m, categoryId = a };
        foreach (var (id, status, code) in new[]
        {
            (Guid.Empty, invalid, "Validation.PricingScheme.CategoryId.Invalid"),
            (Guid.NewGuid(), HttpStatusCode.NotFound, "PricingCategory.NotFound"),
            (subscription, invalid, "PricingCategory.TypeMismatch")
        })
            await AssertPricingProblemAsync(await admin.PostAsJsonAsync(EntranceCreate, car with { categoryId = id }), status, code);

        var first = await admin.PostAsJsonAsync(EntranceCreate, car);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var row = await first.Content.ReadFromJsonAsync<JsonElement>();
        var scheme = row.GetProperty("id").GetGuid();
        Assert.Equal("Cars", row.GetProperty("categoryName").GetString());
        Assert.Equal(a, row.GetProperty("categoryId").GetGuid());
        Assert.Equal("Car", row.GetProperty("name").GetString());
        await AssertPricingProblemAsync(await admin.PostAsJsonAsync(EntranceCreate, car with { name = "Car" }),
            HttpStatusCode.Conflict, "PricingScheme.Name.AlreadyExistsInCategory");
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(EntranceCreate, car with { categoryId = b })).StatusCode);
        var standalone = new { name = "Car", salary = 20 };
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(EntranceCreate, standalone)).StatusCode);
        await AssertPricingProblemAsync(await admin.PostAsJsonAsync(EntranceCreate, standalone), HttpStatusCode.Conflict,
            "EnterPriceSchema.Name.AlreadyExists");
        var hour = new { name = "Car", durationType = 2, totalHours = 1, isRepeated = true, price = 30, categoryId = (Guid?)exit };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(Pricing + "Add", hour)).StatusCode);
        await AssertPricingProblemAsync(await admin.PostAsJsonAsync(Pricing + "Add", hour), HttpStatusCode.Conflict,
            "PricingScheme.Name.AlreadyExistsInCategory");
        await AssertPricingProblemAsync(await admin.PostAsJsonAsync(Pricing + "Add", hour with { categoryId = a }),
            invalid, "PricingCategory.TypeMismatch");
        await AssertPricingProblemAsync(await admin.PostAsJsonAsync(Pricing + "Add", hour with { categoryId = null }),
            invalid, "Validation.AsyncPredicateValidator");
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(Pricing + "Add", hour with { name = "Hour", categoryId = null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsJsonAsync(EntranceCreate, standalone with { name = "Hour" })).StatusCode);
        await AssertPricingProblemAsync(await admin.DeleteAsync(Categories + "Delete?Id=" + a),
            HttpStatusCode.Conflict, "PricingCategory.Delete.HasChildren");

        var all = await admin.GetFromJsonAsync<JsonElement[]>(Categories + "GetAll");
        Assert.Equal(4, all!.Length);
        var plans = await admin.GetFromJsonAsync<JsonElement[]>(Categories + "GetAll?pricingSchemeType=2");
        Assert.Equal(0, Assert.Single(plans!).GetProperty("childrenCount").GetInt32());
        Assert.Equal(1, all[0].GetProperty("childrenCount").GetInt32());
        var page = await admin.GetFromJsonAsync<JsonElement>(Pricing + $"GetAll?pricingSchemeType=1&categoryId={a}&searchText=Car");
        Assert.Equal("Cars", Assert.Single(page.GetProperty("data").EnumerateArray()).GetProperty("categoryName").GetString());
        var flatPage = await admin.GetFromJsonAsync<JsonElement>(Pricing + "GetAll?standaloneOnly=true&pageNumber=2&pageSize=1");
        Assert.Equal(3, flatPage.GetProperty("totalItems").GetInt32());
        Assert.Equal(JsonValueKind.Null, Assert.Single(flatPage.GetProperty("data").EnumerateArray()).GetProperty("categoryId").ValueKind);
        await AssertPricingProblemAsync(await admin.GetAsync(Pricing + $"GetAll?categoryId={a}&standaloneOnly=true"),
            invalid, "PricingScheme.CategoryFilter.Conflict");

        var change = new { id = scheme, name = "Car", price = 45, categoryId = (Guid?)b };
        Task<HttpResponseMessage> Update(object item) => admin.PutAsJsonAsync(Pricing + "Update", item);
        await AssertPricingProblemAsync(await Update(change), HttpStatusCode.Conflict, "PricingScheme.Name.AlreadyExistsInCategory");
        await AssertPricingProblemAsync(await Update(change with { categoryId = null }), HttpStatusCode.Conflict, "EnterPriceSchema.Name.AlreadyExists");
        await AssertPricingProblemAsync(await Update(change with { categoryId = Guid.Empty }), invalid, "Validation.PricingScheme.CategoryId.Invalid");
        await AssertPricingProblemAsync(await Update(change with { categoryId = subscription }), invalid, "PricingCategory.TypeMismatch");
        await AssertPricingProblemAsync(await Update(change with { categoryId = Guid.NewGuid() }), HttpStatusCode.NotFound, "PricingCategory.NotFound");
        await using var db = fixture.OpenDb();
        Task<PricingScheme> Reload() => db.Set<PricingScheme>().AsNoTracking().SingleAsync(x => x.Id == scheme);
        var original = await Reload();
        Assert.Equal((a, 20m), (original.CategoryId, original.Salary));
        Assert.Equal(HttpStatusCode.NoContent, (await Update(change with { name = "Bus" })).StatusCode);
        Assert.Equal(b, (await Reload()).CategoryId);
        await AssertPricingProblemAsync(await Update(new { id = scheme, name = "Car", price = 40 }),
            HttpStatusCode.Conflict, "PricingScheme.Name.AlreadyExistsInCategory");
        Assert.Equal(HttpStatusCode.NoContent, (await Update(new { id = scheme, name = "Bus", price = 55 })).StatusCode);
        Assert.Equal(b, (await Reload()).CategoryId);
        Assert.Equal(HttpStatusCode.NoContent, (await Update(change with { name = "Bus", categoryId = null })).StatusCode);
        Assert.Null((await Reload()).CategoryId);
        Assert.Equal(HttpStatusCode.NoContent, (await Update(new { id = scheme, name = "Car", price = 11 })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync(Categories + "Delete?Id=" + a)).StatusCode);
        await AssertPricingProblemAsync(await admin.DeleteAsync(Categories + "Delete?Id=" + a), HttpStatusCode.NotFound, "PricingCategory.NotFound");
    }

    private sealed class PricingSqlProbe : DbCommandInterceptor
    {
        private int reads;
        public bool FailRead { get; set; }
        public int TakeCount() => Interlocked.Exchange(ref reads, 0);

        private void Count(DbCommand command)
        {
            if (command.CommandText.Contains("[PricingSchemes]") || command.CommandText.Contains("[PricingSchemeCategories]"))
            {
                if (FailRead)
                    throw new InvalidOperationException("Simulated private database diagnostic");
                Interlocked.Increment(ref reads);
            }
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Count(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Count(command);
            return ValueTask.FromResult(result);
        }
    }

    [SqlFact]
    public async Task PricingHierarchyOneProjectedSelectPerTreePreservesFlatContracts()
    {
        var probe = new PricingSqlProbe();
        await using var fixture = await Fixture.StartAsync(sqlProbe: probe);
        var seed = await fixture.SeedAsync();
        using var admin = await PricingAdminAsync(fixture, seed);
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(Pricing + "GetRepeated?view=tree")).StatusCode);
        await using var db = fixture.OpenDb();
        foreach (var type in Enum.GetValues<PricingSchemeType>())
        {
            var url = Pricing + SelectionRoutes[(int)type - 1];
            var client = type == PricingSchemeType.Exit ? admin : cashier;
            var empty = await client.GetFromJsonAsync<JsonElement>(url + "?view=tree");
            Assert.Empty(empty.GetProperty("categories").EnumerateArray());
            Assert.Empty(empty.GetProperty("standaloneSchemes").EnumerateArray());
            foreach (var invalid in new[] { "?view=bad", "?view=", "?view=flat&view=tree" })
                await AssertPricingProblemAsync(await client.GetAsync(url + invalid), HttpStatusCode.UnprocessableEntity,
                    "PricingScheme.SelectionView.Invalid");

            foreach (var group in new[] { "Z", "A", "M", "Empty", null })
            {
                var parent = group == null ? null : PricingSchemeCategory.Create(group, type);
                if (parent != null) db.Add(parent);
                if (group == "Empty") continue;
                foreach (var name in new[] { "Van", "Car" })
                {
                    var leaf = type switch
                    {
                        PricingSchemeType.Entrance => PricingScheme.CreateEntrance(name, 20),
                        PricingSchemeType.Subscription => PricingScheme.CreateSubscription(name, DurationType.Days, null, null, 500, 30, null),
                        _ => PricingScheme.CreateExit(name, 5, 1)
                    };
                    if (parent != null) leaf.AssignCategory(parent);
                    db.Add(leaf);
                }
            }
            await db.SaveChangesAsync();
            var legacy = await client.GetStringAsync(url);
            Assert.Equal(legacy, await client.GetStringAsync(url + "?view=flat"));
            var flat = JsonSerializer.Deserialize<JsonElement[]>(legacy)!;
            Assert.Equal(8, flat.Length);
            probe.TakeCount();
            var tree = await client.GetFromJsonAsync<JsonElement>(url + "?view=tree");
            Assert.Equal(1, probe.TakeCount());
            Assert.Equal((int)type, tree.GetProperty("pricingSchemeType").GetInt32());
            var groups = tree.GetProperty("categories").EnumerateArray().ToArray();
            Assert.Equal(new[] { "A", "M", "Z" }, groups.Select(x => x.GetProperty("name").GetString()));
            foreach (var group in groups)
            {
                Assert.Equal(new[] { "id", "name", "children" }, group.EnumerateObject().Select(p => p.Name));
                Assert.Equal(new[] { "Car", "Van" }, group.GetProperty("children").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
            }
            var standalone = tree.GetProperty("standaloneSchemes").EnumerateArray().ToArray();
            Assert.Equal(2, standalone.Length);
            var leaves = groups.SelectMany(g => g.GetProperty("children").EnumerateArray()).Concat(standalone).ToArray();
            Assert.Equal(flat.Select(x => x.GetRawText()).Order(), leaves.Select(x => x.GetRawText()).Order());
            Assert.Equal(8, leaves.Select(x => x.GetProperty("id").GetGuid()).Distinct().Count());
            Assert.All(leaves, x =>
            {
                Assert.Equal((int)type, x.GetProperty("pricingSchemeType").GetInt32());
                Assert.False(x.TryGetProperty("categoryId", out _));
                if (type == PricingSchemeType.Entrance)
                    Assert.Equal(20, x.GetProperty("salary").GetDecimal());
                else if (type == PricingSchemeType.Subscription)
                    Assert.Equal((500m, 1, 30), (x.GetProperty("price").GetDecimal(), x.GetProperty("durationType").GetInt32(),
                        x.GetProperty("durationValue").GetInt32()));
                else
                    Assert.True(x.GetProperty("isRepeated").GetBoolean());
            });
        }

        probe.FailRead = true;
        foreach (var route in new[] { Pricing + "GetRepeated?view=tree", Categories + "GetAll", Members + "/GetActiveMembership" })
        {
            var failure = await admin.GetAsync(route);
            Assert.Equal(HttpStatusCode.InternalServerError, failure.StatusCode);
            var problem = await failure.Content.ReadAsStringAsync();
            Assert.Contains("Unknown.Exception", problem);
            Assert.DoesNotContain("private database diagnostic", problem);
            Assert.DoesNotContain("InvalidOperationException", problem);
        }
    }

    [Fact]
    public async Task PricingHierarchyOpenApiShowsBothSelectionContracts()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddControllers().AddApplicationPart(typeof(PricingSchemaController).Assembly);
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(c =>
        {
            c.OperationFilter<BuildingBlock.Api.OpenAi.ResultPatternOperationFilter>();
            c.OperationFilter<PricingSelectionOperationFilter>();
        });
        await using var app = builder.Build();
        app.MapControllers();
        var document = app.Services.GetRequiredService<ISwaggerProvider>().GetSwagger("v1");
        foreach (var path in SelectionRoutes)
        {
            var get = document.Paths[Pricing + path].Operations[OperationType.Get];
            Assert.Equal(2, Assert.Single(get.Parameters).Schema.Enum.Count);
            var shapes = get.Responses["200"].Content["application/json"].Schema.OneOf;
            Assert.Equal("array", shapes[0].Type);
            Assert.Contains("standaloneSchemes", document.Components.Schemas[shapes[1].Reference.Id].Properties.Keys);
        }
    }
}
