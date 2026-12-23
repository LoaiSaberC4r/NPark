using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.ParkingMembershipsManagement;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Feature.TicketsManagement.Query.ValidateExitByVehicleNumber;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const string Drawers = "/api/Finance/gate-settlements";

    private static async Task<T> CheckedBody<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode} {body}");
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<GateSettlementPreview> PreviewDrawer(HttpClient client) =>
        await CheckedBody<GateSettlementPreview>(await client.PostAsJsonAsync(Drawers + "/preview", new { }));

    private static ConfirmGateSettlement ConfirmDrawer(GateSettlementPreview preview) =>
        new(Guid.NewGuid(), preview.TotalOutstandingAmount, preview.SnapshotToken);

    [SqlFact]
    public async Task DrawerMixedEmployeesDaysAndLargeHandoverReconcileAndRecoverAfterRestart()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync();
        var other = await AnotherEntranceAsync(fixture);
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        using var office = await fixture.CreateHttpClientAsync(null, admin.Id);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        using var outside = await fixture.CreateHttpClientAsync(other.Gate, seed.Supervisor);
        using var first = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        var purchase = Register(plan.Id) with { CardNumber = null };
        var before = await PreviewDrawer(supervisor);
        Assert.Equal((20m, 1), (before.BaseAmount, before.BaseCount));
        var original = await CheckedBody<MembershipReceipt>(await first.PostAsync(Members + "/Add", Form(purchase)));
        await ProblemAsync(await supervisor.PostAsJsonAsync(Drawers, ConfirmDrawer(before)),
            HttpStatusCode.Conflict, "Finance.DrawerSnapshotChanged");
        (await first.PostAsJsonAsync(LogoutPath, new { })).EnsureSuccessStatusCode();
        using var second = await fixture.CreateHttpClientAsync(seed.EntryGate, other.Cashier);
        var renewal = Renew(original);
        var extended = await CheckedBody<MembershipReceipt>(await second.PostAsJsonAsync(
            $"{Members}/{original.MembershipId}/Renew", renewal.Request));
        Assert.Equal(extended, await CheckedBody<MembershipReceipt>(await second.PostAsJsonAsync(
            $"{Members}/{original.MembershipId}/Renew", renewal.Request)));
        await CheckedBody<MembershipReceipt>(await office.PostAsync(Members + "/Add", Form(Register(plan.Id, 2))));
        using var remote = await fixture.CreateHttpClientAsync(other.Gate, seed.EntryCashier);
        await CheckedBody<MembershipReceipt>(await remote.PostAsync(Members + "/Add", Form(Register(plan.Id, 3))));
        Assert.Equal((500m, 1), ((await PreviewDrawer(outside)).MembershipAmount, (await ReadBalanceAsync(outside)).TotalPaymentCount));
        var stale = await PreviewDrawer(supervisor);
        for (var n = 0; n < 105; n++)
        {
            var ticket = Ticket.Create(fixture.Clock.LocalNow, 1, seed.EntryGate, other.Cashier,
                fixture.Clock.BusinessDate, PriceType.Enter);
            ticket.ConfirmBasePayment(other.Cashier, seed.EntryGate, fixture.Clock.UtcNow);
            ticket.ConfirmEntry(fixture.Clock.UtcNow);
            db.Add(ticket);
        }
        await db.SaveChangesAsync();
        await ProblemAsync(await supervisor.PostAsJsonAsync(Drawers, ConfirmDrawer(stale)),
            HttpStatusCode.Conflict, "Finance.DrawerSnapshotChanged");
        var balance = await ReadBalanceAsync(second, "?pageSize=1&employeeUserId=" + seed.EntryCashier);
        Assert.Equal((1125m, 108, 125m, 0m, 1000m, 500m, 500m), (balance.TotalOutstandingAmount,
            balance.TotalPaymentCount, balance.BaseAmount, balance.SanctionAmount, balance.MembershipAmount,
            balance.NewMembershipAmount, balance.RenewalAmount));
        Assert.Equal(520m, balance.Transactions.FilteredOutstandingAmount);
        var line = Assert.Single(balance.Transactions.Data);
        Assert.Equal((original.MembershipId, original.TransactionId, "Original", "Creation"),
            (line.MembershipId, line.MembershipTransactionId, line.MemberName, line.MembershipAction));
        Assert.Null(line.TicketId);
        var preview = await PreviewDrawer(supervisor);
        Assert.True(preview.CanSettle);
        Assert.Equal(balance.Employees, preview.Employees);
        Assert.Equal(2, preview.Employees.Count);
        var confirm = ConfirmDrawer(preview);
        Assert.Equal(HttpStatusCode.BadRequest, (await supervisor.PostAsJsonAsync(Drawers,
            new { confirm.RequestId, confirm.ExpectedTotalAmount, confirm.SnapshotToken, employeeUserId = other.Cashier })).StatusCode);
        await ProblemAsync(await supervisor.PostAsJsonAsync(Drawers, confirm with { ExpectedTotalAmount = 1 }),
            HttpStatusCode.Conflict, "Finance.DrawerAmountChanged");
        var seenAfterCommit = false;
        fixture.Notifications.OnBalanceAsync = async gate =>
        {
            await using var check = fixture.OpenDb();
            seenAfterCommit = gate == seed.EntryGate && await check.Set<GateSettlement>().AnyAsync();
            throw new InvalidOperationException("Injected refresh failure");
        };
        var timer = Stopwatch.StartNew();
        var response = await supervisor.PostAsJsonAsync(Drawers, confirm);
        output.WriteLine($"108-payment confirmation including HTTP and audit took {timer.ElapsedMilliseconds} ms");
        var receipt = await CheckedBody<GateSettlementReceipt>(response);
        Assert.True(seenAfterCommit);
        Assert.Equal((1125m, 108, 2, 2), (receipt.TotalAmount, receipt.TransactionCount,
            receipt.ParkingSettlementIds.Length, receipt.MembershipSettlementIds.Length));
        Assert.Equal(receipt.TotalAmount, receipt.Employees.Sum(e => e.OutstandingAmount));
        Assert.Equal(receipt.TotalAmount, receipt.Items.Sum(p => p.Payment.Amount));
        Assert.Equal(108, receipt.Items.Select(x => (x.Payment.Category, x.Payment.SourceRecordId)).Distinct().Count());
        Assert.Equal(2, await db.Set<TicketCollectionTransaction>().CountAsync(x => x.GateSettlementId == receipt.GateSettlementId));
        Assert.Equal(2, await db.Set<MembershipSettlement>().CountAsync(x => x.GateSettlementId == receipt.GateSettlementId));
        Assert.Equal(2, await db.Set<MembershipTransaction>().CountAsync(x => x.SettlementId == null));
        Assert.Equal(0m, (await ReadBalanceAsync(second)).TotalOutstandingAmount);
        var summary = Data(await ReadDashboard(office, "finance/summary?from=" +
            fixture.Clock.BusinessDate.AddDays(-2).ToString("yyyy-MM-dd") + "&to=" + fixture.Clock.BusinessDate.ToString("yyyy-MM-dd")));
        Assert.Equal(2125m, summary.GetProperty("totalConfirmedRevenue").GetDecimal());
        Assert.Equal(1, summary.GetProperty("settlementActivity").GetProperty("settlementCount").GetInt32());
        Assert.Equal(1125m, summary.GetProperty("settlementActivity").GetProperty("amount").GetDecimal());
        var explorer = await ReadDashboard(office, "/api/Finance/settlements/explorer?settlementId=" + receipt.GateSettlementId);
        Assert.Equal(1125m, explorer.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.NotFound, (await outside.GetAsync($"{Drawers}/{receipt.GateSettlementId}")).StatusCode);
        var empty = await PreviewDrawer(supervisor);
        Assert.False(empty.CanSettle);
        await ProblemAsync(await supervisor.PostAsJsonAsync(Drawers, confirm with { RequestId = Guid.NewGuid() }),
            HttpStatusCode.Conflict, "Finance.NoOutstandingPayments");
        await ProblemAsync(await supervisor.PostAsJsonAsync(Drawers, confirm with { ExpectedTotalAmount = 500 }),
            HttpStatusCode.Conflict, "Finance.RequestConflict");
        (await db.Set<User>().FindAsync(seed.Supervisor))!.UpdateName("Renamed");
        (await db.Set<ParkingMemberships>().FindAsync(original.MembershipId))!.UpdateName("Revised");
        await db.SaveChangesAsync();
        await fixture.RestartAsync();
        using var refreshed = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(body, await refreshed.GetStringAsync($"{Drawers}/{receipt.GateSettlementId}"));
        Assert.Equal(body, await refreshed.GetStringAsync($"{Drawers}/by-request/{confirm.RequestId}"));
        Assert.Equal(body, await (await refreshed.PostAsJsonAsync(Drawers, confirm)).Content.ReadAsStringAsync());
        Assert.Equal(1, (await refreshed.GetFromJsonAsync<GateSettlementPage>(Drawers))!.TotalItems);
        Assert.Single(await db.Set<GateSettlement>().ToListAsync());
        Assert.Equal(51207, (await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlRawAsync("UPDATE GateSettlements SET TotalAmount=1"))).Number);
    }

    [SqlFact]
    public async Task DrawerRollsBackBothLedgersAndSerializesSupervisorsAndLegacyWriters()
    {
        await using var fixture = await Fixture.StartAsync(brokerPort: 1);
        var seed = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var other = Fixture.NewUser("another-supervisor", SystemRoles.SupervisorRoleId);
        db.Add(other);
        await db.SaveChangesAsync();
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        using var first = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        using var second = await fixture.CreateHttpClientAsync(seed.EntryGate, other.Id);
        var purchase = await CheckedBody<MembershipReceipt>(await cashier.PostAsync(Members + "/Add", Form(Register(plan.Id))));
        Assert.Equal(seed.EntryGate, Assert.Single(fixture.Notifications.InvalidatedBalances));
        var confirm = ConfirmDrawer(await PreviewDrawer(first));
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE MembershipTransactions ADD CONSTRAINT CK_Fault CHECK (SettlementId IS NULL)");
        Assert.False((await first.PostAsJsonAsync(Drawers, confirm)).IsSuccessStatusCode);
        Assert.Single(fixture.Notifications.InvalidatedBalances);
        Assert.False(await db.Set<GateSettlement>().AnyAsync());
        Assert.False(await db.Set<TicketCollectionTransaction>().AnyAsync());
        Assert.False(await db.Set<MembershipSettlement>().AnyAsync());
        Assert.False(await db.Set<Ticket>().AnyAsync(x => x.IsCollected));
        Assert.Equal(520m, (await PreviewDrawer(first)).TotalOutstandingAmount);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE MembershipTransactions DROP CONSTRAINT CK_Fault");
        var race = await Task.WhenAll(first.PostAsJsonAsync(Drawers, confirm),
            second.PostAsJsonAsync(Drawers, confirm with { RequestId = Guid.NewGuid() }));
        var receipt = await CheckedBody<GateSettlementReceipt>(Assert.Single(race, x => x.IsSuccessStatusCode));
        Assert.Single(race, x => x.StatusCode == HttpStatusCode.Conflict);
        var loser = receipt.SupervisorUserId == seed.Supervisor ? second : first;
        Assert.Equal(HttpStatusCode.NotFound, (await loser.GetAsync($"{Drawers}/{receipt.GateSettlementId}")).StatusCode);
        var payment = await CheckedBody<MembershipReceipt>(await cashier.PostAsJsonAsync(
            $"{Members}/{purchase.MembershipId}/Renew", Renew(purchase).Request));
        var next = await PreviewDrawer(first);
        Assert.Equal((500m, 1), (next.TotalOutstandingAmount, next.RenewalCount));
        var legacy = new ConfirmMembershipSettlement(Guid.NewGuid(), seed.EntryCashier, [payment.TransactionId!.Value], 500);
        var mixed = await Task.WhenAll(first.PostAsJsonAsync(Drawers, ConfirmDrawer(next)), second.PostAsJsonAsync(Settlements, legacy));
        Assert.Single(mixed, x => x.IsSuccessStatusCode);
        Assert.Single(mixed, x => x.StatusCode == HttpStatusCode.Conflict);
        var ticket = await fixture.CreateTicketAsync(seed, 10, true);
        var parking = new ConfirmParkingSettlement(Guid.NewGuid(), seed.EntryCashier, [new("Base", ticket.Id)], 10);
        var parkingRace = await Task.WhenAll(first.PostAsJsonAsync(Drawers, ConfirmDrawer(await PreviewDrawer(first))),
            second.PostAsJsonAsync("/api/Finance/settlements", parking));
        Assert.Single(parkingRace, x => x.IsSuccessStatusCode);
        Assert.Single(parkingRace, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(0m, (await PreviewDrawer(first)).TotalOutstandingAmount);
        Assert.Equal(1000m, await db.Set<MembershipSettlement>().SumAsync(x => x.TotalAmount));
        Assert.Equal(30m, await db.Set<TicketCollectionTransaction>().SumAsync(x => x.TotalAmountCollected));
    }

    [SqlFact]
    public async Task MembershipCashierScopeCardlessEntryExitAndSafeProfileUpdates()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120,
            entranceSettings: SoftwareExitSettings());
        var seed = await fixture.SeedAsync(true);
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        using var login = await fixture.CreateHttpClientAsync(null, seed.EntryCashier);
        using var exit = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        using var wrong = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.EntryCashier);
        using var anonymous = fixture.AnonymousClient();
        using var cashier = await WithGateAsync(login, seed.EntryGate);
        var purchase = Register(plan.Id) with { CardNumber = null };
        foreach (var forbidden in new[] { login, exit, wrong })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.PostAsync(Members + "/Add", Form(purchase))).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await forbidden.GetAsync(Members + "/GetAll")).StatusCode);
        }
        foreach (var route in new[] { "GetAll", "GetActiveMembership", "GetInactiveMembership",
            "GetMembershipExpireNextSevenDays", "GetCardSummary?cardNumber=123" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"{Members}/{route}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(Members + "/transactions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync(Drawers + "/preview", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync(Drawers,
            new ConfirmGateSettlement(Guid.NewGuid(), 1, new string('A', 64)))).StatusCode);
        Assert.True((await cashier.GetAsync(Members + "/GetAll")).IsSuccessStatusCode);
        var role = await db.Set<RolePermission>().Where(x => x.RoleId == SystemRoles.EntranceCashierRoleId)
            .Select(x => x.Permission.NameEn).ToListAsync();
        Assert.Empty(role.Intersect(["Create", "Read", "Update", "Delete", "ViewMembershipFinance", "SettleMemberships", "CollectTickets"]));
        var created = await CheckedBody<MembershipReceipt>(await cashier.PostAsync(Members + "/Add", Form(purchase)));
        Assert.Equal(created, await CheckedBody<MembershipReceipt>(await cashier.PostAsync(Members + "/Add",
            Form(purchase with { CardNumber = "  " }))));
        var fee = await db.Set<MembershipTransaction>().SingleAsync();
        Assert.Equal((seed.EntryGate, seed.EntryCashier, 500m, created.TransactionId),
            (fee.GateId, fee.ReceivedByUserId, fee.Amount, (Guid?)fee.Id));
        Assert.Single((await cashier.GetFromJsonAsync<HistoryReport>($"{Members}/{created.MembershipId}/History"))!.Data);
        var original = await db.Set<ParkingMemberships>().AsNoTracking().SingleAsync();
        Assert.Null(original.CardNumber);
        var entry = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), IsSubscriber = true, VehicleNumber = "C AR1" };
        var pending = Success(await fixture.SendAsync(entry, seed.EntryGate, seed.EntryCashier, "EntranceCashier"));
        var assign = purchase with { CardNumber = "  000aB  " };
        await ProblemAsync(await cashier.PutAsync(Members, Form(assign, original.Id)),
            HttpStatusCode.Conflict, "Membership.IdentityInUse");
        var issued = await AcknowledgeEntryInDatabaseAsync(fixture, seed, pending);
        var ticket = await db.Set<Ticket>().AsNoTracking().SingleAsync(x => x.Id == issued.TicketId);
        Assert.True(ticket.IsSubscriber);
        Assert.Null(ticket.CardNumber);
        Assert.Equal(0m, ticket.Price);
        await ProblemAsync(await cashier.PutAsync(Members, Form(purchase with { VehicleNumber = "REPLACED" }, original.Id)),
            HttpStatusCode.Conflict, "Membership.IdentityInUse");
        var duplicate = await fixture.SendAsync(entry with { ClientRequestId = Guid.NewGuid() },
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        Assert.Contains(duplicate.Errors, e => e.Code == "Subscriber.AlreadyInsidePark");
        var match = Success(await fixture.SendAsync(new ValidateExitByVehicleNumberQuery("car1"), seed.ExitGate, seed.ExitCashier, "ExitCashier"));
        Assert.Equal(ticket.Id, match.TicketId);
        (await fixture.SendAsync(new ExitTicketCommand { TicketId = ticket.Id, RequestId = Guid.NewGuid() },
            seed.ExitGate, seed.ExitCashier, "ExitCashier")).ThrowIfFailed();
        foreach (var edit in new[] { assign, purchase, purchase with { CardNumber = " " } })
            Assert.Equal(HttpStatusCode.NoContent, (await cashier.PutAsync(Members, Form(edit, original.Id))).StatusCode);
        var updated = await db.Set<ParkingMemberships>().AsNoTracking().SingleAsync();
        Assert.Equal((original.Id, original.CreatedAt, original.EndDate, "000aB"),
            (updated.Id, updated.CreatedAt, updated.EndDate, updated.CardNumber));
        Assert.True((await cashier.GetFromJsonAsync<JsonElement>(Members + "/check-by-card-number?cardNumber=000AB")).GetProperty("isMember").GetBoolean());
        Assert.Equal("000aB", (await cashier.GetFromJsonAsync<JsonElement>(Members + "/GetCardSummary?cardNumber=000ab"))
            .GetProperty("cardNumber").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await cashier.PutAsync(Members,
            Form(purchase with { CardNumber = "000002" }, original.Id))).StatusCode);
        Assert.Null((await db.Set<TicketArchive>().SingleAsync(x => x.Id == ticket.Id)).CardNumber);
        Assert.Single(await db.Set<MembershipTransaction>().ToListAsync());
        Assert.Single(await db.Set<MembershipHistory>().ToListAsync());
        Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync(Members + "/GetAll?searchText=000002")).StatusCode);
        var grant = await db.Set<RolePermission>().SingleAsync(x => x.RoleId == SystemRoles.EntranceCashierRoleId &&
            x.Permission.NameEn == "UpdateMemberships");
        db.Remove(grant);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PutAsync(Members, Form(assign, original.Id))).StatusCode);
        (await cashier.PostAsJsonAsync(LogoutPath, new { })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(Members + "/GetAll")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync(Members + "/Add", Form(purchase))).StatusCode);
    }

    [SqlFact]
    public async Task MembershipUniqueCardsConcurrentAndNullableWithDatabaseEnforcement()
    {
        await using var fixture = await Fixture.StartAsync(brokerPort: 1);
        var seed = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        using var office = await fixture.CreateHttpClientAsync(null, admin.Id);
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        var a = Register(plan.Id, 1) with { CardNumber = " 000Abc " };
        var b = Register(plan.Id, 2) with { CardNumber = "000aBC" };
        var race = await Task.WhenAll(office.PostAsync(Members + "/Add", Form(a)), cashier.PostAsync(Members + "/Add", Form(b)));
        Assert.Single(race, x => x.IsSuccessStatusCode);
        await ProblemAsync(Assert.Single(race, x => !x.IsSuccessStatusCode), HttpStatusCode.Conflict, "Membership.CardNumberAlreadyExists");
        foreach (var (number, card) in new (int, string?)[] { (3, null), (4, ""), (5, "  ") })
            await CheckedBody<MembershipReceipt>(await office.PostAsync(Members + "/Add", Form(Register(plan.Id, number) with { CardNumber = card })));
        Assert.Equal(3, await db.Set<ParkingMemberships>().CountAsync(x => x.CardNumber == null));
        var cardless = await db.Set<ParkingMemberships>().FirstAsync(x => x.Phone == "01000000003");
        await ProblemAsync(await cashier.PutAsync(Members, Form(Register(plan.Id, 3) with { CardNumber = "000ABC" }, cardless.Id)),
            HttpStatusCode.Conflict, "Membership.CardNumberAlreadyExists");
        Assert.Equal(2601, (await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE ParkingMemberships SET CardNumber=N'000abc' WHERE Id={cardless.Id}"))).Number);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await office.PostAsync(Members + "/Add",
            Form(Register(plan.Id, 6) with { CardNumber = new string('0', 101) }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await office.GetAsync(Members + "/membership-exists?searchValue=%20")).StatusCode);
        Assert.Equal(4, await db.Set<MembershipTransaction>().CountAsync());
    }

    [SqlFact]
    public async Task DrawerSnapshotBindsResponsibilityReviewAndCutoverWhileOfficeRemainsAvailable()
    {
        await using var fixture = await Fixture.StartAsync(brokerPort: 1,
            entranceSettings: new() { ["Finance:WholeDrawerOnly"] = "true" });
        var seed = await fixture.SeedAsync();
        var other = await AnotherEntranceAsync(fixture);
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        using var gate = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        var old = await PreviewDrawer(gate);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Tickets SET BasePaymentCashierId={other.Cashier} WHERE Id={seed.TicketId}");
        var current = await PreviewDrawer(gate);
        Assert.Equal(old.TotalOutstandingAmount, current.TotalOutstandingAmount);
        Assert.NotEqual(old.SnapshotToken, current.SnapshotToken);
        await ProblemAsync(await gate.PostAsJsonAsync(Drawers, ConfirmDrawer(old)), HttpStatusCode.Conflict, "Finance.DrawerSnapshotChanged");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Tickets SET BasePaymentCashierId=NULL WHERE Id={seed.TicketId}");
        var review = await PreviewDrawer(gate);
        Assert.Equal((false, 1, 20m, 0m), (review.CanSettle, review.ReviewCount, review.ReviewAmount, review.SettlementEligibleAmount));
        await ProblemAsync(await gate.PostAsJsonAsync(Drawers, ConfirmDrawer(review)), HttpStatusCode.Conflict, "Finance.DrawerRequiresReview");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Tickets SET BasePaymentCashierId={other.Cashier} WHERE Id={seed.TicketId}");
        await ProblemAsync(await gate.PostAsJsonAsync("/api/Finance/settlements",
            new ConfirmParkingSettlement(Guid.NewGuid(), other.Cashier, [new("Base", seed.TicketId)], 20)),
            HttpStatusCode.Conflict, "Finance.WholeDrawerRequired");
        Assert.Equal(20m, (await CheckedBody<GateSettlementReceipt>(await gate.PostAsJsonAsync(Drawers, ConfirmDrawer(current)))).BaseAmount);
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        var fee = await CheckedBody<MembershipReceipt>(await cashier.PostAsync(Members + "/Add", Form(Register(plan.Id))));
        await ProblemAsync(await gate.PostAsJsonAsync(Settlements, new ConfirmMembershipSettlement(Guid.NewGuid(), seed.EntryCashier,
            [fee.TransactionId!.Value], 500)), HttpStatusCode.Conflict, "Finance.WholeDrawerRequired");
        var next = ConfirmDrawer(await PreviewDrawer(gate));
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            var key = $"NPark:Finance:settle:{seed.EntryGate:N}";
            await db.Database.ExecuteSqlInterpolatedAsync($"EXEC sys.sp_getapplock @Resource={key}, @LockMode='Exclusive', @LockOwner='Transaction'");
            await ProblemAsync(await gate.PostAsJsonAsync(Drawers, next), HttpStatusCode.Conflict, "Finance.SettlementConcurrencyConflict");
            await tx.RollbackAsync();
        }
        Assert.Equal(500m, (await CheckedBody<GateSettlementReceipt>(await gate.PostAsJsonAsync(Drawers, next))).MembershipAmount);
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        using var office = await fixture.CreateHttpClientAsync(null, admin.Id);
        using var supervisor = await fixture.CreateHttpClientAsync(null, seed.Supervisor);
        var unassigned = await CheckedBody<MembershipReceipt>(await office.PostAsync(Members + "/Add", Form(Register(plan.Id, 2))));
        await CheckedBody<SettlementResult>(await supervisor.PostAsJsonAsync(Settlements, new ConfirmMembershipSettlement(
            Guid.NewGuid(), admin.Id, [unassigned.TransactionId!.Value], 500)));
        Assert.Equal(HttpStatusCode.Forbidden, (await supervisor.PostAsJsonAsync(Drawers + "/preview", new { })).StatusCode);
    }

    [SqlFact]
    public async Task DrawerUpgradeBlocksUnsafeDataAndPreservesLegacyOfficeReceipt()
    {
        const string baseline = "20261216192346_ExitCaptureReceipts";
        await using var fixture = await Fixture.StartAsync(brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        using var office = await fixture.CreateHttpClientAsync(null, admin.Id);
        using var supervisor = await fixture.CreateHttpClientAsync(null, seed.Supervisor);
        var created = await CheckedBody<MembershipReceipt>(await office.PostAsync(Members + "/Add",
            Form(Register(plan.Id) with { CardNumber = "000a" })));
        var second = await CheckedBody<MembershipReceipt>(await office.PostAsync(Members + "/Add", Form(Register(plan.Id, 2))));
        var saved = await CheckedBody<SettlementResult>(await supervisor.PostAsJsonAsync(Settlements,
            new ConfirmMembershipSettlement(Guid.NewGuid(), admin.Id, [created.TransactionId!.Value], 500)));
        await db.Database.MigrateAsync(baseline);
        foreach (var (card, error) in new[] { ("000A", 51206), (" 000a ", 51205), ("\t ", 51205), (new string('X', 101), 51205) })
        {
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingMemberships SET CardNumber={card} WHERE Id={second.MembershipId}");
            Assert.Equal(error, (await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync())).Number);
            Assert.Equal(baseline, (await db.Database.GetAppliedMigrationsAsync()).Last());
            Assert.Equal(card, await db.Database.SqlQuery<string>(
                $"SELECT CardNumber AS [Value] FROM ParkingMemberships WHERE Id={second.MembershipId}").SingleAsync());
        }
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingMemberships SET CardNumber='CARD2' WHERE Id={second.MembershipId}");
        await db.Database.MigrateAsync();
        var receipt = (await supervisor.GetFromJsonAsync<SettlementResult>($"{Settlements}/{saved.SettlementId}"))!;
        Assert.Null(receipt.GateSettlementId);
        Assert.Equal(saved.TotalAmount, receipt.TotalAmount);
        Assert.Equal(created.TransactionId, Assert.Single(receipt.Transactions).TransactionId);
        Assert.Equal("000a", (await db.Set<ParkingMemberships>().SingleAsync(x => x.Id == created.MembershipId)).CardNumber);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingMemberships SET CardNumber=NULL WHERE Id={second.MembershipId}");
        Assert.Equal(51208, (await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync(baseline))).Number);
    }

    [SqlFact]
    public async Task DrawerExitIncludesConfirmedSanctionsAndBaseOnlyAtPaymentGate()
    {
        await using var fixture = await Fixture.StartAsync(brokerPort: 1);
        var seed = await fixture.SeedAsync();
        await using var db = fixture.OpenDb();
        var ticket = Ticket.Create(fixture.Clock.LocalNow, 30, seed.EntryGate, seed.EntryCashier,
            fixture.Clock.BusinessDate, PriceType.Exit);
        ticket.ConfirmEntry(fixture.Clock.UtcNow);
        ticket.SetPrice(30);
        ticket.ConfirmBasePayment(seed.ExitCashier, seed.ExitGate, fixture.Clock.UtcNow);
        db.Add(ticket);
        var sanction = await db.Set<Sanction>().SingleAsync(x => x.Id == seed.OrdinaryId);
        db.Add(TicketExceedTransaction.Create(ticket, 0, 25, seed.ExitGate, seed.ExitCashier, [sanction],
            fixture.Clock.UtcNow, fixture.Clock.LocalNow, "exit-drawer", SanctionClassification.Ordinary, null, null, "[]"));
        await db.SaveChangesAsync();
        using var exit = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.Supervisor);
        using var entry = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        var preview = await PreviewDrawer(exit);
        Assert.Equal((30m, 25m, 0m, 2), (preview.BaseAmount, preview.SanctionAmount, preview.MembershipAmount, preview.TotalPaymentCount));
        var receipt = await CheckedBody<GateSettlementReceipt>(await exit.PostAsJsonAsync(Drawers, ConfirmDrawer(preview)));
        Assert.Equal((55m, 1, 1), (receipt.TotalAmount, receipt.BaseCount, receipt.SanctionCount));
        Assert.Equal(0m, (await PreviewDrawer(exit)).TotalOutstandingAmount);
        var grant = await db.Set<RolePermission>().SingleAsync(x => x.RoleId == SystemRoles.SupervisorRoleId &&
            x.Permission.NameEn == "SettleMemberships");
        db.Remove(grant);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await exit.PostAsJsonAsync(Drawers + "/preview", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await exit.GetAsync($"{Drawers}/{receipt.GateSettlementId}")).StatusCode);
        Assert.Equal(20m, (await ReadBalanceAsync(entry)).TotalOutstandingAmount);
    }

    [SqlFact]
    public async Task MembershipPreUpgradeFingerprintStillReplaysWithoutRepricingOrChangingActor()
    {
        await using var fixture = await Fixture.StartAsync(brokerPort: 1);
        var seed = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        var request = Register(plan.Id) with { CardNumber = " 00017 " };
        // Legacy fingerprints used the exact multipart string. The profile may since have been edited.
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Action = "Creation", admin.Id, GateId = seed.EntryGate, membershipId = (Guid?)null, request.PricingSchemeId,
            Amount = "500", request.ExpectedDurationType, request.ExpectedDurationValue, request.PaymentConfirmed,
            ExpectedEndDate = (DateTime?)null, request.Name, request.Phone, request.NationalId, request.CardNumber,
            request.VehicleNumber, Files = Array.Empty<object>()
        })));
        var start = fixture.Clock.LocalNow.AddDays(-1);
        var savedPlan = (await db.Set<PricingScheme>().FindAsync(plan.Id))!;
        var member = ParkingMemberships.Create(request.Name, request.Phone, request.NationalId, request.VehicleNumber,
            "00018", savedPlan, start, start.AddDays(30));
        var history = MembershipHistory.Record(member, request.RequestId, fingerprint, admin.Id, admin.Name,
            seed.EntryGate, fixture.Clock.UtcNow.AddDays(-1), start);
        db.AddRange(member, history);
        await db.SaveChangesAsync();
        using var client = await fixture.CreateHttpClientAsync(seed.EntryGate, admin.Id);
        using var other = await fixture.CreateHttpClientAsync(null, admin.Id);
        var replay = await CheckedBody<MembershipReceipt>(await client.PostAsync(Members + "/Add", Form(request)));
        Assert.Equal(history.Payment!.Id, replay.TransactionId);
        await ProblemAsync(await other.PostAsync(Members + "/Add", Form(request)),
            HttpStatusCode.Conflict, "Membership.RequestIdConflict");
        Assert.Equal("00018", (await db.Set<ParkingMemberships>().AsNoTracking().SingleAsync()).CardNumber);
        Assert.Single(await db.Set<MembershipTransaction>().ToListAsync());
    }

    [SqlFact]
    public async Task DrawerArchivalRaceRetainsOneBaseAndOneReceipt()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, entranceSettings: SoftwareExitSettings());
        var seed = await fixture.SeedAsync(true);
        using var gate = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        using var exit = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        var confirm = ConfirmDrawer(await PreviewDrawer(gate));
        var archive = new ExitTicketCommand { TicketId = seed.TicketId, RequestId = Guid.NewGuid() };
        const string route = "/api/Ticket/ExitTicket";
        var race = await Task.WhenAll(gate.PostAsJsonAsync(Drawers, confirm), exit.PostAsJsonAsync(route, archive));
        // A serializable victim can retry its identical operation after the other transaction commits.
        if (!race[0].IsSuccessStatusCode)
        {
            Assert.Equal(HttpStatusCode.Conflict, race[0].StatusCode);
            (await gate.PostAsJsonAsync(Drawers, confirm)).EnsureSuccessStatusCode();
        }
        if (!race[1].IsSuccessStatusCode)
        {
            Assert.Equal(HttpStatusCode.Conflict, race[1].StatusCode);
            (await exit.PostAsJsonAsync(route, archive)).EnsureSuccessStatusCode();
        }
        await using var db = fixture.OpenDb();
        Assert.False(await db.Set<Ticket>().AnyAsync());
        var archived = await db.Set<TicketArchive>().SingleAsync();
        Assert.True(archived.IsCollected);
        Assert.Equal(20m, (await db.Set<GateSettlement>().SingleAsync()).TotalAmount);
        Assert.Equal(archived.Id, (await db.Set<TicketCollectionTransactionTicket>().SingleAsync()).SourceRecordId);
        Assert.Equal(0m, (await ReadBalanceAsync(gate)).TotalOutstandingAmount);
    }
}
