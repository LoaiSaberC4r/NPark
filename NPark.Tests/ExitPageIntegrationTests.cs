using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using BuildingBlock.Domain.SharedDto;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.TicketsManagement.Command.CalculateSalaryForSubscriber;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Feature.TicketsManagement.Command.ValidateExitByText;
using NPark.Application.Feature.TicketsManagement.Query.GetTicketInsideParkV2;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using Xunit;

namespace NPark.Tests;

public sealed class ExitConfigurationTests
{
    [Theory]
    [InlineData("Backend", true, true)]
    [InlineData("Frontend", true, true)]
    [InlineData("Frontend", false, true)]
    [InlineData("Backend", false, false)]
    [InlineData("Other", true, false)]
    public void OnlyExplicitFrontendCanUseSoftware(string mode, bool hardware, bool valid)
    {
        Assert.True(new GateOperationOptions().EnableExitGateMqtt);
        Assert.True(new LprExitOptions().Backend);
        Assert.Equal(valid, new LprExitOptions { AutomationMode = mode }
            .Valid(new GateOperationOptions { EnableExitGateMqtt = hardware }));
    }
}

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const string ActivePath = "/api/Ticket/TicketsInsideParkV2";
    private const string ExitPath = "/api/Ticket/ExitTicket";
    private const string TextPath = "/api/Ticket/validate-exit-by-text";

    [SqlFact]
    public async Task ExitV2SessionReplacementLogoutAndRevocationProtectReadsPaymentsAndOperations()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        using var login = await fixture.CreateHttpClientAsync(null, seed.ExitCashier);
        using var first = await WithGateAsync(login, seed.ExitGate);
        using var anonymous = new HttpClient { BaseAddress = first.BaseAddress };
        var connection = $"/api/Gate/{seed.ExitGate}/connection-info";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(connection)).StatusCode);
        anonymous.DefaultRequestHeaders.Authorization = new("Bearer", "bad-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(ActivePath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync($"/api/Gate/{seed.EntryGate}/connection-info")).StatusCode);
        Assert.Contains("\"lprAutomationMode\":\"Backend\"", await first.GetStringAsync(connection));
        using var nextLogin = await fixture.CreateHttpClientAsync(null, seed.ExitCashier);
        using var next = await WithGateAsync(nextLogin, seed.ExitGate);
        var request = new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() };
        foreach (var path in new[] { connection, ActivePath, BalancePath, OperationalPath, "/api/Gate/operations" })
            Assert.Equal(HttpStatusCode.Forbidden, (await first.GetAsync(path)).StatusCode);
        foreach (var path in new[] { ExitPath, "/api/Ticket/CollectCashier", "/api/Ticket/CalculateQrCodeTicketSalary" })
            Assert.Equal(HttpStatusCode.Forbidden, (await first.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await first.PostAsJsonAsync(TextPath, new { text = "TEST123" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await first.PostAsJsonAsync("/api/Gate/open",
            new { controllerId = "54321", operationType = "Manual" })).StatusCode);
        (await next.GetAsync(ActivePath)).EnsureSuccessStatusCode();
        await using var db = fixture.OpenDb();
        Assert.Empty(db.Set<GateOperation>());
        var logout = next.PostAsJsonAsync(LogoutPath, new { });
        var authorize = next.PostAsJsonAsync(ExitPath, request);
        await Task.WhenAll(logout, authorize);
        (await logout).EnsureSuccessStatusCode();
        Assert.Contains((await authorize).StatusCode, new[] { HttpStatusCode.Accepted, HttpStatusCode.Forbidden });
        Assert.Equal(HttpStatusCode.Forbidden, (await next.PostAsJsonAsync(ExitPath, request)).StatusCode);
        Assert.Equal((await authorize).IsSuccessStatusCode ? 1 : 0, await db.Set<GateOperation>().CountAsync());
        using var current = await WithGateAsync(login, seed.ExitGate);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingGate SET IsAssigned=1, AssignedTo={seed.EntryCashier} WHERE Id={seed.ExitGate}");
        Assert.Equal(HttpStatusCode.Forbidden, (await current.GetAsync(connection)).StatusCode);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingGate SET IsAssigned=0, AssignedTo=NULL WHERE Id={seed.ExitGate}");
        (await current.GetAsync(connection)).EnsureSuccessStatusCode();
        var grant = await db.Set<RolePermission>().SingleAsync(p => p.RoleId == SystemRoles.ExitCashierRoleId &&
            p.Permission.NameEn == "GetTickets");
        db.Remove(grant);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await current.GetAsync(ActivePath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await current.PostAsJsonAsync(ExitPath, request)).StatusCode);
    }

    private sealed class ActiveSqlProbe : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FROM [Tickets]") && command.CommandText.Contains("NOT EXISTS"))
                Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }

    [SqlFact]
    public async Task ExitV2ActiveTicketsAndValidationFilterBeforeMatchingAndExcludeAcknowledged()
    {
        var probe = new ActiveSqlProbe();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120, sqlProbe: probe);
        var seed = await fixture.SeedAsync(true);
        using var client = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        await using var db = fixture.OpenDb();
        var other = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Enter,
            VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
        db.Add(other);
        await db.SaveChangesAsync();
        var foreign = ParkingGate.Create(9, GateType.Entrance, other.Id, controlIp: "50101");
        db.Add(foreign);
        await db.SaveChangesAsync();
        var subscriber = Ticket.Create(seed.StartDate, 0, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
        subscriber.SetSubscriber("sensitive-id", "OLD MEMBER", "000123");
        subscriber.ConfirmEntry(fixture.Clock.UtcNow);
        var outside = Ticket.Create(seed.StartDate, 0, foreign.Id, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
        outside.SetSubscriber("outside", "OTHER PARK", "000123");
        outside.ConfirmEntry(fixture.Clock.UtcNow);
        var previous = Ticket.Create(seed.StartDate.AddDays(-2), 0, seed.EntryGate, seed.EntryCashier,
            fixture.Clock.BusinessDate.AddDays(-2), PriceType.Exit);
        previous.ConfirmEntry(fixture.Clock.UtcNow);
        db.AddRange(subscriber, outside, previous);
        await db.SaveChangesAsync();
        await fixture.CreateTicketAsync(seed, 10, false);
        var page = await client.GetFromJsonAsync<Pagination<ActiveTicketDto>>(ActivePath + "?pageSize=2");
        Assert.Equal(3, page!.TotalItems);
        Assert.Equal(2, probe.Commands.Count);
        Assert.Contains("COUNT(", probe.Commands[0]);
        foreach (var sql in probe.Commands) output.WriteLine(sql);
        foreach (var fragment in new[] { "OFFSET", "FETCH NEXT", "SUM(", "TicketExceedTransactions", "GateOperations" })
            Assert.Contains(fragment, probe.Commands[1]);
        Assert.Equal(new[] { seed.TicketId, subscriber.Id }.OrderBy(x => new System.Data.SqlTypes.SqlGuid(x)),
            page.Data.Select(t => t.TicketId));
        var last = Assert.Single((await client.GetFromJsonAsync<Pagination<ActiveTicketDto>>(ActivePath + "?pageSize=2&pageNumber=2"))!.Data);
        Assert.Equal(("Unpaid", false, previous.Id), (last.BasePaymentStatus, last.BasePriceCalculated, last.TicketId));
        var card = await client.GetStringAsync(ActivePath + "?searchText=000123");
        Assert.Contains(subscriber.Id.ToString(), card);
        Assert.DoesNotContain(outside.Id.ToString(), card);
        Assert.DoesNotContain("sensitive-id", card);
        Assert.Contains("NoCharge", card);
        Assert.Contains(seed.TicketId.ToString(), await client.GetStringAsync(ActivePath + "?searchText=%20t%20EsT1%2023%20"));
        Assert.Contains("TRANSLATE(", probe.Commands.Last());
        Assert.Empty((await client.GetFromJsonAsync<Pagination<ActiveTicketDto>>(ActivePath + "?searchText=missing&pageSize=100"))!.Data);
        foreach (var query in new[] { "?pageNumber=0", "?pageSize=101", "?pageSize=100&pageNumber=2147483647", "?searchText=" + new string('a', 201) })
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.GetAsync(ActivePath + query)).StatusCode);
        var match = await client.PostAsJsonAsync(TextPath, new { text = "000123" });
        Assert.Equal(subscriber.Id, (await match.Content.ReadFromJsonAsync<ValidateExitByTextCommandResponse>())!.TicketId);
        var quote = await fixture.SendAsync(new CalculateSalaryForSubscriberCommand { CardNumber = "000123" },
            seed.ExitGate, seed.ExitCashier, "ExitCashier");
        quote.ThrowIfFailed();
        Assert.True(quote.Value.IsValidForExit);
        var wrong = await client.PostAsJsonAsync(ExitPath, new ExitTicketCommand { TicketId = outside.Id });
        Assert.Equal(HttpStatusCode.NotFound, wrong.StatusCode);
        Assert.Empty(db.Set<GateOperation>());
        var operation = new GateOperation(Guid.NewGuid(), seed.TicketId, seed.ExitGate, null, 54321,
            GateOperationType.Exit, fixture.Clock.UtcNow);
        db.Add(operation);
        await db.SaveChangesAsync();
        foreach (var state in new[] { "Pending", "Published", "Acknowledged" })
        {
            if (state == "Published") { operation.BeginDispatch(fixture.Clock.UtcNow); operation.MarkPublished(fixture.Clock.UtcNow); }
            if (state == "Acknowledged") operation.Acknowledge(0, fixture.Clock.UtcNow);
            await db.SaveChangesAsync();
            var data = await client.GetFromJsonAsync<Pagination<ActiveTicketDto>>(ActivePath);
            Assert.Equal(state != "Acknowledged", data!.Data.Any(x => x.TicketId == seed.TicketId));
        }
        Assert.Empty(db.Set<TicketArchive>());
    }

    [SqlFact]
    public async Task ExitV2BalancePreservesTwoSanctionsAndBaseThroughArchiveAndMixedSettlement()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, entranceSettings: SoftwareExitSettings());
        var seed = await fixture.SeedAsync(true);
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.Supervisor);
        await using var db = fixture.OpenDb();
        var ticket = Ticket.Create(seed.StartDate, 0, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Exit);
        ticket.SetPrice(30);
        ticket.SetVehicleNumber("HISTORY");
        ticket.ConfirmBasePayment(seed.ExitCashier, seed.ExitGate, fixture.Clock.UtcNow.AddDays(-1));
        ticket.ConfirmEntry(fixture.Clock.UtcNow);
        db.Add(ticket);
        await db.SaveChangesAsync();
        foreach (var (id, amount) in new[] { (seed.OrdinaryId, 25), (seed.CatalogSanctionId, 50) })
        {
            var fine = await fixture.PayAsync(Payment(seed, id, amount, id.ToString()) with
                { TicketId = ticket.Id, ExpectedValidExitDate = fixture.Clock.BusinessDate }, seed);
            fine.ThrowIfFailed();
        }
        var active = (await cashier.GetFromJsonAsync<Pagination<ActiveTicketDto>>(ActivePath + "?searchText=hist"))!.Data.Single();
        Assert.Equal((30m, 75m, 75m), (active.BasePrice, active.SanctionAmount, active.PaidSanctionAmount));
        var gate = await ReadBalanceAsync(cashier);
        Assert.Equal((105m, 30m, 75m, 1, 2), (gate.TotalOutstandingAmount, gate.BaseAmount, gate.SanctionAmount,
            gate.BaseCount, gate.SanctionCount));
        Assert.Equal(2, Assert.Single(gate.Employees).SanctionCount);
        Assert.Equal(3, gate.Transactions.Data.Select(x => (x.Category, x.SourceRecordId)).Distinct().Count());
        var keys = gate.Transactions.Data.Select(x => new PaymentKey(x.Category, x.SourceRecordId)).ToArray();
        var request = new ConfirmParkingSettlement(Guid.NewGuid(), seed.ExitCashier, keys, 105);
        const string settlements = "/api/Finance/settlements";
        (await supervisor.PostAsJsonAsync(settlements + "/preview", request)).EnsureSuccessStatusCode();
        await db.Entry(ticket).ReloadAsync();
        ticket.SetVehicleNumber("CHANGED");
        await db.SaveChangesAsync();
        (await cashier.PostAsJsonAsync(ExitPath, new ExitTicketCommand { TicketId = ticket.Id, RequestId = Guid.NewGuid() })).EnsureSuccessStatusCode();
        var archived = await ReadBalanceAsync(supervisor);
        Assert.All(archived.Transactions.Data, item =>
        {
            Assert.Equal("Archived", item.LifecycleStatus);
            Assert.Equal(ticket.Id, item.TicketId);
            Assert.Equal(item.Category == "Sanction" ? "HISTORY" : "CHANGED", item.VehicleNumber);
        });
        (await supervisor.PostAsJsonAsync(settlements, request)).EnsureSuccessStatusCode();
        (await supervisor.PostAsJsonAsync(settlements, request)).EnsureSuccessStatusCode();
        Assert.Equal(0, (await ReadBalanceAsync(cashier)).TotalPaymentCount);
        Assert.Equal(3, await db.Set<TicketCollectionTransactionTicket>().CountAsync());
    }

    [SqlFact]
    public async Task ExitV2ActiveReadsKeepTerminalAttemptsAndExcludeAssessmentsFromCash()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync(true);
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        using var wrongRole = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        using var wrongType = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.ExitCashier);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.Supervisor);
        foreach (var unauthorized in new[] { wrongRole, wrongType })
            Assert.Equal(HttpStatusCode.Forbidden, (await unauthorized.GetAsync(ActivePath)).StatusCode);

        await using var db = fixture.OpenDb();
        var ticket = await db.Set<Ticket>().SingleAsync();
        var visible = await supervisor.GetFromJsonAsync<Pagination<ActiveTicketDto>>(ActivePath);
        Assert.Equal(ticket.Id, Assert.Single(visible!.Data).TicketId);
        var fine = await db.Set<Sanction>().SingleAsync(s => s.Id == seed.OrdinaryId);
        var assessed = TicketExceedTransaction.Create(ticket, 0, fine.Amount, seed.ExitGate, seed.ExitCashier,
            [fine], fixture.Clock.UtcNow, fixture.Clock.LocalNow, "assessment", SanctionClassification.Ordinary, null, null, "[]");
        db.Entry(assessed).Property(x => x.PaymentStatus).CurrentValue = SanctionPaymentStatus.Assessed;
        db.Entry(assessed).Property(x => x.PaymentConfirmedAtUtc).CurrentValue = null;
        ticket.AddExceedPrice(fine.Amount);
        db.Add(assessed);
        await db.SaveChangesAsync();
        Assert.Equal(0, (await ReadBalanceAsync(cashier)).TotalPaymentCount);

        foreach (var state in new[] { GateOperationStatus.Unknown, GateOperationStatus.TimedOut, GateOperationStatus.Failed })
        {
            var attempt = new GateOperation(Guid.NewGuid(), ticket.Id, seed.ExitGate, null, 54321,
                GateOperationType.Exit, fixture.Clock.UtcNow);
            attempt.BeginDispatch(fixture.Clock.UtcNow);
            if (state == GateOperationStatus.Failed) attempt.Acknowledge(2, fixture.Clock.UtcNow);
            else attempt.MarkUncertain(state == GateOperationStatus.TimedOut);
            Assert.Equal(state, attempt.Status);
            db.Add(attempt);
            await db.SaveChangesAsync();
            var row = Assert.Single((await cashier.GetFromJsonAsync<Pagination<ActiveTicketDto>>(ActivePath))!.Data);
            Assert.Equal((ticket.Id, fine.Amount, 0m), (row.TicketId, row.SanctionAmount, row.PaidSanctionAmount));
        }
        await db.Entry(ticket).ReloadAsync();
        Assert.Null(ticket.EndDate);
        Assert.Equal(fixture.Clock.BusinessDate, ticket.ValidExitDate);
        Assert.Equal(3, await db.Set<GateOperation>().CountAsync());
        Assert.Equal(SanctionPaymentStatus.Assessed, (await db.Set<TicketExceedTransaction>().AsNoTracking().SingleAsync()).PaymentStatus);
        ticket.CompleteExit(seed.ExitGate, fixture.Clock.LocalNow);
        await db.SaveChangesAsync();
        var empty = await cashier.GetFromJsonAsync<Pagination<ActiveTicketDto>>(ActivePath);
        Assert.Empty(empty!.Data);
        Assert.Equal(0, empty.TotalItems);
    }

    [SqlFact]
    public async Task Pr15SupervisorNeedsCurrentExitScopeAndPermissionForReadOnlyInventory()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync(true);
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.Supervisor);
        using var entrance = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        using var missingGate = await fixture.CreateHttpClientAsync(null, seed.Supervisor);
        using var anonymous = new HttpClient { BaseAddress = cashier.BaseAddress };
        await using var db = fixture.OpenDb();
        var adminId = await db.Set<User>().Where(u => u.RoleId == SystemRoles.AdminRoleId).Select(u => u.Id).SingleAsync();
        using var admin = await fixture.CreateHttpClientAsync(seed.ExitGate, adminId);
        foreach (var authorized in new[] { cashier, supervisor })
            Assert.Equal(seed.TicketId, Assert.Single((await authorized.GetFromJsonAsync<Pagination<ActiveTicketDto>>(ActivePath))!.Data).TicketId);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(ActivePath)).StatusCode);
        foreach (var denied in new[] { entrance, missingGate, admin })
            Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(ActivePath)).StatusCode);

        // This test principal has CollectTickets but no GetTickets claim.
        var deniedClaim = await fixture.SendAsync(new GetTicketInsideParkV2Query(), seed.ExitGate, seed.Supervisor, "Supervisor");
        Assert.Equal("Gate.Forbidden", Assert.Single(deniedClaim.Errors).Code);
        var invalidGate = await fixture.SendAsync(new GetTicketInsideParkV2Query(), Guid.NewGuid(), seed.Supervisor,
            "Supervisor", "GetTickets");
        Assert.Equal("Gate.Forbidden", Assert.Single(invalidGate.Errors).Code);
        var request = new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() };
        Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.PostAsJsonAsync(ExitPath, request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.PostAsJsonAsync("/api/Ticket/CollectCashierV2",
            new { ticketId = seed.TicketId, expectedBasePrice = 20 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.PostAsJsonAsync("/api/TicketExceedTransaction/Create",
            Payment(seed, seed.OrdinaryId, 25, "supervisor"))).StatusCode);
        Assert.Empty(db.Set<GateOperation>());
        Assert.Empty(db.Set<TicketExceedTransaction>());

        db.Remove(await db.Set<RolePermission>().SingleAsync(p => p.RoleId == SystemRoles.SupervisorRoleId &&
            p.Permission.NameEn == "GetTickets"));
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.GetAsync(ActivePath)).StatusCode);
        (await cashier.GetAsync(ActivePath)).EnsureSuccessStatusCode();
    }

    [SqlFact]
    public async Task Pr15VisitorAndSubscriberCardSearchFiltersBeforeSqlPagingForBothReaders()
    {
        var probe = new ActiveSqlProbe();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1,
            entranceSettings: SoftwareExitSettings(), sqlProbe: probe);
        var seed = await fixture.SeedAsync(true);
        using var cashier = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.Supervisor);
        await using var db = fixture.OpenDb();
        var park = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Enter,
            VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
        db.Add(park);
        await db.SaveChangesAsync();
        var outside = ParkingGate.Create(10, GateType.Entrance, park.Id, controlIp: "54327");
        db.Add(outside);
        await db.SaveChangesAsync();
        Ticket AddCard(string card, int minute, string? plate = null, Guid? entry = null, bool pending = false, bool member = false)
        {
            var ticket = Ticket.Create(seed.StartDate.AddMinutes(minute), 0, entry ?? seed.EntryGate,
                seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
            if (member) ticket.SetSubscriber("never-search-this", plate, card);
            else
            {
                ticket.AssignVisitorCard(card);
                if (plate != null) ticket.SetVehicleNumber(plate);
                ticket.ConfirmBasePayment(seed.EntryCashier, entry ?? seed.EntryGate, fixture.Clock.UtcNow);
            }
            if (!pending) ticket.ConfirmEntry(fixture.Clock.UtcNow);
            db.Add(ticket);
            return ticket;
        }
        var plain = AddCard("00076541", 1);
        var visitor = AddCard("00076542", 2, "VIS 001");
        var subscriber = AddCard("00076543", 3, "SUB 001", member: true);
        AddCard("00076541", 4, entry: outside.Id);
        AddCard("00076544", 5, pending: true);
        var archived = AddCard("00076545", 6);
        await db.SaveChangesAsync();
        (await cashier.PostAsJsonAsync(ExitPath, new ExitTicketCommand { TicketId = archived.Id, RequestId = Guid.NewGuid() }))
            .EnsureSuccessStatusCode();
        Assert.True(await db.Set<TicketArchive>().AnyAsync(x => x.Id == archived.Id));

        async Task<Pagination<ActiveTicketDto>> Search(HttpClient client, string text, int page = 1) =>
            (await client.GetFromJsonAsync<Pagination<ActiveTicketDto>>(
                $"{ActivePath}?searchText={Uri.EscapeDataString(text)}&pageSize=2&pageNumber={page}"))!;
        foreach (var reader in new[] { supervisor, cashier })
        {
            probe.Commands.Clear();
            var first = await Search(reader, " 0007654 ");
            Assert.Equal(2, probe.Commands.Count);
            Assert.Contains("COUNT(", probe.Commands[0]);
            Assert.Contains("CardNumber", probe.Commands[0]);
            Assert.Contains("FETCH NEXT", probe.Commands[1]);
            Assert.Equal((3, 2), (first.TotalItems, first.TotalPages));
            Assert.Equal(new[] { subscriber.Id, visitor.Id }, first.Data.Select(x => x.TicketId));
            var last = Assert.Single((await Search(reader, "7654", 2)).Data);
            Assert.Equal(plain.Id, last.TicketId);
            Assert.Null(last.VehicleNumber);
            Assert.False(last.IsSubscriber);
            foreach (var ticket in new[] { plain, visitor, subscriber })
                Assert.Equal(ticket.Id, Assert.Single((await Search(reader, ticket.CardNumber!)).Data).TicketId);
            foreach (var text in new[] { "v i s 0", "VIS001" })
                Assert.Equal(visitor.Id, Assert.Single((await Search(reader, text)).Data).TicketId);
            foreach (var text in new[] { "000076541", "00076544", "00076545", "never-search-this" })
                Assert.Empty((await Search(reader, text)).Data);
        }
    }
}
