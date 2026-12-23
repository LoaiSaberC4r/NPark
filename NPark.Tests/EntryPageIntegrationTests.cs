using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingBlock.Infrastracture.Service;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.Finance;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.ExitTicket;
using NPark.Application.Services;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const string SelectPath = "/api/auth/CheckGate";
    private const string LogoutPath = "/api/auth/Logout";
    private const string BalancePath = "/api/Finance/gate-outstanding-balance";

    private static async Task<(Guid Gate, Guid Cashier)> AnotherEntranceAsync(Fixture fixture)
    {
        await using var db = fixture.OpenDb();
        var other = Fixture.NewUser("second-entry", SystemRoles.EntranceCashierRoleId);
        var gate = ParkingGate.Create(3, GateType.Entrance, (await db.Set<ParkingSystemConfiguration>().SingleAsync()).Id,
            controlIp: "54322");
        db.AddRange(other, gate);
        await db.SaveChangesAsync();
        return (gate.Id, other.Id);
    }

    private static async Task<HttpClient> WithGateAsync(HttpClient login, Guid gate)
    {
        using var selected = await login.PostAsJsonAsync(SelectPath, new { gateId = gate });
        Assert.True(selected.IsSuccessStatusCode, await selected.Content.ReadAsStringAsync());
        return await WithTokenAsync(login, selected);
    }

    private static async Task<HttpClient> WithTokenAsync(HttpClient login, HttpResponseMessage response)
    {
        var dto = await response.Content.ReadFromJsonAsync<UserTokenDto>();
        return new HttpClient { BaseAddress = login.BaseAddress,
            DefaultRequestHeaders = { Authorization = new AuthenticationHeaderValue("Bearer", dto!.Token) } };
    }

    private static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(status == response.StatusCode, body);
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement.Clone();
        Assert.Equal((int)status, root.GetProperty("status").GetInt32());
        Assert.Equal(code, root.GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.True(root.TryGetProperty("traceId", out _));
        return root;
    }

    [SqlFact]
    public async Task EntryPageGateGrantsSurviveReplayAndRejectStaleLogoutAndUnauthorizedDisclosure()
    {
        await using var fixture = await Fixture.StartAsync(brokerPort: 1);
        var seed = await fixture.SeedAsync();
        var second = await AnotherEntranceAsync(fixture);
        using var login = await fixture.CreateHttpClientAsync(null, seed.EntryCashier);
        using var old = await WithGateAsync(login, seed.EntryGate);
        await using var db = fixture.OpenDb();
        Task<ParkingGate> ReadAsync() => db.Set<ParkingGate>().AsNoTracking().SingleAsync(x => x.Id == seed.EntryGate);
        var gate = await ReadAsync();
        using var replay = await WithGateAsync(login, gate.Id);
        Assert.Equal((gate.OccupiedTime, gate.OccupancyId), ((await ReadAsync()).OccupiedTime, (await ReadAsync()).OccupancyId));
        var conflict = await ProblemAsync(await old.PostAsJsonAsync(SelectPath, new { gateId = second.Gate }),
            HttpStatusCode.Conflict, "Gate.UserAlreadyOccupiesAnotherGate");
        Assert.Equal(gate.Id, conflict.GetProperty("gateId").GetGuid());
        Assert.Equal(1, conflict.GetProperty("gateNumber").GetInt32());

        using var other = await fixture.CreateHttpClientAsync(null, second.Cashier);
        var gateBody = new { gateId = gate.Id };
        var occupied = await ProblemAsync(await other.PostAsJsonAsync(SelectPath, gateBody), HttpStatusCode.Conflict, "Gate.Occupied");
        var owner = occupied.GetProperty("occupiedBy");
        Assert.Equal(2, owner.EnumerateObject().Count());
        Assert.Equal(seed.EntryCashier, owner.GetProperty("userId").GetGuid());
        Assert.Equal("test-entry", owner.GetProperty("displayName").GetString());
        Assert.Equal(DateTimeKind.Utc, occupied.GetProperty("occupiedSinceUtc").GetDateTime().Kind);
        using var anonymous = new HttpClient { BaseAddress = login.BaseAddress };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(SelectPath, gateBody)).StatusCode);
        using var wrongRole = await fixture.CreateHttpClientAsync(null, seed.ExitCashier);
        var forbidden = await ProblemAsync(await wrongRole.PostAsJsonAsync(SelectPath, gateBody), HttpStatusCode.Forbidden, "Gate.RoleMismatch");
        Assert.False(forbidden.TryGetProperty("occupiedBy", out _));
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingGate SET IsAssigned=1, AssignedTo={seed.EntryCashier} WHERE Id={gate.Id}");
        var assigned = await ProblemAsync(await other.PostAsJsonAsync(SelectPath, gateBody), HttpStatusCode.Conflict, "Gate.Assigned");
        Assert.False(assigned.TryGetProperty("occupiedBy", out _));

        using var freshLogin = await fixture.CreateHttpClientAsync(null, seed.EntryCashier);
        using var current = await WithGateAsync(freshLogin, seed.EntryGate);
        Assert.Equal(HttpStatusCode.NoContent, (await old.PostAsJsonAsync(LogoutPath, new { })).StatusCode);
        Assert.Equal(gate.OccupiedTime, (await ReadAsync()).OccupiedTime);
        Assert.NotEqual(gate.OccupancyId, (await ReadAsync()).OccupancyId);
        var password = Guid.NewGuid().ToString();
        var cashier = await db.Set<User>().SingleAsync(x => x.Id == second.Cashier);
        cashier.UpdatePasswordHash(new PasswordService().Hash(password));
        var supervisor = await db.Set<User>().SingleAsync(x => x.Id == seed.Supervisor);
        supervisor.UpdatePasswordHash(new PasswordService().Hash(password));
        await db.SaveChangesAsync();
        using var invalid = await anonymous.PostAsJsonAsync("/api/auth/SuperVisorLogin",
            new { userName = cashier.Username, password, gateNumber = 1, gateType = GateType.Entrance });
        Assert.Equal(HttpStatusCode.Forbidden, invalid.StatusCode);
        using var auth = await anonymous.PostAsJsonAsync("/api/auth/SuperVisorLogin",
            new { userName = supervisor.Username, password, gateNumber = 1, gateType = GateType.Entrance });
        auth.EnsureSuccessStatusCode();
        using var temporary = await WithTokenAsync(login, auth);
        Assert.Equal(20m, (await ReadBalanceAsync(temporary)).TotalOutstandingAmount);
        Assert.Equal(HttpStatusCode.NoContent, (await temporary.PostAsJsonAsync(LogoutPath, new { })).StatusCode);
        Assert.Equal(seed.EntryCashier, (await ReadAsync()).OccupiedBy);
        Assert.Equal(HttpStatusCode.NoContent, (await current.PostAsJsonAsync(LogoutPath, new { })).StatusCode);
        Assert.False((await ReadAsync()).IsOccupied);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingGate SET IsAssigned=0, AssignedTo=NULL WHERE Id={gate.Id}");
        using var next = await WithGateAsync(other, seed.EntryGate);
        Assert.Equal(HttpStatusCode.NoContent, (await current.PostAsJsonAsync(LogoutPath, new { })).StatusCode);
        Assert.Equal(second.Cashier, (await ReadAsync()).OccupiedBy);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingGate SET OccupiedBy=NEWID(), OccupiedTime=NULL WHERE Id={gate.Id}");
        var missing = await ProblemAsync(await login.PostAsJsonAsync(SelectPath, gateBody), HttpStatusCode.Conflict, "Gate.Occupied");
        Assert.Equal(JsonValueKind.Null, missing.GetProperty("occupiedBy").ValueKind);
        Assert.Equal(JsonValueKind.Null, missing.GetProperty("occupiedSinceUtc").ValueKind);
        cashier.SetRole(SystemRoles.ExitCashierRoleId);
        await db.SaveChangesAsync();
        await ProblemAsync(await other.PostAsJsonAsync(SelectPath, new { gateId = second.Gate }),
            HttpStatusCode.Forbidden, "Gate.RoleMismatch");
        using var exit = await WithGateAsync(wrongRole, seed.ExitGate);
        (await exit.PostAsJsonAsync(LogoutPath, new { })).EnsureSuccessStatusCode();
        Assert.False((await db.Set<ParkingGate>().AsNoTracking().SingleAsync(x => x.Id == seed.ExitGate)).IsOccupied);
    }

    [SqlFact]
    public async Task EntryPageConcurrentGateSelectionAndMigrationFailClosedWithoutChangingHistory()
    {
        await using var fixture = await Fixture.StartAsync(brokerPort: 1, recoveryIntervalSeconds: 120);
        var seed = await fixture.SeedAsync();
        var second = await AnotherEntranceAsync(fixture);
        using var first = await fixture.CreateHttpClientAsync(null, seed.EntryCashier);
        using var other = await fixture.CreateHttpClientAsync(null, second.Cashier);
        var race = await Task.WhenAll(new[] { seed.EntryGate, second.Gate }
            .Select(gateId => first.PostAsJsonAsync(SelectPath, new { gateId })));
        using var winner = await WithTokenAsync(first, Assert.Single(race, r => r.IsSuccessStatusCode));
        await ProblemAsync(Assert.Single(race, r => !r.IsSuccessStatusCode), HttpStatusCode.Conflict, "Gate.UserAlreadyOccupiesAnotherGate");
        await using var db = fixture.OpenDb();
        var occupied = await db.Set<ParkingGate>().AsNoTracking().SingleAsync(x => x.IsOccupied == true);
        Assert.Equal(seed.EntryCashier, occupied.OccupiedBy);
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE ParkingGate SET IsOccupied=1,OccupiedBy={seed.EntryCashier} WHERE Id={seed.ExitGate}"));
        Assert.Equal(2601, duplicate.Number);
        (await winner.PostAsJsonAsync(LogoutPath, new { })).EnsureSuccessStatusCode();
        var same = await Task.WhenAll(new[] { first, other }.Select(c => c.PostAsJsonAsync(SelectPath, new { gateId = seed.EntryGate })));
        Assert.Single(same, r => r.IsSuccessStatusCode);
        await ProblemAsync(Assert.Single(same, r => !r.IsSuccessStatusCode), HttpStatusCode.Conflict, "Gate.Occupied");

        await db.Database.MigrateAsync("20261216111533_AddPricingSchemeHierarchy");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingGate SET IsOccupied=1, OccupiedBy={seed.EntryCashier} WHERE GateType=1");
        var blocked = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
        Assert.Equal(51110, blocked.Number);
        Assert.Equal(2, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM ParkingGate WHERE IsOccupied=1").SingleAsync());
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingGate SET OccupiedBy=NULL WHERE Id={second.Gate}");
        Assert.Equal(51111, (await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync())).Number);
    }

    private static async Task<GateOutstandingBalance> ReadBalanceAsync(HttpClient client, string query = "")
    {
        using var response = await client.GetAsync(BalancePath + query);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<GateOutstandingBalance>())!;
    }

    [SqlFact]
    public async Task EntryPageOutstandingReconcilesHistoryLegacyReviewAndPartialConcurrentSettlement()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 90);
        var seed = await fixture.SeedAsync();
        var second = await AnotherEntranceAsync(fixture);
        using var login = await fixture.CreateHttpClientAsync(null, seed.EntryCashier);
        using var cashier = await WithGateAsync(login, seed.EntryGate);
        using var supervisor = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        using var exit = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier, select: false);
        Assert.Equal(HttpStatusCode.Forbidden, (await exit.GetAsync(BalancePath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await login.GetAsync(BalancePath)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(BalancePath + "?gateId=" + second.Gate)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/Finance/payments/explorer?settlementStatus=Unsettled")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cashier.GetAsync(BalancePath + "?pageSize=101")).StatusCode);
        await using var db = fixture.OpenDb();
        var archived = Ticket.Create(seed.StartDate, 12.75m, seed.EntryGate, second.Cashier, fixture.Clock.BusinessDate, PriceType.Enter);
        archived.SetVehicleNumber("OLD");
        archived.ConfirmBasePayment(second.Cashier, seed.EntryGate, fixture.Clock.UtcNow.AddDays(-1));
        archived.CompleteExit(seed.ExitGate, fixture.Clock.LocalNow);
        db.Add(TicketArchive.CreateFromTicket(archived, Guid.NewGuid()));
        db.Add(Ticket.Create(seed.StartDate, 50, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter));
        await db.SaveChangesAsync();
        await fixture.CreateTicketAsync(seed, 0, true);
        var legacy = await fixture.CreateTicketAsync(seed, 7, true);
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE Tickets SET BasePaymentCashierId=NULL WHERE Id={legacy.Id}");
        var result = await ReadBalanceAsync(cashier, "?pageSize=1");
        Assert.Equal((39.75m, 32.75m, 7m, 3), (result.TotalOutstandingAmount, result.SettlementEligibleAmount, result.ReviewAmount, result.TotalPaymentCount));
        Assert.Equal(3, result.Employees.Count);
        Assert.Equal(39.75m, result.Employees.Sum(e => e.OutstandingAmount));
        var unknown = Assert.Single(result.Transactions.Data);
        Assert.True(unknown.Ambiguous);
        Assert.Null(unknown.EmployeeUserId);
        Assert.False(unknown.SettlementEligible);
        var filtered = await ReadBalanceAsync(supervisor, "?employeeUserId=" + second.Cashier);
        Assert.Equal((39.75m, 12.75m, 1), (filtered.TotalOutstandingAmount, filtered.Transactions.FilteredOutstandingAmount, filtered.Transactions.TotalItems));
        var line = Assert.Single(filtered.Transactions.Data);
        Assert.Equal(("Archive", "OLD", "second-entry", archived.Id), (line.Source, line.VehicleNumber, line.EmployeeName, line.SourceRecordId));
        Assert.Equal(fixture.Clock.BusinessDate.AddDays(-1), line.BusinessDate);
        var batch = new ConfirmParkingSettlement(Guid.NewGuid(), second.Cashier, [new("Base", archived.Id)], 12.75m);
        const string settlements = "/api/Finance/settlements";
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync(settlements + "/preview", batch)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync(settlements, batch)).StatusCode);
        var concurrent = ReadBalanceAsync(cashier);
        var settle = supervisor.PostAsJsonAsync(settlements, batch);
        await Task.WhenAll(concurrent, settle);
        (await settle).EnsureSuccessStatusCode();
        var snapshot = await concurrent;
        Assert.Contains(snapshot.TotalOutstandingAmount, new[] { 39.75m, 27m });
        Assert.Equal(snapshot.TotalOutstandingAmount, snapshot.Transactions.Data.Sum(x => x.Amount));
        var after = await ReadBalanceAsync(cashier);
        Assert.Equal((27m, 20m, 7m), (after.TotalOutstandingAmount, after.SettlementEligibleAmount, after.ReviewAmount));
        Assert.DoesNotContain(after.Employees, e => e.EmployeeUserId == second.Cashier);
        Assert.Single(await db.Set<TicketCollectionTransactionTicket>().ToListAsync());
        (await cashier.PostAsJsonAsync(LogoutPath, new { })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(BalancePath)).StatusCode);
    }

    [SqlFact]
    public async Task EntryPagePaidFailureRecoveryDedupAndExitPreserveOneFinancialIdentity()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1,
            recoveryIntervalSeconds: 120, entranceSettings: SoftwareExitSettings());
        var seed = await fixture.SeedAsync(true);
        var second = await AnotherEntranceAsync(fixture);
        var (tariff, _, _) = await SeedPricingAsync(fixture);
        using var login = await fixture.CreateHttpClientAsync(null, seed.EntryCashier);
        using var cashier = await WithGateAsync(login, seed.EntryGate);
        using var wrongUser = await fixture.CreateHttpClientAsync(seed.EntryGate, second.Cashier);
        using var denied = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.Supervisor);
        var request = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), PricingSchemaId = tariff.Id,
            VehicleNumber = "paid 1", RequireExpectedAmount = true, ExpectedBasePrice = 20 };
        const string recovery = "/api/Ticket/EntryRequests/by-client-request/";
        var url = recovery + request.ClientRequestId;
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(url)).StatusCode);
        var initial = await fixture.SendAsync(request, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        initial.ThrowIfFailed();
        Assert.Equal(HttpStatusCode.NotFound, (await wrongUser.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await denied.GetAsync(url)).StatusCode);
        var issued = (await cashier.GetFromJsonAsync<AddTicketCommandResponse>(url))!;
        Assert.Equal(initial.Value, issued);
        (await fixture.SendAsync(new AdvanceGateOperation(issued.OperationId, GateTransition.Dispatch), seed.EntryGate,
            seed.EntryCashier, "EntranceCashier")).ThrowIfFailed();
        (await fixture.SendAsync(new RecordGateAcknowledgment(new GateAck(EntranceController, ulong.Parse(issued.CommandId), 1)),
            seed.EntryGate, seed.EntryCashier, "EntranceCashier")).ThrowIfFailed();
        var failed = (await cashier.GetFromJsonAsync<AddTicketCommandResponse>(url))!;
        Assert.Equal(("Failed", "AttemptFailed", true, 20m), (failed.Status, failed.EntryStatus, failed.RetryAllowed, failed.PaidAmount));
        var pending = await ReadBalanceAsync(cashier);
        var snapshot = await PreviewDrawer(denied);
        var line = Assert.Single(pending.Transactions.Data, x => x.EntryRequestId == issued.EntryRequestId);
        Assert.Equal(("PendingEntry", "AttemptFailed", 40m), (line.Source, line.LifecycleStatus, pending.TotalOutstandingAmount));
        var fresh = request with { ClientRequestId = Guid.NewGuid(), VehicleNumber = "P AID1" };
        foreach (var actor in new[] { (Gate: seed.EntryGate, Cashier: seed.EntryCashier), second })
        {
            var duplicate = await fixture.SendAsync(fresh, actor.Gate, actor.Cashier, "EntranceCashier");
            var error = Assert.Single(duplicate.Errors);
            Assert.Equal("EntryPaidRequestPending", error.Code);
            if (actor == second) Assert.Null(error.PublicExtensions);
            else Assert.Equal(issued.EntryRequestId, error.PublicExtensions!["entryRequestId"]);
        }
        var retryTask = fixture.SendAsync(new RetryEntryRequest(issued.EntryRequestId, Guid.NewGuid()),
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        var freshTask = fixture.SendAsync(fresh, second.Gate, second.Cashier, "EntranceCashier");
        await Task.WhenAll(retryTask, freshTask);
        var retry = await retryTask;
        retry.ThrowIfFailed();
        Assert.True((await freshTask).IsFailure);
        Assert.NotEqual(issued.CommandId, retry.Value.CommandId);
        var completion = AcknowledgeEntryInDatabaseAsync(fixture, seed, retry.Value);
        var recoveries = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => cashier.GetFromJsonAsync<AddTicketCommandResponse>(url)));
        var final = await completion;
        foreach (var state in recoveries)
        {
            Assert.Equal(retry.Value.OperationId, state!.OperationId);
            Assert.Equal(state.EntryStatus == "Issued", state.TicketIssued);
            Assert.Equal(state.TicketIssued, state.Status == "Completed");
            Assert.Equal(state.TicketIssued, state.TicketId.HasValue);
        }
        Assert.Equal(line.SourceRecordId, final.TicketId);
        var active = await ReadBalanceAsync(cashier);
        Assert.Equal("Ticket", Assert.Single(active.Transactions.Data, x => x.SourceRecordId == line.SourceRecordId).Source);
        Assert.Equal(40, active.TotalOutstandingAmount);
        Assert.Equal(snapshot.SnapshotToken, (await PreviewDrawer(denied)).SnapshotToken);
        var blocked = await fixture.SendAsync(fresh, second.Gate, second.Cashier, "EntranceCashier");
        Assert.Equal("VehicleAlreadyInsideParking", Assert.Single(blocked.Errors).Code);
        await using var db = fixture.OpenDb();
        Assert.Single(await db.PendingEntryRequests.ToListAsync());
        Assert.Equal(2, await db.Set<GateOperation>().CountAsync());
        (await fixture.SendAsync(new ExitTicketCommand { TicketId = final.TicketId!.Value, RequestId = Guid.NewGuid() },
            seed.ExitGate, seed.ExitCashier, "ExitCashier")).ThrowIfFailed();
        var archived = await ReadBalanceAsync(cashier);
        Assert.Equal("Archive", Assert.Single(archived.Transactions.Data, x => x.SourceRecordId == line.SourceRecordId).Source);
        Assert.Equal(40, archived.TotalOutstandingAmount);
        Assert.Equal(snapshot.SnapshotToken, (await PreviewDrawer(denied)).SnapshotToken);
        (await fixture.SendAsync(fresh, second.Gate, second.Cashier, "EntranceCashier")).ThrowIfFailed();
    }

    [SqlFact]
    public async Task EntryPageManualVisitorSubscriberAndAutomaticLprCompeteAcrossGates()
    {
        var actor = Guid.NewGuid();
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 120,
            entranceSettings: EntranceSettings(actor));
        var seed = await fixture.SeedAsync(true);
        var second = await AnotherEntranceAsync(fixture);
        await ConfigureEntranceAsync(fixture, seed, actor, PriceType.Exit);
        await using var db = fixture.OpenDb();
        var now = fixture.Clock.LocalNow;
        var scheme = PricingScheme.CreateSubscription("Vehicle guards", DurationType.Days, null, null, 10, 5, null);
        var subscriber = Ticket.Create(now, 0, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Exit);
        subscriber.SetSubscriber("sub-id", "SUB 77", "CARD77");
        db.AddRange(subscriber, ParkingMemberships.Create("Member", "123", "other-id", "TEST 123", "CARD11",
            scheme, now.AddDays(-1), now.AddDays(2)));
        var hardware = new ParkingHardwareEvent(EntranceController, new byte[8], 1, 1, 1, 0, "AABBCCDD", 0, null,
            fixture.Clock.UtcNow, VisitorPacket(1, "AABBCCDD"));
        db.Add(hardware);
        db.Entry(hardware).Property(x => x.StorageAckSentAtUtc).CurrentValue = fixture.Clock.UtcNow;
        // This test drives the handler directly. Keep the recovery worker from claiming its event first.
        db.Entry(hardware).Property(x => x.RetryAfterUtc).CurrentValue = fixture.Clock.UtcNow.AddHours(1);
        db.Add(new LprCapture(seed.EntryGate, EntranceController, EntranceCamera, "A ب ١٢", fixture.Clock.UtcNow));
        await db.SaveChangesAsync();
        var visitor = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), VehicleNumber = "test123" };
        foreach (var command in new[] { visitor, visitor with { IsSubscriber = true }, visitor with { VehicleNumber = "s ub77" } })
        {
            var blocked = await fixture.SendAsync(command, second.Gate, second.Cashier, "EntranceCashier");
            Assert.Equal("VehicleAlreadyInsideParking", Assert.Single(blocked.Errors).Code);
        }
        var manual = fixture.SendAsync(visitor with { VehicleNumber = "aب١٢" }, second.Gate, second.Cashier, "EntranceCashier");
        var automatic = fixture.SendAsync(new IssueAutomaticVisitorTicket(hardware.Id), seed.EntryGate, actor, "EntranceCashier");
        await Task.WhenAll(manual, automatic);
        (await automatic).ThrowIfFailed();
        Assert.NotEqual((await manual).IsSuccess, (await automatic).Value.EntryRequestId.HasValue);
        Assert.Equal("EntryResourceReserved", (await manual).IsSuccess
            ? (await automatic).Value.ReasonCode : Assert.Single((await manual).Errors).Code);
        var pending = await db.PendingEntryRequests.AsNoTracking().SingleAsync();
        Assert.NotNull(pending.SubscriberVehicleKey);
        Assert.True(pending.ResourcesReserved);
        Assert.Single(await db.Set<GateOperation>().ToListAsync());
    }

    [SqlFact]
    public async Task EntryPageConcurrentManualPaidEntriesOnlyReserveAndChargeOnce()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 90);
        var seed = await fixture.SeedAsync(true);
        var second = await AnotherEntranceAsync(fixture);
        var (price, _, _) = await SeedPricingAsync(fixture);
        var request = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), PricingSchemaId = price.Id, VehicleNumber = "abc 123" };
        var results = await Task.WhenAll(
            fixture.SendAsync(request, seed.EntryGate, seed.EntryCashier, "EntranceCashier"),
            fixture.SendAsync(request with { ClientRequestId = Guid.NewGuid(), VehicleNumber = "A B C\u3000123" },
                second.Gate, second.Cashier, "EntranceCashier"));
        Assert.Single(results, x => x.IsSuccess);
        Assert.Equal("EntryResourceReserved", Assert.Single(Assert.Single(results, x => x.IsFailure).Errors).Code);
        await using var db = fixture.OpenDb();
        var entry = await db.PendingEntryRequests.SingleAsync();
        Assert.NotNull(entry.PaymentConfirmedAtUtc);
        Assert.Equal(20, entry.BaseAmount);
        Assert.Single(await db.Set<GateOperation>().ToListAsync());

        // Independently prove the filtered index blocks an equivalent visitor reservation.
        var duplicate = new PendingEntryRequest(Guid.NewGuid(), second.Gate, second.Cashier, 54322, PriceType.Exit,
            0, null, fixture.Clock.LocalNow, fixture.Clock.UtcNow, Guid.NewGuid(), "different", "A B C123", null, null);
        duplicate.BeginAttempt(Guid.NewGuid());
        db.Add(duplicate);
        var rejected = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("IX_PendingEntryRequests_SubscriberVehicleKey", rejected.InnerException?.Message);
    }
}
