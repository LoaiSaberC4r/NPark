using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.Dashboard;
using NPark.Application.Feature.Reports.Query.GetSupervisorCollectionsReport;
using NPark.Application.Feature.TicketExceedTransactionsManagement.Command.CollectTicketExceedTransaction;
using NPark.Application.Feature.TicketsManagement.Command.CalculateSalary;
using NPark.Application.Feature.TicketsManagement.Command.CollectDailyTicket;
using NPark.Application.Feature.TicketsManagement.Command.CollectEnterTickets;
using NPark.Application.Feature.TicketsManagement.Command.ColletByCachier;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Feature.TicketsManagement.Query.GetUncollectedEnterTickets;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const string VerifyPath = "/api/Ticket/VerifyBasePayment";

    [SqlFact]
    public async Task FinanceRecoveryAdminReadOnlyAndGateBoundOverview()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), entranceSettings: SoftwareExitSettings());
        var data = await fixture.SeedAsync(true);
        await using var db = fixture.OpenDb();
        var adminId = await db.Set<User>().Where(x => x.RoleId == SystemRoles.AdminRoleId).Select(x => x.Id).SingleAsync();
        using var admin = await fixture.CreateHttpClientAsync(null, adminId);
        using var cashier = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        using var supervisor = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        using var entry = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        var selection = new ConfirmParkingSettlement(Guid.NewGuid(), data.EntryCashier, [new("Base", data.TicketId)], 20);
        const string path = "/api/Finance/settlements";
        Assert.True((await fixture.SendAsync(new DashboardQuery(Section.Payments, new()), data.EntryGate, adminId,
            "Supervisor", "ViewMembershipFinance")).IsFailure);
        Assert.True((await fixture.SendAsync(new DashboardQuery(Section.Payments, new()), data.EntryGate, adminId, "Admin")).IsFailure);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(path, selection)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync(path + "/preview", selection)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/Ticket/collect-enter-tickets", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync("/api/TicketExceedTransaction/collect-exceed-transactions", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/Ticket/GetDetails?gateId=" + data.EntryGate)).StatusCode);
        foreach (var route in new[] { "/api/Ticket/GetTicketsForEntryAdmin", "/api/Ticket/GetTicketsForExitAdmin" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(route)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.GetAsync(route)).StatusCode);
            (await admin.GetAsync(route)).EnsureSuccessStatusCode();
        }
        (await fixture.SendAsync(new ExitTicketCommand { TicketId = data.TicketId, RequestId = Guid.NewGuid() },
            data.ExitGate, data.ExitCashier, "ExitCashier")).ThrowIfFailed();
        const string overview = "/api/Ticket/GetTicketForExit";
        Assert.Contains(data.TicketId.ToString(), await cashier.GetStringAsync(overview));
        Assert.DoesNotContain(data.TicketId.ToString(), await entry.GetStringAsync(overview));
        var receipt = await (await supervisor.PostAsJsonAsync(path, selection)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ParkingReceipt>();
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(path + "/" + receipt!.SettlementId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(path + "/by-request/" + selection.RequestId)).StatusCode);
        var payments = await ReadDashboard(admin, "/api/Finance/payments/explorer?settlementStatus=Settled");
        Assert.Equal(20, payments.GetProperty("totalAmount").GetDecimal());
        Assert.Equal("Archive", Assert.Single(Data(payments).EnumerateArray()).GetProperty("source").GetString());
    }

    [SqlFact]
    public async Task FinanceRecoveryLostStrictResponseSurvivesArchiveSettlementAndPriceChange()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: SoftwareExitSettings());
        var data = await fixture.SeedAsync(true);
        var (_, _, tier) = await SeedPricingAsync(fixture);
        await SetPricingModeAsync(fixture, PriceType.Exit, TimeSpan.FromMinutes(2));
        await using var db = fixture.OpenDb();
        db.Attach(tier);
        db.Add(OrderPricingSchema.Create(tier, 1));
        var ticket = Ticket.Create(fixture.Clock.LocalNow.AddMinutes(-59), 0, data.EntryGate, data.EntryCashier,
            fixture.Clock.BusinessDate, PriceType.Exit);
        ticket.ConfirmEntry(fixture.Clock.UtcNow);
        db.Add(ticket);
        await db.SaveChangesAsync();

        using var client = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        var body = new VerifyBasePayment(ticket.Id, 25);
        var unpaid = await client.PostAsJsonAsync(VerifyPath, body);
        Assert.Equal(HttpStatusCode.Conflict, unpaid.StatusCode);
        Assert.Contains("BasePayment.Unpaid", await unpaid.Content.ReadAsStringAsync());
        (await client.PostAsJsonAsync("/api/Ticket/CalculateQrCodeTicketSalary", new { ticketId = ticket.Id })).EnsureSuccessStatusCode();
        var paidAt = fixture.Clock.UtcNow;
        using (var lost = await client.PostAsJsonAsync("/api/Ticket/CollectCashierV2", body))
            Assert.Equal(HttpStatusCode.NoContent, lost.StatusCode);

        var reads = Enumerable.Range(0, 4).Select(_ => client.PostAsJsonAsync(VerifyPath, body)).ToArray();
        var exit = new ExitTicketCommand { TicketId = ticket.Id, RequestId = Guid.NewGuid() };
        var archive = fixture.SendAsync(exit, data.ExitGate, data.ExitCashier, "ExitCashier");
        foreach (var response in await Task.WhenAll(reads))
        {
            var proof = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<BasePaymentReceipt>();
            Assert.Contains(proof!.Source, new[] { "Ticket", "Archive" });
            Assert.Equal(new BasePaymentReceipt(ticket.Id, "Confirmed", proof.Source, 25, data.ExitCashier,
                data.ExitGate, paidAt, "Exit"), proof);
        }
        if ((await archive).IsFailure)
            (await fixture.SendAsync(exit, data.ExitGate, data.ExitCashier, "ExitCashier")).ThrowIfFailed();

        var settle = new ConfirmParkingSettlement(Guid.NewGuid(), data.ExitCashier, [new("Base", ticket.Id)], 25);
        (await fixture.SendAsync(settle, data.ExitGate, data.Supervisor, "Supervisor")).ThrowIfFailed();
        time.Advance(TimeSpan.FromDays(1));
        await SetPricingModeAsync(fixture, PriceType.Enter);
        var version = (await db.Set<TicketArchive>().AsNoTracking().SingleAsync()).RowVersion;
        using var fresh = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        var verified = await fresh.PostAsJsonAsync(VerifyPath, body);
        var receipt = await verified.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<BasePaymentReceipt>();
        Assert.Equal(new BasePaymentReceipt(ticket.Id, "Confirmed", "Archive", 25, data.ExitCashier, data.ExitGate, paidAt, "Exit"), receipt);
        Assert.Equal(DateTimeKind.Utc, receipt!.PaymentConfirmedAtUtc.Kind);
        Assert.Equal(HttpStatusCode.NotFound, (await fresh.PostAsJsonAsync("/api/Ticket/CollectCashierV2", body)).StatusCode);
        var mismatch = await fresh.PostAsJsonAsync(VerifyPath, body with { ExpectedBasePrice = 50 });
        Assert.Equal(HttpStatusCode.Conflict, mismatch.StatusCode);
        Assert.Contains("BasePayment.AmountMismatch", await mismatch.Content.ReadAsStringAsync());
        Assert.Equal(version, (await db.Set<TicketArchive>().AsNoTracking().SingleAsync()).RowVersion);
        Assert.False(await db.Set<Ticket>().AnyAsync(x => x.Id == ticket.Id));
        Assert.Single(await db.Set<TicketCollectionTransactionTicket>().ToListAsync());
    }

    [SqlFact]
    public async Task FinanceRecoveryRejectsWrongCashierGateSystemRoleAndIncompleteEvidence()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), entranceSettings: SoftwareExitSettings());
        var data = await fixture.SeedAsync(true);
        await using var db = fixture.OpenDb();
        var other = Fixture.NewUser("other-exit", SystemRoles.ExitCashierRoleId);
        var gate = await db.Set<ParkingGate>().SingleAsync(x => x.Id == data.ExitGate);
        var second = ParkingGate.Create(3, GateType.Exit, gate.ParkingSystemConfigurationId, controlIp: "54322");
        var ticket = Ticket.Create(fixture.Clock.LocalNow, 30, data.EntryGate, data.EntryCashier,
            fixture.Clock.BusinessDate, PriceType.Exit);
        ticket.ConfirmEntry(fixture.Clock.UtcNow);
        ticket.SetPrice(30);
        ticket.ConfirmBasePayment(data.ExitCashier, data.ExitGate, fixture.Clock.UtcNow);
        db.AddRange(other, second, ticket);
        await db.SaveChangesAsync();
        (await fixture.SendAsync(new ExitTicketCommand { TicketId = ticket.Id, RequestId = Guid.NewGuid() },
            data.ExitGate, data.ExitCashier, "ExitCashier")).ThrowIfFailed();
        using var correct = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        using var anonymous = new HttpClient { BaseAddress = correct.BaseAddress };
        var body = new VerifyBasePayment(ticket.Id, 30);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(VerifyPath, body)).StatusCode);
        foreach (var (gateId, userId) in new[] { (data.ExitGate, other.Id), (second.Id, data.ExitCashier),
                     (data.EntryGate, data.EntryCashier), (data.ExitGate, data.Supervisor) })
        {
            using var wrong = await fixture.CreateHttpClientAsync(gateId, userId);
            var denied = await wrong.PostAsJsonAsync(VerifyPath, body);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.DoesNotContain(data.ExitCashier.ToString(), await denied.Content.ReadAsStringAsync());
        }
        Assert.True((await fixture.SendAsync(body, data.ExitGate, data.ExitCashier, "ExitCashier")).IsFailure);
        Assert.True((await fixture.SendAsync(body, data.ExitGate, data.Supervisor, "ExitCashier", "GetTickets")).IsFailure);
        Assert.Equal(HttpStatusCode.NotFound, (await correct.PostAsJsonAsync(VerifyPath, body with { TicketId = Guid.NewGuid() })).StatusCode);
        foreach (var amount in new decimal?[] { null, -1, 30.001m })
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await correct.PostAsJsonAsync(VerifyPath, body with { ExpectedBasePrice = amount })).StatusCode);
        var free = await fixture.CreateTicketAsync(data, 0, true);
        using var entry = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        var zero = await entry.PostAsJsonAsync(VerifyPath, new VerifyBasePayment(free.Id, 0));
        Assert.Contains("BasePayment.NoCharge", await zero.Content.ReadAsStringAsync());
        (await entry.PostAsJsonAsync(VerifyPath, new VerifyBasePayment(data.TicketId, 20))).EnsureSuccessStatusCode();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE TicketArchive SET BasePaymentConfirmedAtUtc=NULL WHERE Id={ticket.Id}");
        var unverified = await correct.PostAsJsonAsync(VerifyPath, body);
        Assert.Contains("BasePayment.Unverified", await unverified.Content.ReadAsStringAsync());

        var foreign = ParkingSystemConfiguration.Create(1, 1, 100, PriceType.Exit,
            VehiclePassengerData.ScannerId, PrintType.QrCode, true, true, true, null);
        db.Add(foreign);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingGate SET ParkingSystemConfigurationId={foreign.Id} WHERE Id={data.ExitGate}");
        Assert.Equal(HttpStatusCode.Forbidden, (await correct.PostAsJsonAsync(VerifyPath, body)).StatusCode);
    }

    [SqlFact]
    public async Task FinanceRecoveryIssuedOrphansAndConflictingFlagsRemainVisibleButCannotBeCharged()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime());
        var data = await fixture.SeedAsync(true);
        await using var db = fixture.OpenDb();
        var unpaid = Ticket.Create(fixture.Clock.LocalNow, 20, data.EntryGate, data.EntryCashier,
            fixture.Clock.BusinessDate, PriceType.Enter);
        unpaid.ConfirmEntry(fixture.Clock.UtcNow);
        db.Add(unpaid);
        var orphan = Guid.NewGuid();
        foreach (var id in new[] { unpaid.Id, orphan })
            db.Add(new PendingEntryRequest(id, data.EntryGate, data.EntryCashier, 1, PriceType.Enter, 20, null,
                fixture.Clock.LocalNow, fixture.Clock.UtcNow, Guid.NewGuid(), "test", null, null, null));
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlRawAsync("UPDATE PendingEntryRequests SET Status=4, CurrentOperationId=NEWID(), CompletedAtUtc=CreatedAtUtc");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Tickets SET IsCashierCollected=0 WHERE Id={data.TicketId}");
        using var finance = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        var report = await ReadDashboard(finance, "/api/Finance/payments/explorer");
        Assert.Equal(60, report.GetProperty("totalAmount").GetDecimal());
        var keys = Data(report).EnumerateArray().Select(x => new PaymentKey("Base", x.GetProperty("sourceRecordId").GetGuid())).ToArray();
        Assert.Equal(3, keys.Distinct().Count());
        Assert.All(Data(report).EnumerateArray(), x => Assert.True(x.GetProperty("ambiguous").GetBoolean()));
        var preview = await fixture.SendAsync(new PreviewParkingSettlement(data.EntryCashier, keys),
            data.EntryGate, data.Supervisor, "Supervisor");
        Assert.Equal(3, preview.Value.Unavailable.Length);
        Assert.True((await fixture.SendAsync(new CollectEnterTicketsCommand(), data.EntryGate, data.Supervisor, "Supervisor")).IsFailure);
        using var client = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        foreach (var id in new[] { unpaid.Id, data.TicketId })
        {
            var payment = new VerifyBasePayment(id, 20);
            foreach (var path in new[] { VerifyPath, "/api/Ticket/CollectCashierV2", "/api/Ticket/CollectCashier" })
                Assert.Contains("BasePayment.Unverified", await (await client.PostAsJsonAsync(path, payment)).Content.ReadAsStringAsync());
        }
        Assert.Empty(await db.Set<TicketCollectionTransaction>().ToListAsync());
    }

    [SqlFact]
    public async Task FinanceRecoveryLegacyDailyAndExceedCannotRecollectAfterSourceFlagsDrift()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime());
        var data = await fixture.SeedAsync(true);
        await using var db = fixture.OpenDb();
        var ticket = Ticket.Create(fixture.Clock.LocalNow, 30, data.EntryGate, data.EntryCashier,
            fixture.Clock.BusinessDate, PriceType.Exit);
        ticket.ConfirmEntry(fixture.Clock.UtcNow);
        ticket.SetPrice(30);
        ticket.ConfirmBasePayment(data.ExitCashier, data.ExitGate, fixture.Clock.UtcNow);
        db.Add(ticket);
        await db.SaveChangesAsync();
        var fine = await fixture.PayAsync(Payment(data, data.OrdinaryId, 25, "legacy-guard") with
            { TicketId = ticket.Id, ExpectedValidExitDate = fixture.Clock.BusinessDate }, data);
        fine.ThrowIfFailed();
        var keys = new PaymentKey[] { new("Base", ticket.Id), new("Sanction", fine.Value.TicketExceedTransactionId) };
        var batch = new ConfirmParkingSettlement(Guid.NewGuid(), data.ExitCashier, keys, 55);
        (await fixture.SendAsync(new CollectDailyTicketCommand(), data.ExitGate, data.Supervisor, "Supervisor")).ThrowIfFailed();
        Assert.True((await fixture.SendAsync(batch, data.ExitGate, data.Supervisor, "Supervisor")).IsFailure);
        var single = batch with { Items = [keys[1]], ExpectedTotalAmount = 25 };
        (await fixture.SendAsync(single, data.ExitGate, data.Supervisor, "Supervisor")).ThrowIfFailed();
        (await fixture.SendAsync(new CollectEnterTicketsCommand(), data.EntryGate, data.Supervisor, "Supervisor")).ThrowIfFailed();
        await db.Database.ExecuteSqlRawAsync("UPDATE Tickets SET IsCollected=0,CollectedBy=NULL,CollectedDate=NULL");
        await db.Database.ExecuteSqlRawAsync("UPDATE TicketExceedTransactions SET SuperVisorCollectorId=NULL,SuperVisorCollectedAt=NULL");
        Assert.True((await fixture.SendAsync(new CollectDailyTicketCommand(), data.ExitGate, data.Supervisor, "Supervisor")).IsFailure);
        Assert.True((await fixture.SendAsync(new CollectTicketExceedTransactionCommand(), data.ExitGate, data.Supervisor, "Supervisor")).IsFailure);
        Assert.True((await fixture.SendAsync(new CollectEnterTicketsCommand(), data.EntryGate, data.Supervisor, "Supervisor")).IsFailure);
        Assert.True((await fixture.SendAsync(batch with { RequestId = Guid.NewGuid() }, data.ExitGate, data.Supervisor, "Supervisor")).IsFailure);
        var legacy = await fixture.SendAsync(new GetUncollectedEnterTicketsQuery(), data.EntryGate, data.Supervisor, "Supervisor");
        Assert.Empty(legacy.Value.Tickets);
        using var finance = await fixture.CreateHttpClientAsync(data.ExitGate, data.Supervisor);
        var report = await ReadDashboard(finance, "/api/Finance/payments/explorer?settlementStatus=Settled");
        Assert.Equal(55, report.GetProperty("totalAmount").GetDecimal());
        Assert.All(Data(report).EnumerateArray(), row => Assert.True(row.GetProperty("ambiguous").GetBoolean()));
        var today = fixture.Clock.LocalNow.Date;
        var summary = await fixture.SendAsync(new GetSupervisorCollectionsReportQuery
            { SupervisorId = data.Supervisor, From = today, To = today }, data.ExitGate, data.Supervisor, "Supervisor");
        Assert.Empty(summary.Value.PendingExceedCollections);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Tickets SET IsCashierCollected=0, BasePaymentCashierId=NULL, BasePaymentGateId=NULL, BasePaymentConfirmedAtUtc=NULL, BasePaymentStatus=1 WHERE Id={ticket.Id}");
        var quote = await fixture.SendAsync(new CalculateSalaryCommand { TicketId = ticket.Id }, data.ExitGate, data.ExitCashier, "ExitCashier");
        Assert.Contains(quote.Errors, x => x.Code == "BasePayment.Unverified");
        Assert.Equal(3, await db.Set<TicketCollectionTransactionTicket>().CountAsync());
        Assert.Equal(75, await db.Set<TicketCollectionTransaction>().SumAsync(x => x.TotalAmountCollected));
    }
}
