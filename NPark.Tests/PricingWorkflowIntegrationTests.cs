using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.ParkingMembershipsManagement.Command.Add;
using NPark.Application.Feature.ParkingMembershipsManagement.Command.Update;
using NPark.Application.Feature.ParkingSystemConfigurationManagement.Command.Update;
using NPark.Application.Feature.ParkingSystemConfigurationManagement.Query.GetSystemConfiguration;
using NPark.Application.Feature.PricingSchemaManagement.Command.AddOrderSchema;
using NPark.Application.Feature.PricingSchemaManagement.Command.Update;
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
    public async Task PRC004_005_And_009_To_017_PricingHttpContractsAndAuthorization()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(user => user.RoleId == SystemRoles.AdminRoleId);

        using var cashier = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        using var client = await fixture.CreateHttpClientAsync(data.EntryGate, admin.Id);
        const string pricing = "/api/PricingSchema/";
        var denied = await cashier.PostAsJsonAsync(pricing + "create-enter-pricing-schema", new { name = "Denied", salary = 20 });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var created = await client.PostAsJsonAsync(pricing + "create-enter-pricing-schema",
            new { name = "Visitor", salary = 20, pricingSchemeType = 3 });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var entrance = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, entrance.GetProperty("pricingSchemeType").GetInt32());
        Assert.Equal(20m, entrance.GetProperty("salary").GetDecimal());

        var daily = new { name = "Member Daily", pricingSchemeType = 2, price = 500, durationType = 1,
            totalDays = 30, startTime = "00:00:00", endTime = "23:59:59" };
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(pricing + "Add", daily)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(pricing + "Add", new
        {
            name = "Member Legacy", price = 30, durationType = 2, totalHours = 3, isRepeated = false,
            startTime = "00:00:00", endTime = "12:00:00"
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(pricing + "Add", new
        {
            name = "First Hour", price = 20, durationType = 2, totalHours = 1, isRepeated = true
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(pricing + "Add", new
        {
            name = "Final Hour", pricingSchemeType = 3, price = 10, durationType = 2, totalHours = 1
        })).StatusCode);

        await AssertPricingProblemAsync(await client.PostAsJsonAsync(pricing + "Add", daily with { pricingSchemeType = 99 }),
            HttpStatusCode.UnprocessableEntity, "Validation.PricingScheme.Type.Invalid");
        await AssertPricingProblemAsync(await client.PostAsJsonAsync(pricing + "Add", new
        {
            name = "Conflicting", pricingSchemeType = 3, isRepeated = false, price = 20, durationType = 2, totalHours = 1
        }), HttpStatusCode.UnprocessableEntity, "Validation.PricingScheme.Type.Mismatch");
        await AssertPricingProblemAsync(await client.PostAsJsonAsync(pricing + "Add", daily with { name = "No duration", totalDays = 0 }),
            HttpStatusCode.UnprocessableEntity, "Validation.PricingScheme.Fields.Invalid");

        var entranceRows = await client.GetFromJsonAsync<JsonElement[]>(pricing + "enter-price-schema-for-selection");
        var subscriptionRows = await client.GetFromJsonAsync<JsonElement[]>(pricing + "GetWithoudPagination");
        var exitRows = await client.GetFromJsonAsync<JsonElement[]>(pricing + "GetRepeated");
        Assert.Equal(1, Assert.Single(entranceRows!).GetProperty("pricingSchemeType").GetInt32());
        Assert.Equal(2, subscriptionRows!.Length);
        Assert.All(subscriptionRows, item => Assert.Equal(2, item.GetProperty("pricingSchemeType").GetInt32()));
        Assert.Equal(2, exitRows!.Length);
        Assert.All(exitRows, item => Assert.Equal(3, item.GetProperty("pricingSchemeType").GetInt32()));

        await AssertPricingProblemAsync(await client.PostAsJsonAsync(pricing + "AddOrder", new
        {
            orderSchema = new[] { new { pricingSchemaId = entrance.GetProperty("id").GetGuid(), count = 1 } }
        }), HttpStatusCode.UnprocessableEntity, "PricingScheme.Exit.Required");
        using var registration = new MultipartFormDataContent();
        registration.Add(new StringContent("Member"), "name");
        registration.Add(new StringContent("01000000000"), "phone");
        registration.Add(new StringContent("10000000000001"), "nationalId");
        registration.Add(new StringContent("TEST 1"), "vehicleNumber");
        registration.Add(new StringContent("test-subscription"), "cardNumber");
        registration.Add(new StringContent(exitRows[0].GetProperty("id").GetGuid().ToString()), "pricingSchemeId");
        await AssertPricingProblemAsync(await client.PostAsync("/api/ParkingMemberships/Add", registration),
            HttpStatusCode.UnprocessableEntity, "PricingScheme.Subscription.Required");
        using var ticket = new MultipartFormDataContent();
        ticket.Add(new StringContent(Guid.NewGuid().ToString()), "clientRequestId");
        ticket.Add(new StringContent("VISITOR 1"), "vehicleNumber");
        ticket.Add(new StringContent(subscriptionRows[0].GetProperty("id").GetGuid().ToString()), "pricingSchemaId");
        await AssertPricingProblemAsync(await cashier.PostAsync("/api/Ticket/AddTicket", ticket),
            HttpStatusCode.UnprocessableEntity, "EnterPriceSchema.InvalidForEnterTicket");

        var page = await client.GetFromJsonAsync<JsonElement>(pricing + "GetAll?pricingSchemeType=2&searchText=Member&PageNumber=2&PageSize=1");
        Assert.Equal(2, page.GetProperty("totalItems").GetInt32());
        Assert.Equal(2, page.GetProperty("totalPages").GetInt32());
        Assert.Equal(2, Assert.Single(page.GetProperty("data").EnumerateArray()).GetProperty("pricingSchemeType").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(pricing + "GetAll?pricingSchemeType=99")).StatusCode);
        var entranceId = entrance.GetProperty("id").GetGuid();
        await AssertPricingProblemAsync(await client.PutAsJsonAsync(pricing + "Update", new
        {
            id = entranceId, name = "Visitor", price = 25, pricingSchemeType = 3, durationType = 2, totalHours = 1
        }), HttpStatusCode.UnprocessableEntity, "PricingScheme.Type.Immutable");
        await AssertPricingProblemAsync(await client.PutAsJsonAsync(pricing + "Update", new
        {
            id = exitRows[0].GetProperty("id").GetGuid(), name = "First Hour", price = 20, isEnterPriceSchema = true
        }), HttpStatusCode.UnprocessableEntity, "PricingScheme.Type.Mismatch");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync(pricing + "Update", new
        {
            id = entranceId, name = "Visitor", price = 25, isEnterPriceSchema = true
        })).StatusCode);
        var updated = await client.GetFromJsonAsync<JsonElement[]>(pricing + "enter-price-schema-for-selection");
        var row = Assert.Single(updated!);
        Assert.Equal(entranceId, row.GetProperty("id").GetGuid());
        Assert.Equal(25m, row.GetProperty("salary").GetDecimal());
    }

    [SqlFact]
    public async Task PRC018_To_024_MembershipUsesSubscriptionAndRejectsChangesBeforeUpdatingAttachments()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        var (entrance, subscription, exit) = await SeedPricingAsync(fixture);
        var register = new AddParkingMembershipCommand
        {
            RequestId = Guid.NewGuid(), PaymentConfirmed = true, ExpectedAmount = 500,
            ExpectedDurationType = DurationType.Days, ExpectedDurationValue = 30,
            Name = "Member", NationalId = "10000000000001", Phone = "01000000000",
            VehicleNumber = "SUB 1", CardNumber = "test-subscription"
        };
        foreach (var scheme in new[] { entrance, exit })
        {
            var rejected = await fixture.SendAsync(register with { PricingSchemeId = scheme.Id },
                data.EntryGate, data.EntryCashier, "EntranceCashier", "CreateMemberships");
            Assert.Contains(rejected.Errors, error => error.Code == "PricingScheme.Subscription.Required");
        }

        await using var db = fixture.OpenDb();
        Assert.Empty(await db.Set<ParkingMemberships>().ToListAsync());
        Assert.True((await fixture.SendAsync(register with { PricingSchemeId = subscription.Id },
            data.EntryGate, data.EntryCashier, "EntranceCashier", "CreateMemberships")).IsSuccess);

        var stored = await db.Set<ParkingMemberships>().SingleAsync();
        Assert.Equal(subscription.Id, stored.PricingSchemeId);
        Assert.Equal(stored.CreatedAt.AddDays(30), stored.EndDate);
        stored.AddAttachment("pricing-test-existing.jpg");
        await db.SaveChangesAsync();
        var attachment = Assert.Single(stored.Attachments);
        var update = new UpdateParkingMembershipCommand
        {
            Id = stored.Id, Name = "Changed", NationalId = register.NationalId, Phone = register.Phone,
            VehicleNumber = register.VehicleNumber, CardNumber = register.CardNumber, RemoveAttachmentIds = [attachment.Id]
        };
        foreach (var scheme in new[] { entrance, exit })
        {
            var rejected = await fixture.SendAsync(update with { PricingSchemeId = scheme.Id },
                data.EntryGate, data.EntryCashier, "EntranceCashier", "UpdateMemberships");
            Assert.Contains(rejected.Errors, error => error.Code == "Membership.PlanChangeRequiresRenewal");
        }
        var after = await db.Set<ParkingMemberships>().AsNoTracking().Include(member => member.Attachments).SingleAsync();
        Assert.Equal((stored.Id, stored.Name, stored.EndDate, subscription.Id),
            (after.Id, after.Name, after.EndDate, after.PricingSchemeId));
        Assert.Equal(attachment.Id, Assert.Single(after.Attachments).Id);
        (await fixture.SendAsync(update with { PricingSchemeId = subscription.Id, RemoveAttachmentIds = null },
            data.EntryGate, data.EntryCashier, "EntranceCashier", "UpdateMemberships")).ThrowIfFailure();
        Assert.Equal("Changed", (await db.Set<ParkingMemberships>().AsNoTracking().SingleAsync()).Name);
    }

    [SqlFact]
    public async Task PRC025_To_036_IssuanceAndQuotesProtectConfirmedPaymentsAndSubscribers() // BR-PRC-014 and BR-PRC-020
    {
        var time = new ManualParkingTime(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        await using var fixture = await Fixture.StartAsync(time, recoveryIntervalSeconds: 60);
        var data = await fixture.SeedAsync(sameDay: true);
        var (entrance, subscription, exit) = await SeedPricingAsync(fixture);
        await using (var db = fixture.OpenDb())
        {
            var plan = await db.Set<PricingScheme>().FindAsync(subscription.Id);
            foreach (var (car, card) in new[] { ("SUB 1", "113355"), ("SUB 2", "224466") })
                db.Add(ParkingMemberships.Create(card, card, card, car, card, plan!, fixture.Clock.LocalNow.AddDays(-1),
                    fixture.Clock.LocalNow.AddDays(30)));
            await db.SaveChangesAsync();
        }

        Task<Result<AddTicketCommandResponse>> Issue(AddTicketCommand request) =>
            fixture.SendAsync(request with { ClientRequestId = Guid.NewGuid() }, data.EntryGate, data.EntryCashier, "EntranceCashier");
        var request = new AddTicketCommand { VehicleNumber = "VISITOR 1" };
        foreach (var scheme in new[] { subscription, exit })
            Assert.Contains((await Issue(request with { PricingSchemaId = scheme.Id })).Errors,
                error => error.Code == "EnterPriceSchema.InvalidForEnterTicket");
        Assert.Contains((await Issue(request)).Errors, error => error.Code == "Configuration.PricingSchema.Missing");
        var visitor = await Issue(request with { PricingSchemaId = entrance.Id });
        visitor.ThrowIfFailed();
        var paidTicket = await AcknowledgeEntryInDatabaseAsync(fixture, data, visitor.Value);
        Assert.Equal(20m, paidTicket.Price);

        var enterSub = await Issue(new AddTicketCommand { IsSubscriber = true, VehicleNumber = "SUB 1", CardNumber = "113355" });
        enterSub.ThrowIfFailed();
        var enterSubscriber = await AcknowledgeEntryInDatabaseAsync(fixture, data, enterSub.Value);
        (await fixture.SendAsync(new UpdatePricingSchemaCommand { Id = entrance.Id, Name = entrance.Name, Price = 35 },
            data.EntryGate, data.Supervisor, "Supervisor")).ThrowIfFailure();
        await SetPricingModeAsync(fixture, PriceType.Exit);
        var exitSub = await Issue(new AddTicketCommand { IsSubscriber = true, VehicleNumber = "SUB 2", CardNumber = "224466" });
        exitSub.ThrowIfFailed();
        var exitSubscriber = await AcknowledgeEntryInDatabaseAsync(fixture, data, exitSub.Value);
        var unpaid = await Issue(new AddTicketCommand { VehicleNumber = "VISITOR 2" });
        unpaid.ThrowIfFailed();
        var unpaidResult = await AcknowledgeEntryInDatabaseAsync(fixture, data, unpaid.Value);
        Assert.Equal(0m, unpaidResult.Price);

        var paidQuote = await fixture.SendAsync(new CalculateSalaryCommand { TicketId = paidTicket.TicketId!.Value },
            data.ExitGate, data.ExitCashier, "ExitCashier");
        paidQuote.ThrowIfFailed();
        Assert.Equal(20m, paidQuote.Value.BasePrice);
        await using var check = fixture.OpenDb();
        foreach (var (id, mode) in new[] { (enterSubscriber.TicketId!.Value, PriceType.Enter), (exitSubscriber.TicketId!.Value, PriceType.Exit) })
        {
            var quote = await fixture.SendAsync(new CalculateSalaryCommand { TicketId = id },
                data.ExitGate, data.ExitCashier, "ExitCashier");
            quote.ThrowIfFailed();
            Assert.Equal(0m, quote.Value.BasePrice);
            Assert.Equal(0m, quote.Value.PaidAmount);
            var ticket = await check.Set<Ticket>().FindAsync(id);
            Assert.Equal((mode, BasePaymentStatus.NoCharge, true, true, 0m),
                (ticket!.PricingModeSnapshot!.Value, ticket.BasePaymentStatus, ticket.IsCashierCollected, ticket.BasePriceCalculated, ticket.Price));
            Assert.Null(ticket.BasePaymentCashierId);
            Assert.False(await check.Set<TicketCollectionTransactionTicket>().AnyAsync(item => item.TicketIdSnapshot == id));
        }
        var unpaidTicket = await check.Set<Ticket>().FindAsync(unpaidResult.TicketId);
        Assert.Equal((BasePaymentStatus.Unpaid, false, false),
            (unpaidTicket!.BasePaymentStatus, unpaidTicket.BasePriceCalculated, unpaidTicket.IsCashierCollected));
    }

    [SqlFact]
    public async Task PRC037_To_043_ExitOrderReplacementValidatesIdsAndRollsBackOrSerializes() // BR-PRC-016 and BR-PRC-019
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync(sameDay: true);
        var (entrance, subscription, exit) = await SeedPricingAsync(fixture);
        Task<Result> Replace(params AddOrderSchemaDto[] items) => fixture.SendAsync(
            new AddOrderSchemaCommand { OrderSchema = [.. items] }, data.ExitGate, data.Supervisor, "Supervisor");
        var first = new AddOrderSchemaDto { PricingSchemaId = exit.Id, Count = 1 };

        (await Replace(first)).ThrowIfFailure();
        foreach (var scheme in new[] { entrance, subscription })
            Assert.Contains((await Replace(first with { PricingSchemaId = scheme.Id })).Errors,
                error => error.Code == "PricingScheme.Exit.Required");
        Assert.Contains((await Replace(first with { PricingSchemaId = Guid.NewGuid() })).Errors,
            error => error.Code == "PricingScheme.NotFound");
        Assert.Contains((await Replace(first, first)).Errors,
            error => error.Code == "Validation.PricingScheme.Exit.DuplicatePosition");

        await using var db = fixture.OpenDb();
        var previous = await db.Set<OrderPricingSchema>().AsNoTracking().SingleAsync();
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.OrderPricingSchemas ADD CONSTRAINT CK_Test_OneTier CHECK ([Count] <= 1)");
        var failed = await Replace(first, first with { Count = 2 });
        Assert.Contains(failed.Errors, error => error.Code == "PricingScheme.Exit.OrderSaveFailed");
        Assert.Equal(previous.Id, (await db.Set<OrderPricingSchema>().AsNoTracking().SingleAsync()).Id);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.OrderPricingSchemas DROP CONSTRAINT CK_Test_OneTier");

        var second = PricingScheme.CreateExit("Second tier", 9, 1);
        db.Add(second);
        await db.SaveChangesAsync();
        var final = new AddOrderSchemaDto { PricingSchemaId = second.Id, Count = 2 };
        var racing = await Task.WhenAll(Replace(first, first with { Count = 2 }), Replace(final with { Count = 1 }, final));
        Assert.All(racing, result => result.ThrowIfFailure());
        var stored = await db.Set<OrderPricingSchema>().AsNoTracking().OrderBy(item => item.Count).ToListAsync();
        Assert.Equal(new[] { 1, 2 }, stored.Select(item => item.Count));
        Assert.Single(stored.Select(item => item.PricingSchemaId).Distinct());

        await SetPricingModeAsync(fixture, PriceType.Exit, TimeSpan.FromMinutes(30));
        var started = fixture.Clock.LocalNow.AddMinutes(-5);
        var pending = Ticket.Create(started, 0, data.EntryGate, data.EntryCashier, fixture.Clock.BusinessDate, PriceType.Exit);
        pending.ConfirmEntry(fixture.Clock.UtcNow);
        db.Add(pending);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE dbo.OrderPricingSchemas SET PricingSchemaId = {subscription.Id} WHERE [Count] = 2");
        var calculation = await fixture.SendAsync(new CalculateSalaryCommand { TicketId = pending.Id },
            data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Contains(calculation.Errors, error => error.Code == "PricingScheme.Exit.InvalidConfiguration");
        Assert.False((await db.Set<Ticket>().AsNoTracking().SingleAsync(ticket => ticket.Id == pending.Id)).BasePriceCalculated);
    }

    [SqlFact]
    public async Task PRC044_To_046_GraceAndFinalTierRoundingAreUnchanged() // BR-PRC-020
    {
        var time = new ManualParkingTime(new DateTimeOffset(2026, 11, 24, 10, 0, 0, TimeSpan.Zero));
        await using var fixture = await Fixture.StartAsync(time);
        var data = await fixture.SeedAsync(sameDay: true);
        await SetPricingModeAsync(fixture, PriceType.Exit, TimeSpan.FromMinutes(15));

        await using var db = fixture.OpenDb();
        var first = PricingScheme.CreateExit("First two hours", 20, 2);
        var last = PricingScheme.CreateExit("Later hour", 7, 1);
        db.AddRange(OrderPricingSchema.Create(first, 1), OrderPricingSchema.Create(last, 2));
        foreach (var (minutes, expected) in new[] { (15, 0m), (16, 20m), (120, 20m), (121, 27m), (181, 34m) })
        {
            var ticket = Ticket.Create(fixture.Clock.LocalNow.AddMinutes(-minutes), 0, data.EntryGate, data.EntryCashier,
                fixture.Clock.BusinessDate, PriceType.Exit);
            ticket.ConfirmEntry(fixture.Clock.UtcNow);
            db.Add(ticket);
            await db.SaveChangesAsync();
            var quote = await fixture.SendAsync(new CalculateSalaryCommand { TicketId = ticket.Id },
                data.ExitGate, data.ExitCashier, "ExitCashier");
            quote.ThrowIfFailed();
            Assert.Equal(expected, quote.Value.BasePrice);
        }
    }

    [SqlFact]
    public async Task PRC047_To_049_ConfigurationWorksWithoutGlobalTariffAndKeepsGateFields() // BR-PRC-018
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        var (entrance, _, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.ParkingSystemConfigurations SET PricingSchemaId = {entrance.Id}");
        var command = new UpdateParkingConfigurationCommand
        {
            EntryGatesCount = 1, ExitGatesCount = 1, AllowedParkingSlots = 87, PriceType = PriceType.Enter,
            VehiclePassengerData = VehiclePassengerData.ScannerId, PrintType = PrintType.Both, gracePeriodMinutes = 15,
            EntryGates = [new GateInfo { GateId = data.EntryGate, GateNumber = 1, ControlIp = "127.0.0.2",
                HasScanner = false, HasQrPrinterName = true, QrPrinterName = "Pricing test printer" }],
            ExitGates = [new GateInfo { GateId = data.ExitGate, GateNumber = 2, ControlIp = "127.0.0.3", HasScanner = false }]
        };
        (await fixture.SendAsync(command, data.EntryGate, data.Supervisor, "Supervisor")).ThrowIfFailure();
        command.PriceType = PriceType.Exit;
        (await fixture.SendAsync(command, data.EntryGate, data.Supervisor, "Supervisor")).ThrowIfFailure();
        command.PricingSchemaId = Guid.NewGuid();
        (await fixture.SendAsync(command, data.EntryGate, data.Supervisor, "Supervisor")).ThrowIfFailure();

        var configuration = await fixture.SendAsync(new GetSystemConfigurationQuery(),
            data.EntryGate, data.Supervisor, "Supervisor");
        configuration.ThrowIfFailed();
        Assert.Equal(PriceType.Exit, configuration.Value.PriceType);
        Assert.Equal(87, configuration.Value.AllowedParkingSlots);
        Assert.Equal(15, configuration.Value.gracePeriodMinutes);
        Assert.Equal("Pricing test printer", Assert.Single(configuration.Value.EntryGates).QrPrinterName);
        Assert.Null(configuration.Value.PricingSchemaId);
        Assert.Empty(configuration.Value.PricingSchemaName);
        Assert.Null((await db.Set<ParkingSystemConfiguration>().SingleAsync()).PricingSchemaId);
    }

    private const string OperationalPath = "/api/ParkingConfiguration/Operational";

    [SqlFact]
    public async Task FIN021_OperationalModeFollowsTheTokenGateAndExposesOnlyGateAndPriceType()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        await using var db = fixture.OpenDb();
        var other = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Exit,
            VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
        db.Add(other);
        await db.SaveChangesAsync();
        var second = ParkingGate.Create(3, GateType.Entrance, other.Id);
        var secondUser = Fixture.NewUser("pricing-second", SystemRoles.EntranceCashierRoleId);
        db.AddRange(second, secondUser);
        await db.SaveChangesAsync();

        using var entrance = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        using var exit = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        using var supervisor = await fixture.CreateHttpClientAsync(second.Id, data.Supervisor);
        using var otherEntrance = await fixture.CreateHttpClientAsync(second.Id, secondUser.Id);
        await Check(entrance, data.EntryGate, 0);
        await Check(exit, data.ExitGate, 0);
        await Check(supervisor, second.Id, 1);
        await Check(otherEntrance, second.Id, 1);
        await Check(entrance, data.EntryGate, 0, $"?gateId={second.Id}&parkingSystemConfigurationId={other.Id}");

        foreach (var client in new[] { entrance, exit, supervisor })
            Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/ParkingConfiguration/Get")).StatusCode);

        static async Task Check(HttpClient client, Guid gate, int mode, string query = "")
        {
            using var response = await client.GetAsync(OperationalPath + query);
            response.EnsureSuccessStatusCode();
            Assert.True(response.Headers.CacheControl?.NoStore);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(2, body.EnumerateObject().Count());
            Assert.Equal(gate, body.GetProperty("gateId").GetGuid());
            Assert.Equal(mode, body.GetProperty("priceType").GetInt32());
        }
    }

    [SqlFact]
    public async Task FIN021_RejectsMissingStaleOrUnauthorizedGateAndInvalidPricingMode()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        await using var db = fixture.OpenDb();
        var adminId = await db.Set<User>().Where(x => x.RoleId == SystemRoles.AdminRoleId).Select(x => x.Id).SingleAsync();
        using var admin = await fixture.CreateHttpClientAsync(data.EntryGate, adminId);
        using var anonymous = new HttpClient { BaseAddress = admin.BaseAddress };
        using var noGate = await fixture.CreateHttpClientAsync(null, data.Supervisor);
        using var wrongGate = await fixture.CreateHttpClientAsync(data.ExitGate, data.EntryCashier);
        using var cashier = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        using var stale = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(OperationalPath)).StatusCode);
        var settings = await admin.GetFromJsonAsync<GetSystemConfigurationQueryResponse>("/api/ParkingConfiguration/Get");
        Assert.Null(settings!.gracePeriodMinutes);
        foreach (var denied in new[] { admin, noGate, wrongGate })
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(OperationalPath)).StatusCode);

        db.Remove(await db.Set<ParkingGate>().SingleAsync(x => x.Id == data.ExitGate));
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await stale.GetAsync(OperationalPath)).StatusCode);
        await SetPricingModeAsync(fixture, (PriceType)99);
        await AssertPricingProblemAsync(await cashier.GetAsync(OperationalPath), HttpStatusCode.Conflict,
            "Configuration.OperationalUnavailable");

        var user = await db.Set<User>().SingleAsync(x => x.Id == data.EntryCashier);
        user.SetRole(SystemRoles.SupervisorRoleId);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(OperationalPath)).StatusCode);
    }

    [SqlFact]
    public async Task FIN021_VisitorEntryRequiresAValidEntranceTariffOnlyInEntranceMode()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), recoveryIntervalSeconds: 60);
        var data = await fixture.SeedAsync(true);
        var (entrance, _, exit) = await SeedPricingAsync(fixture);
        using var cashier = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);

        async Task<HttpResponseMessage> Submit(string route, Guid? schema = null, string? amount = null)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(Guid.NewGuid().ToString()), "ClientRequestId");
            // Exercise both routes with distinct vehicles. The first ticket remains active.
            form.Add(new StringContent("FIN021 VISITOR " + route), "VehicleNumber");
            if (schema.HasValue) form.Add(new StringContent(schema.Value.ToString()), "PricingSchemaId");
            if (amount != null) form.Add(new StringContent(amount), "ExpectedBasePrice");
            return await cashier.PostAsync("/api/Ticket/" + route, form);
        }

        await AssertPricingProblemAsync(await Submit("AddTicketV2"), HttpStatusCode.UnprocessableEntity,
            "Configuration.PricingSchema.Missing");
        await AssertPricingProblemAsync(await Submit("AddTicketV2", exit.Id, "25"), HttpStatusCode.UnprocessableEntity,
            "EnterPriceSchema.InvalidForEnterTicket");
        await AssertPricingProblemAsync(await Submit("AddTicketV2", entrance.Id), HttpStatusCode.UnprocessableEntity,
            "BaseQuoteRequired");
        await using var db = fixture.OpenDb();
        Assert.False(await db.PendingEntryRequests.AnyAsync());

        await SetPricingModeAsync(fixture, PriceType.Exit);
        Assert.Equal(1, (await cashier.GetFromJsonAsync<JsonElement>(OperationalPath)).GetProperty("priceType").GetInt32());
        foreach (var route in new[] { "AddTicket", "AddTicketV2" })
        {
            using var response = await Submit(route);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var prepared = await response.Content.ReadFromJsonAsync<AddTicketCommandResponse>();
            Assert.False(prepared!.PaymentConfirmed);
            Assert.False(prepared.TicketIssued);
            var issued = await AcknowledgeEntryInDatabaseAsync(fixture, data, prepared);
            var ticket = await db.Set<Ticket>().SingleAsync(t => t.Id == issued.TicketId);
            Assert.Equal(PriceType.Exit, ticket.PricingModeSnapshot);
            Assert.Equal(BasePaymentStatus.Unpaid, ticket.BasePaymentStatus);
            Assert.False(ticket.IsCashierCollected);
            Assert.Equal(0m, ticket.Price);
            await AssertPricingProblemAsync(await Submit(route), HttpStatusCode.Conflict, "VehicleAlreadyInsideParking");
        }
    }

    private static async Task AssertPricingProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Contains(problem.GetProperty("errors").EnumerateArray(), error => error.GetProperty("code").GetString() == code);
        }
    }

    private static async Task<(PricingScheme Entrance, PricingScheme Subscription, PricingScheme Exit)> SeedPricingAsync(Fixture fixture)
    {
        await using var db = fixture.OpenDb();
        var entrance = PricingScheme.CreateEntrance("Entrance", 20);
        var subscription = PricingScheme.CreateSubscription("Subscription", DurationType.Days, null, null, 500, 30, null);
        var exit = PricingScheme.CreateExit("Exit", 25, 1);
        db.AddRange(entrance, subscription, exit);
        await db.SaveChangesAsync();
        return (entrance, subscription, exit);
    }

    private static async Task SetPricingModeAsync(Fixture fixture, PriceType mode, TimeSpan? gracePeriod = null)
    {
        await using var db = fixture.OpenDb();
        var configuration = await db.Set<ParkingSystemConfiguration>().SingleAsync();
        configuration.Update(1, 1, 100, mode, VehiclePassengerData.ScannerId, PrintType.QrCode,
            true, true, true, gracePeriod);
        await db.SaveChangesAsync();
    }
}
