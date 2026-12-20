using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.TicketsManagement.Command.CollectEnterTickets;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Feature.TicketsManagement.Command.CalculateSalary;
using NPark.Application.Feature.TicketsManagement.Command.CollectDailyTicket;
using NPark.Application.Feature.Reports.Query.GetSupervisorCollectionReport;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlFact]
    public async Task FinancePreviousDayPreviewSelectionReplayRecoveryAndScope()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        using var supervisor = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        using var otherGate = await fixture.CreateHttpClientAsync(data.ExitGate, data.Supervisor);
        using var cashier = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        const string api = "/api/Finance/";
        const string path = api + "settlements";
        var employee = data.EntryCashier;
        var active = await fixture.CreateTicketAsync(data, 12.50m, true);
        var first = new PaymentKey("Base", data.TicketId);
        var second = new PaymentKey("Base", active.Id);
        var request = new ConfirmParkingSettlement(Guid.NewGuid(), employee, [first, second], 32.50m);
        var prior = fixture.Clock.BusinessDate.AddDays(-1).ToString("yyyy-MM-dd");
        var page = await ReadDashboard(supervisor, api + $"payments/explorer?settlementStatus=Unsettled&cashierId={employee}&paymentCategory=Base&pageSize=1");
        Assert.Equal(32.50m, page.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(2, Total(page));
        Assert.Single(Data(page).EnumerateArray());
        var yesterday = await ReadDashboard(supervisor, api + $"payments/explorer?settlementStatus=Unsettled&from={prior}&to={prior}");
        Assert.Equal(first.SourceRecordId, Assert.Single(Data(yesterday).EnumerateArray()).GetProperty("sourceRecordId").GetGuid());
        var balances = await ReadDashboard(supervisor, api + "balances");
        Assert.Equal(32.50m, Assert.Single(Data(balances).EnumerateArray()).GetProperty("baseAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await otherGate.GetAsync(api + $"payments/explorer?settlementStatus=Unsettled&paymentGateId={data.EntryGate}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await otherGate.PostAsJsonAsync(path, request)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await supervisor.PostAsJsonAsync(path, request with { EmployeeUserId = data.ExitCashier })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await supervisor.PostAsJsonAsync(path, request with { Items = [] })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await supervisor.PostAsJsonAsync(path, request with { Items = [first, first] })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await supervisor.PostAsJsonAsync(path, request with { ExpectedTotalAmount = 32 })).StatusCode);
        var preview = await (await supervisor.PostAsJsonAsync(path + "/preview", request)).Content.ReadFromJsonAsync<ParkingPreview>();
        Assert.True(preview!.Eligible);
        Assert.Equal(32.50m, preview.TotalAmount);
        await using (var db = fixture.OpenDb())
        {
            Assert.False(await db.Set<TicketCollectionTransaction>().AnyAsync());
            Assert.False(await db.Set<Ticket>().AnyAsync(x => x.IsCollected));
        }
        using (var ignored = await supervisor.PostAsJsonAsync(path, request)) ignored.EnsureSuccessStatusCode();
        await fixture.RestartAsync();
        using var recovered = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        var lookup = await recovered.GetStringAsync(path + "/by-request/" + request.RequestId);
        var receipt = await recovered.GetFromJsonAsync<ParkingReceipt>(path + "/by-request/" + request.RequestId);
        Assert.Equal(lookup, await recovered.GetStringAsync(path + "/" + receipt!.SettlementId));
        await fixture.CreateTicketAsync(data, 7, true);
        var replay = await recovered.PostAsJsonAsync(path, request with { Items = [second, first], ExpectedTotalAmount = 32.5m });
        Assert.Equal(lookup, await replay.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await recovered.PostAsJsonAsync(path, request with { ExpectedTotalAmount = 7 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await recovered.PostAsJsonAsync(path, request with { RequestId = Guid.NewGuid() })).StatusCode);
        using var denied = await fixture.CreateHttpClientAsync(data.ExitGate, data.Supervisor);
        Assert.Equal(HttpStatusCode.NotFound, (await denied.GetAsync(path + "/" + receipt.SettlementId)).StatusCode);
        var history = await recovered.GetFromJsonAsync<ParkingHistoryPage>(path + $"?employeeUserId={employee}");
        Assert.Equal(receipt.SettlementId, Assert.Single(history!.Data).SettlementId);
        foreach (var (filter, amount) in new[] { ("", 39.50m), ("?settlementStatus=Settled", 32.50m), ("?settlementStatus=Unsettled", 7m) })
            Assert.Equal(amount, (await ReadDashboard(recovered, api + "payments/explorer" + filter)).GetProperty("totalAmount").GetDecimal());
        Assert.Equal(0, Total(await ReadDashboard(denied, api + $"settlements/explorer?settlementId={receipt.SettlementId}")));
        Assert.Equal(0, Total(await ReadDashboard(denied, api + $"payments/explorer?sourceRecordId={first.SourceRecordId}")));
        Assert.Equal(2, Total(await ReadDashboard(recovered, api + $"settlements/explorer?settlementId={receipt.SettlementId}")));
    }

    [SqlFact]
    public async Task FinanceStrictQuotesConcurrentConfirmationZeroAndImmutablePrice()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, recoveryIntervalSeconds: 60);
        var data = await fixture.SeedAsync(true);
        var (_, _, tier) = await SeedPricingAsync(fixture);
        await SetPricingModeAsync(fixture, PriceType.Exit, TimeSpan.FromMinutes(2));
        await using var db = fixture.OpenDb();
        db.Attach(tier);
        db.Add(OrderPricingSchema.Create(tier, 1));
        var ticket = Ticket.Create(fixture.Clock.LocalNow.AddMinutes(-59), 0, data.EntryGate, data.EntryCashier,
            fixture.Clock.BusinessDate, PriceType.Exit);
        var free = Ticket.Create(fixture.Clock.LocalNow, 0, data.EntryGate, data.EntryCashier, fixture.Clock.BusinessDate, PriceType.Exit);
        ticket.ConfirmEntry(fixture.Clock.UtcNow);
        free.ConfirmEntry(fixture.Clock.UtcNow);
        db.AddRange(ticket, free);
        await db.SaveChangesAsync();
        using var cashier = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        using var wrong = await fixture.CreateHttpClientAsync(data.ExitGate, data.Supervisor);
        const string confirm = "/api/Ticket/CollectCashierV2";
        const string quote = "/api/Ticket/CalculateQrCodeTicketSalary";
        var id = new { ticketId = ticket.Id };
        var payment = new { id.ticketId, expectedBasePrice = 50 };
        using var anonymous = new HttpClient { BaseAddress = cashier.BaseAddress };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(quote, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/Finance/payments/explorer")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync("/api/Sanction/Add", new { name = "denied", amount = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrong.PostAsJsonAsync(quote, id)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await wrong.PostAsJsonAsync(confirm, payment)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cashier.PostAsJsonAsync(confirm, id)).StatusCode);
        (await cashier.PostAsJsonAsync(quote, new { ticketId = free.Id })).EnsureSuccessStatusCode();
        (await cashier.PostAsJsonAsync(confirm, new { ticketId = free.Id, expectedBasePrice = 0 })).EnsureSuccessStatusCode();
        (await cashier.PostAsJsonAsync(quote, id)).EnsureSuccessStatusCode();
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.Conflict, (await cashier.PostAsJsonAsync(confirm, new { id.ticketId, expectedBasePrice = 25 })).StatusCode);
        (await cashier.PostAsJsonAsync(quote, id)).EnsureSuccessStatusCode();
        var attempts = await Task.WhenAll(cashier.PostAsJsonAsync(confirm, payment),
            cashier.PostAsJsonAsync(quote, id), cashier.PostAsJsonAsync(confirm, payment));
        Assert.All(attempts, r => r.EnsureSuccessStatusCode());
        time.Advance(TimeSpan.FromHours(4));
        var fixedQuote = await (await cashier.PostAsJsonAsync(quote, id)).Content.ReadFromJsonAsync<CalculateSalaryCommandResponse>();
        Assert.Equal(50, fixedQuote!.PaidAmount);
        db.ChangeTracker.Clear();
        var stored = await db.Set<Ticket>().SingleAsync(x => x.Id == ticket.Id);
        Assert.Equal(data.ExitCashier, stored.BasePaymentCashierId);
        Assert.Equal(data.ExitGate, stored.BasePaymentGateId);
        Assert.Equal(PriceType.Exit, stored.PricingModeSnapshot);
        var zero = await db.Set<Ticket>().SingleAsync(x => x.Id == free.Id);
        Assert.Equal(BasePaymentStatus.NoCharge, zero.BasePaymentStatus);
        Assert.Null(zero.BasePaymentConfirmedAtUtc);
        var outstanding = await ReadDashboard(wrong, "/api/Finance/payments/explorer?settlementStatus=Unsettled");
        Assert.Equal(50, Assert.Single(Data(outstanding).EnumerateArray()).GetProperty("amount").GetDecimal());
    }

    [SqlFact]
    public async Task FinancePaidPendingEntrySettlesOnceWhileEntryCompletes()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), recoveryIntervalSeconds: 60);
        var data = await fixture.SeedAsync(true);
        var (tariff, _, _) = await SeedPricingAsync(fixture);
        using var cashier = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        async Task<HttpResponseMessage> Submit(decimal? amount)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(Guid.NewGuid().ToString()), "ClientRequestId");
            form.Add(new StringContent(tariff.Id.ToString()), "PricingSchemaId");
            form.Add(new StringContent("V2 ENTRY"), "VehicleNumber");
            if (amount.HasValue) form.Add(new StringContent(amount.Value.ToString()), "ExpectedBasePrice");
            return await cashier.PostAsync("/api/Ticket/AddTicketV2", form);
        }
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Submit(null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Submit(21)).StatusCode);
        var issued = await (await Submit(20)).Content.ReadFromJsonAsync<AddTicketCommandResponse>();
        Assert.True(issued!.PaymentConfirmed);
        await using var db = fixture.OpenDb();
        var pending = await db.PendingEntryRequests.AsNoTracking().SingleAsync();
        var key = new PaymentKey("Base", pending.TicketId);
        var command = new ConfirmParkingSettlement(Guid.NewGuid(), data.EntryCashier, [key], 20);
        var preview = await fixture.SendAsync(new PreviewParkingSettlement(data.EntryCashier, [key]), data.EntryGate, data.Supervisor, "Supervisor");
        Assert.Equal("PendingEntry", Assert.Single(preview.Value.Items).Source);
        (await fixture.SendAsync(new AdvanceGateOperation(issued.OperationId, GateTransition.Dispatch),
            data.EntryGate, data.EntryCashier, "EntranceCashier")).ThrowIfFailed();
        (await fixture.SendAsync(new RecordGateAcknowledgment(new GateAck(EntranceController, ulong.Parse(issued.CommandId), 0)),
            data.EntryGate, data.EntryCashier, "EntranceCashier")).ThrowIfFailed();
        var complete = new AdvanceGateOperation(issued.OperationId, GateTransition.Complete);
        var settle = fixture.SendAsync(command, data.EntryGate, data.Supervisor, "Supervisor");
        var completion = fixture.SendAsync(complete, data.EntryGate, data.EntryCashier, "EntranceCashier");
        await Task.WhenAll(settle, completion);
        var receipt = await fixture.SendAsync(command, data.EntryGate, data.Supervisor, "Supervisor");
        receipt.ThrowIfFailed();
        if ((await completion).IsFailure)
            (await fixture.SendAsync(complete, data.EntryGate, data.EntryCashier, "EntranceCashier")).ThrowIfFailed();
        Assert.Equal(EntryRequestStatus.Issued, (await db.PendingEntryRequests.SingleAsync()).Status);
        Assert.Equal(data.Supervisor, (await db.Set<Ticket>().SingleAsync(x => x.Id == pending.TicketId)).CollectedBy);
        Assert.Equal(pending.TicketId, (await db.Set<TicketCollectionTransactionTicket>().SingleAsync()).SourceRecordId);
        using var reader = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        Assert.Equal(40, (await ReadDashboard(reader, "/api/Finance/payments/explorer")).GetProperty("totalAmount").GetDecimal());
        Assert.Equal(20, (await ReadDashboard(reader, "/api/Finance/payments/explorer?settlementStatus=Settled")).GetProperty("totalAmount").GetDecimal());
    }

    [SqlFact]
    public async Task FinancePriorExitAndSanctionMixedBatchRollbackSnapshotAndPricingSwitch()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, entranceSettings: SoftwareExitSettings());
        var data = await fixture.SeedAsync(true);
        await SetPricingModeAsync(fixture, PriceType.Exit);
        var ticket = Ticket.Create(fixture.Clock.LocalNow, 30, data.EntryGate, data.EntryCashier, fixture.Clock.BusinessDate, PriceType.Exit);
        ticket.ConfirmEntry(fixture.Clock.UtcNow);
        ticket.SetPrice(30);
        ticket.ConfirmBasePayment(data.ExitCashier, data.ExitGate, fixture.Clock.UtcNow);
        await using var db = fixture.OpenDb();
        db.Add(ticket);
        await db.SaveChangesAsync();
        var pay = Payment(data, data.OrdinaryId, 25, "v2") with { TicketId = ticket.Id, ExpectedValidExitDate = fixture.Clock.BusinessDate };
        var fine = await fixture.PayAsync(pay, data);
        fine.ThrowIfFailed();
        var exited = await fixture.SendAsync(new ExitTicketCommand { TicketId = ticket.Id, RequestId = Guid.NewGuid() },
            data.ExitGate, data.ExitCashier, "ExitCashier");
        exited.ThrowIfFailed();
        Assert.False((await db.Set<TicketArchive>().AsNoTracking().SingleAsync()).IsCollected);
        Assert.Equal(fine.Value.TicketExceedTransactionId, (await fixture.PayAsync(pay, data)).Value.TicketExceedTransactionId);
        Assert.True((await fixture.PayAsync(pay with { ExpectedValidExitDate = fixture.Clock.BusinessDate.AddDays(1) }, data)).IsFailure);
        var paymentDate = fixture.Clock.BusinessDate;
        time.Advance(TimeSpan.FromDays(1));
        await SetPricingModeAsync(fixture, PriceType.Enter);
        Assert.True((await fixture.SendAsync(new CollectDailyTicketCommand(), data.ExitGate, data.Supervisor, "Supervisor")).IsFailure);
        var request = new ConfirmParkingSettlement(Guid.NewGuid(), data.ExitCashier,
            [new("Base", ticket.Id), new("Sanction", fine.Value.TicketExceedTransactionId)], 55);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE TicketCollectionTransactionLines ADD CONSTRAINT RejectNewLine CHECK (TotalAmount < 55)");
        Assert.True((await fixture.SendAsync(request, data.ExitGate, data.Supervisor, "Supervisor")).IsFailure);
        Assert.False(await db.Set<TicketCollectionTransaction>().AnyAsync());
        Assert.False((await db.Set<TicketArchive>().AsNoTracking().SingleAsync()).IsCollected);
        Assert.Null((await db.Set<TicketExceedTransaction>().AsNoTracking().SingleAsync()).SuperVisorCollectorId);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE TicketCollectionTransactionLines DROP CONSTRAINT RejectNewLine");
        var receipt = await fixture.SendAsync(request, data.ExitGate, data.Supervisor, "Supervisor");
        receipt.ThrowIfFailed();
        Assert.Equal(55, receipt.Value.TotalAmount);
        var today = fixture.Clock.LocalNow.Date;
        var report = await fixture.SendAsync(new GetSupervisorCollectionReportQuery
            { SupervisorId = data.Supervisor, FromDate = today, ToDate = today }, data.ExitGate, data.Supervisor, "Supervisor");
        Assert.Equal(30, report.Value.TotalExitTicketsAmount);
        Assert.Equal(25, report.Value.TotalExceedAmount);
        using var reader = await fixture.CreateHttpClientAsync(data.ExitGate, data.Supervisor);
        var payments = await ReadDashboard(reader, $"/api/Finance/payments/explorer?settlementStatus=Settled&from={paymentDate:yyyy-MM-dd}");
        Assert.Equal(55, payments.GetProperty("totalAmount").GetDecimal());
        Assert.All(Data(payments).EnumerateArray(), x => Assert.Equal(receipt.Value.SettlementId, x.GetProperty("settlementId").GetGuid()));
        Assert.Equal(0, Total(await ReadDashboard(reader, "/api/Finance/payments/explorer?from=" + fixture.Clock.BusinessDate.ToString("yyyy-MM-dd"))));
    }

    [SqlFact]
    public async Task FinanceConcurrentSupervisorsLegacyAndSameRequestHaveOneWinner()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        await using var db = fixture.OpenDb();
        var other = Fixture.NewUser("other", SystemRoles.SupervisorRoleId);
        db.Add(other);
        await db.SaveChangesAsync();
        var fine = await fixture.PayAsync(Payment(data, data.OrdinaryId, 25, "race"), data);
        fine.ThrowIfFailed();
        var sanction = new ConfirmParkingSettlement(Guid.NewGuid(), data.ExitCashier, [new("Sanction", fine.Value.TicketExceedTransactionId)], 25);
        var same = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            fixture.SendAsync(sanction, data.ExitGate, data.Supervisor, "Supervisor")));
        Assert.All(same, x => x.ThrowIfFailed());
        Assert.Single(same.Select(x => x.Value.SettlementId).Distinct());
        Assert.True((await fixture.SendAsync(sanction, data.ExitGate, other.Id, "Supervisor")).IsFailure);
        var command = new ConfirmParkingSettlement(Guid.NewGuid(), data.EntryCashier, [new("Base", data.TicketId)], 20);
        var contenders = await Task.WhenAll(fixture.SendAsync(command, data.EntryGate, data.Supervisor, "Supervisor"),
            fixture.SendAsync(command with { RequestId = Guid.NewGuid() }, data.EntryGate, other.Id, "Supervisor"));
        Assert.Single(contenders, x => x.IsSuccess);
        var active = await fixture.CreateTicketAsync(data, 20, true);
        var v2 = fixture.SendAsync(command with { RequestId = Guid.NewGuid(), Items = [new("Base", active.Id)] }, data.EntryGate, data.Supervisor, "Supervisor");
        var legacy = fixture.SendAsync(new CollectEnterTicketsCommand(), data.EntryGate, other.Id, "Supervisor");
        await Task.WhenAll(v2, legacy);
        Assert.NotEqual((await v2).IsSuccess, (await legacy).IsSuccess);
        Assert.Equal(3, await db.Set<TicketCollectionTransactionTicket>().CountAsync());
        Assert.Equal(65, await db.Set<TicketCollectionTransaction>().SumAsync(x => x.TotalAmountCollected));
        var duplicate = await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT dbo.TicketCollectionTransactions
                    (Id, Type, CollectedAt, CollectedBy, GateId, CreatedOnUtc, RequestId, RequestFingerprint, SettledAtUtc,
                     TotalItemsCollected, TotalAmountCollected)
                SELECT NEWID(), Type, CollectedAt, CollectedBy, GateId, CreatedOnUtc, RequestId, RequestFingerprint, SettledAtUtc,
                    TotalItemsCollected, TotalAmountCollected FROM dbo.TicketCollectionTransactions WHERE RequestId={sanction.RequestId}
                """));
        Assert.Equal(2601, duplicate.Number);
    }

    [SqlFact]
    public async Task FinanceArchiveRaceAndLegacyUnknownAttribution()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), entranceSettings: SoftwareExitSettings());
        var data = await fixture.SeedAsync(true);
        var settlement = new ConfirmParkingSettlement(Guid.NewGuid(), data.EntryCashier, [new("Base", data.TicketId)], 20);
        var exit = new ExitTicketCommand { TicketId = data.TicketId, RequestId = Guid.NewGuid() };
        var handover = fixture.SendAsync(settlement, data.EntryGate, data.Supervisor, "Supervisor");
        var archive = fixture.SendAsync(exit, data.ExitGate, data.ExitCashier, "ExitCashier");
        await Task.WhenAll(handover, archive);
        if ((await archive).IsFailure)
            (await fixture.SendAsync(exit, data.ExitGate, data.ExitCashier, "ExitCashier")).ThrowIfFailed();
        (await fixture.SendAsync(settlement, data.EntryGate, data.Supervisor, "Supervisor")).ThrowIfFailed();
        await using var db = fixture.OpenDb();
        Assert.True((await db.Set<TicketArchive>().SingleAsync()).IsCollected);
        Assert.Single(await db.Set<TicketCollectionTransactionTicket>().ToListAsync());
        var legacy = await fixture.CreateTicketAsync(data, 10, true);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Tickets SET BasePaymentStatus=0, BasePaymentCashierId=NULL, BasePaymentConfirmedAtUtc=NULL, BasePaymentGateId=NULL WHERE Id={legacy.Id}");
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        using var reader = await fixture.CreateHttpClientAsync(data.EntryGate, admin.Id);
        const string path = "/api/Finance/payments/explorer?settlementStatus=Unsettled";
        var all = await ReadDashboard(reader, path + "&missingCashier=true&missingPaymentGate=true&office=false");
        var unknown = Assert.Single(Data(all).EnumerateArray());
        Assert.Equal("null", unknown.GetProperty("cashierId").GetRawText());
        Assert.Equal("null", unknown.GetProperty("confirmedAtUtc").GetRawText());
        Assert.Equal("null", unknown.GetProperty("paymentGateId").GetRawText());
        Assert.Equal(0, Total(await ReadDashboard(reader, path + "&missingCashier=true&from=" + fixture.Clock.BusinessDate.ToString("yyyy-MM-dd"))));
        using var scoped = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        Assert.Equal(0, Total(await ReadDashboard(scoped, path)));
    }
}
