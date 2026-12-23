using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.CalculateSalary;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlFact]
    public async Task PricingHierarchyMembershipReplayValidityReportsAndPaymentsUseLeaf()
    {
        var time = new ManualParkingTime(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var fixture = await Fixture.StartAsync(time);
        var seed = await fixture.SeedAsync();
        using var admin = await PricingAdminAsync(fixture, seed);
        var parent = await AddCategoryAsync(admin, "Civilian", 2);
        var other = await AddCategoryAsync(admin, "Second", 2);
        var planInput = new { name = "Monthly", price = 500, durationType = 1, totalDays = 30,
            startTime = "00:00:00", endTime = "23:59:59", categoryId = parent, pricingSchemeType = 2 };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsJsonAsync(Pricing + "Add", planInput)).StatusCode);
        await using var db = fixture.OpenDb();
        var plan = await db.Set<PricingScheme>().AsNoTracking().SingleAsync();
        var user = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        var invalid = await fixture.SendAsync(Register(parent), seed.EntryGate, user.Id, "Admin", "CreateMemberships");
        Assert.Equal("PricingScheme.NotFound", Assert.Single(invalid.Errors).Code);
        var request = Register(plan.Id);
        var receipt = Success(await fixture.SendAsync(request, seed.EntryGate, user.Id, "Admin", "CreateMemberships"));
        Assert.Equal((plan.Id, 500m, true), (receipt.PricingSchemeId, receipt.Amount, receipt.PaymentConfirmed));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(Categories + "Update",
            new { id = parent, name = "Updated" })).StatusCode);
        var current = (await admin.GetFromJsonAsync<JsonElement>(Members + "/GetAll")).GetProperty("data")[0];
        Assert.Equal("Updated", current.GetProperty("pricingCategoryName").GetString());
        Assert.Equal("Monthly", current.GetProperty("pricingSchemeName").GetString());
        Assert.Equal(plan.Id, current.GetProperty("pricingSchemeId").GetGuid());
        Assert.Equal(parent, current.GetProperty("pricingCategoryId").GetGuid());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(Pricing + "Update", new
        {
            id = plan.Id, categoryId = other, planInput.name, planInput.price, planInput.durationType,
            planInput.totalDays, planInput.startTime, planInput.endTime
        })).StatusCode);
        Assert.Equal(receipt.NewEndDate, (await db.Set<ParkingMemberships>().AsNoTracking().SingleAsync()).EndDate);
        Assert.Equal(receipt, Success(await fixture.SendAsync(request, seed.EntryGate, user.Id, "Admin", "CreateMemberships")));
        var payment = await db.Set<MembershipTransaction>().AsNoTracking().SingleAsync();
        Assert.Equal((receipt.TransactionId, 500m), (payment.Id, payment.Amount));
        var history = await db.Set<MembershipHistory>().AsNoTracking().SingleAsync();
        Assert.Equal((plan.Id, "Monthly", 500m), (history.PricingSchemeId, history.PricingSchemeName, history.PricingSchemePrice));
        var renewed = Success(await fixture.SendAsync(Renew(receipt), seed.EntryGate, user.Id, "Admin", "RenewMemberships"));
        Assert.Equal(receipt.NewEndDate.AddDays(30), renewed.NewEndDate);

        async Task CheckReport(string name)
        {
            var item = Assert.Single((await admin.GetFromJsonAsync<JsonElement[]>(Members + "/" + name))!);
            Assert.Equal((plan.Id, "Monthly"), (item.GetProperty("pricingSchemeId").GetGuid(), item.GetProperty("pricingSchemeName").GetString()));
            Assert.Equal((other, "Second"), (item.GetProperty("pricingCategoryId").GetGuid(), item.GetProperty("pricingCategoryName").GetString()));
        }
        await CheckReport("GetActiveMembership");
        time.Advance(TimeSpan.FromDays(55));
        await CheckReport("GetMembershipExpireNextSevenDays");
        time.Advance(TimeSpan.FromDays(6));
        await CheckReport("GetInactiveMembership");
    }

    [SqlFact]
    public async Task PricingHierarchyClassifiesWithoutChangingAcknowledgedEntryOrGlobalExitQuotes()
    {
        var time = new ManualParkingTime(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        await using var fixture = await Fixture.StartAsync(time, recoveryIntervalSeconds: 60);
        var seed = await fixture.SeedAsync(sameDay: true);
        using var admin = await PricingAdminAsync(fixture, seed);
        var (entrance, plan, exit) = await SeedPricingAsync(fixture);
        var parent = await AddCategoryAsync(admin, "Visitors");
        var members = await AddCategoryAsync(admin, "Members", 2);
        var rates = await AddCategoryAsync(admin, "Rates", 3);
        await using var db = fixture.OpenDb();
        var entry = await db.Set<PricingScheme>().FindAsync(entrance.Id);
        var memberPlan = await db.Set<PricingScheme>().FindAsync(plan.Id);
        entry!.AssignCategory((await db.Set<PricingSchemeCategory>().FindAsync(parent))!);
        memberPlan!.AssignCategory((await db.Set<PricingSchemeCategory>().FindAsync(members))!);
        db.Add(ParkingMemberships.Create("Member", "113355", "10000000000001", "SUB 1", "113355",
            memberPlan, fixture.Clock.LocalNow.AddDays(-1), fixture.Clock.LocalNow.AddDays(30)));
        await db.SaveChangesAsync();

        var ticket = new AddTicketCommand { PricingSchemaId = parent, ExpectedBasePrice = 20, RequireExpectedAmount = true,
            ClientRequestId = Guid.NewGuid(), VehicleNumber = "VISITOR 1" };
        var invalid = await fixture.SendAsync(ticket, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        Assert.Contains(invalid.Errors, x => x.Code == "PricingSchema.NotFound");
        var stale = await fixture.SendAsync(ticket with { ClientRequestId = Guid.NewGuid(), PricingSchemaId = entry.Id, ExpectedBasePrice = 19 },
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        Assert.Contains(stale.Errors, x => x.Code == "BaseQuoteChanged");
        var pending = Success(await fixture.SendAsync(ticket with { ClientRequestId = Guid.NewGuid(), PricingSchemaId = entry.Id },
            seed.EntryGate, seed.EntryCashier, "EntranceCashier"));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(Categories + "Update", new { id = parent, name = "Renamed" })).StatusCode);
        var paid = await AcknowledgeEntryInDatabaseAsync(fixture, seed, pending);
        Assert.Equal(20, paid.Price);
        var subscriber = Success(await fixture.SendAsync(new AddTicketCommand { ClientRequestId = Guid.NewGuid(),
            VehicleNumber = "SUB 1", IsSubscriber = true, CardNumber = "113355" }, seed.EntryGate, seed.EntryCashier, "EntranceCashier"));
        Assert.Equal(0, (await AcknowledgeEntryInDatabaseAsync(fixture, seed, subscriber)).Price);

        await SetPricingModeAsync(fixture, PriceType.Exit);
        Task<HttpResponseMessage> Order(Guid pricingSchemaId) => admin.PostAsJsonAsync(Pricing + "AddOrder",
            new { orderSchema = new[] { new { pricingSchemaId, count = 1 } } });
        Assert.Equal(HttpStatusCode.NoContent, (await Order(exit.Id)).StatusCode);
        var before = await db.Set<OrderPricingSchema>().AsNoTracking().SingleAsync();
        async Task<decimal> Quote()
        {
            var visitor = Ticket.Create(fixture.Clock.LocalNow.AddMinutes(-121), 0, seed.EntryGate, seed.EntryCashier,
                fixture.Clock.BusinessDate, PriceType.Exit);
            visitor.ConfirmEntry(fixture.Clock.UtcNow);
            db.Add(visitor);
            await db.SaveChangesAsync();
            return Success(await fixture.SendAsync(new CalculateSalaryCommand { TicketId = visitor.Id },
                seed.ExitGate, seed.ExitCashier, "ExitCashier")).BasePrice;
        }
        var original = await Quote();
        Assert.Equal(75m, original);
        var edit = new { id = exit.Id, name = exit.Name, categoryId = rates, price = exit.Salary, durationType = 2, totalHours = 1 };
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutAsJsonAsync(Pricing + "Update", edit)).StatusCode);
        await AssertPricingProblemAsync(await Order(rates), HttpStatusCode.NotFound, "PricingScheme.NotFound");
        Assert.Equal(original, await Quote());
        var after = await db.Set<OrderPricingSchema>().AsNoTracking().SingleAsync();
        Assert.Equal((before.Id, before.Count, before.PricingSchemaId), (after.Id, after.Count, after.PricingSchemaId));
        var row = Assert.Single((await admin.GetFromJsonAsync<JsonElement[]>(Pricing + "GetOrder"))!);
        Assert.Equal((rates, "Rates"), (row.GetProperty("categoryId").GetGuid(), row.GetProperty("categoryName").GetString()));
    }
}
