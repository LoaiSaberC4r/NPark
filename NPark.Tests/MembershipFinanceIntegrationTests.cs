using System.Net;
using System.Net.Http.Json;
using BuildingBlock.Domain.Results;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.ParkingMembershipsManagement;
using NPark.Application.Feature.ParkingMembershipsManagement.Command.Add;
using NPark.Application.Feature.ParkingMembershipsManagement.Command.Update;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.FileNames;
using NPark.Infrastructure.Services;
using Xunit;


namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    private const string Members = "/api/ParkingMemberships";
    private const string Settlements = Members + "/settlements";

    private static AddParkingMembershipCommand Register(Guid planId, int number = 1) => new()
    {
        Name = "Original", Phone = $"010{number:D8}", NationalId = $"1{number:D13}", CardNumber = $"CARD{number}",
        VehicleNumber = $"CAR {number}", RequestId = Guid.NewGuid(), PricingSchemeId = planId,
        ExpectedAmount = 500, PaymentConfirmed = true, ExpectedDurationType = DurationType.Days, ExpectedDurationValue = 30
    };

    private static RenewParkingMembershipCommand Renew(MembershipReceipt previous) => new(previous.MembershipId,
        new(Guid.NewGuid(), previous.PricingSchemeId, 500, DurationType.Days, 30, true, previous.NewEndDate));

    private static T Success<T>(Result<T> result)
    {
        Assert.True(result.IsSuccess, string.Join(", ", result.Errors.Select(x => x.Code + " " + x.Message)));
        return result.Value;
    }

    [SqlFact]
    public async Task MembershipSettlementChecksScopeTotalSelectionAndImmutableReplay()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        Task<Result<MembershipReceipt>> Add(int i, Guid actor) =>
            fixture.SendAsync(Register(plan.Id, i), data.EntryGate, actor, actor == admin.Id ? "Admin" : "EntranceCashier", "CreateMemberships");
        var a = Success(await Add(1, admin.Id));
        var b = Success(await Add(2, admin.Id));
        var other = Success(await Add(3, data.EntryCashier));
        var ids = new[] { a.TransactionId!.Value, b.TransactionId!.Value };
        Assert.True((await db.Set<ParkingMemberships>().SingleAsync(x => x.Id == a.MembershipId)).EndDate > fixture.Clock.LocalNow);
        using var user = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        using var supervisor = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        using var outside = await fixture.CreateHttpClientAsync(data.ExitGate, data.Supervisor);
        var list = await supervisor.GetFromJsonAsync<PaymentReport>(
            $"{Settlements}/unsettled?employeeUserId={admin.Id}&transactionType=1&pageSize=1");
        Assert.Equal((2, 1000m, 1), (list!.TotalItems, list.Totals.TotalMembershipRevenue, list.Data.Count));
        Assert.Empty((await outside.GetFromJsonAsync<PaymentReport>(Settlements + "/unsettled"))!.Data);
        var preview = new PreviewMembershipSettlement(admin.Id, ids);
        var response = await supervisor.PostAsJsonAsync(Settlements + "/preview", preview);
        var batch = await response.Content.ReadFromJsonAsync<SettlementPreview>();
        Assert.True(batch!.Eligible);
        Assert.Equal((1000m, 2), (batch.TotalAmount, batch.TransactionCount));
        Assert.Empty(await db.Set<MembershipSettlement>().ToListAsync());
        var confirm = new ConfirmMembershipSettlement(Guid.NewGuid(), admin.Id, ids, 1000);
        Assert.Equal(HttpStatusCode.Forbidden, (await user.PostAsJsonAsync(Settlements, confirm)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await outside.PostAsJsonAsync(Settlements, confirm)).StatusCode);
        var wrongRole = await fixture.SendAsync(confirm, data.EntryGate, admin.Id, "Admin", "SettleMemberships");
        Assert.Equal(ErrorType.Security, Assert.Single(wrongRole.Errors).Type);
        var noPermission = await fixture.SendAsync(confirm, data.EntryGate, data.Supervisor, "Supervisor");
        Assert.Equal(ErrorType.Security, Assert.Single(noPermission.Errors).Type);
        foreach (var invalid in new[]
        {
            confirm with { TransactionIds = [ids[0], other.TransactionId!.Value] },
            confirm with { TransactionIds = [ids[0], Guid.NewGuid()] },
            confirm with { ExpectedTotalAmount = 999 }
        })
            Assert.Equal(HttpStatusCode.Conflict, (await supervisor.PostAsJsonAsync(Settlements, invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await supervisor.PostAsJsonAsync(Settlements,
            confirm with { TransactionIds = [ids[0], ids[0]] })).StatusCode);
        Assert.False(await db.Set<MembershipTransaction>().AnyAsync(x => x.SettlementId != null));

        var accepted = await supervisor.PostAsJsonAsync(Settlements, confirm);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var saved = (await accepted.Content.ReadFromJsonAsync<SettlementResult>())!;
        Assert.Equal((data.Supervisor, 1000m, 2), (saved.SupervisorUserId, saved.TotalAmount, saved.TransactionCount));
        var otherSupervisor = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.SupervisorRoleId && x.Id != data.Supervisor);
        using var otherClient = await fixture.CreateHttpClientAsync(data.EntryGate, otherSupervisor.Id);
        await AssertPricingProblemAsync(await otherClient.PostAsJsonAsync(Settlements, confirm),
            HttpStatusCode.Conflict, "Membership.RequestIdConflict");
        var replay = await supervisor.PostAsJsonAsync(Settlements, confirm with { TransactionIds = ids.Reverse().ToArray() });
        Assert.Equal(await accepted.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await supervisor.PostAsJsonAsync(Settlements,
            confirm with { RequestId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await supervisor.PostAsJsonAsync(Settlements,
            confirm with { ExpectedTotalAmount = 20 })).StatusCode);
        var stale = await supervisor.PostAsJsonAsync(Settlements + "/preview", preview);
        Assert.Equal(2, (await stale.Content.ReadFromJsonAsync<SettlementPreview>())!.AlreadySettledIds.Length);
        var history = await supervisor.GetFromJsonAsync<SettlementReport>($"{Settlements}?supervisorUserId={data.Supervisor}");
        Assert.Equal(1000m, history!.TotalAmount);
        Assert.Equal(saved.SettlementId, Assert.Single(history.Data).SettlementId);
        Assert.Equal(HttpStatusCode.NotFound, (await outside.GetAsync($"{Settlements}/{saved.SettlementId}")).StatusCode);
        admin.UpdateName("Renamed");
        (await db.Set<ParkingMemberships>().FindAsync(a.MembershipId))!.UpdateName("Edited");
        await db.SaveChangesAsync();
        var detail = await supervisor.GetFromJsonAsync<SettlementResult>($"{Settlements}/{saved.SettlementId}");
        Assert.Equal(saved.EmployeeName, detail!.EmployeeName);
        Assert.All(detail.Transactions, x => Assert.Equal("Original", x.MemberName));
        Assert.Equal(1, await db.Set<MembershipSettlement>().CountAsync());
        Assert.Equal(1, await db.Set<MembershipTransaction>().CountAsync(x => x.SettlementId == null));
    }

    [SqlFact]
    public async Task MembershipRevenueUsesCairoPaymentDateAndSeparatesLaterSettlement()
    {
        var time = new ManualParkingTime(new DateTimeOffset(2026, 12, 14, 21, 59, 59, TimeSpan.Zero));
        await using var fixture = await Fixture.StartAsync(time);
        var data = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        using var client = await fixture.CreateHttpClientAsync(data.EntryGate, admin.Id);
        using var supervisor = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        var first = Success(await fixture.SendAsync(Register(plan.Id), data.EntryGate, admin.Id, "Admin", "CreateMemberships"));
        var renewed = Success(await fixture.SendAsync(Renew(first), data.EntryGate, admin.Id, "Admin", "RenewMemberships"));
        Assert.Equal(first.NewEndDate.AddDays(30), renewed.NewEndDate);
        var subscriber = Ticket.Create(fixture.Clock.LocalNow, 0, data.EntryGate, data.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
        subscriber.SetSubscriber("10000000000001", "CAR 1", "CARD1");
        subscriber.ConfirmEntry(fixture.Clock.UtcNow);
        db.Add(subscriber);
        var sanction = await db.Set<Sanction>().SingleAsync(x => x.Id == data.OrdinaryId);
        db.Add(TicketExceedTransaction.Create(subscriber, 0, 25, data.ExitGate, data.ExitCashier, [sanction],
            fixture.Clock.UtcNow, fixture.Clock.LocalNow, "member-fine", SanctionClassification.Ordinary, null, null, "[]"));
        (await db.Set<PricingScheme>().FindAsync(plan.Id))!.UpdateSubscription("Changed", DurationType.Hours,
            null, null, 30, null, 2);
        await db.SaveChangesAsync();

        const string period = "?from=2026-12-14&to=2026-12-14";
        var before = Data(await ReadDashboard(client, "finance/summary?from=2026-12-13&to=2026-12-14"));
        Assert.Equal(20, before.GetProperty("baseRevenue").GetDecimal());
        Assert.Equal(25, before.GetProperty("sanctionRevenue").GetDecimal());
        Assert.Equal(25, before.GetProperty("subscriberParkingRevenue").GetDecimal());
        Assert.Equal(500, before.GetProperty("newMembershipPayments").GetDecimal());
        Assert.Equal(500, before.GetProperty("renewalPayments").GetDecimal());
        Assert.Equal(1045, before.GetProperty("totalConfirmedRevenue").GetDecimal());
        Assert.Equal(1045, before.GetProperty("paymentCohort").EnumerateArray().Sum(x => x.GetProperty("amount").GetDecimal()));

        time.SetUtc(time.GetUtcNow().AddSeconds(1));
        var settlement = new ConfirmMembershipSettlement(Guid.NewGuid(), admin.Id, [first.TransactionId!.Value], 500);
        var result = await supervisor.PostAsJsonAsync(Settlements, settlement);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        var after = Data(await ReadDashboard(client, "finance/summary" + period));
        Assert.Equal(1025, after.GetProperty("totalConfirmedRevenue").GetDecimal());
        Assert.Equal(0, after.GetProperty("settlementActivity").GetProperty("amount").GetDecimal());
        var cohort = after.GetProperty("paymentCohort").EnumerateArray()
            .ToDictionary(x => x.GetProperty("state").GetString()!, x => x.GetProperty("amount").GetDecimal());
        Assert.Equal(500, cohort["Settled"]);
        Assert.Equal(525, cohort["Unsettled"]);
        var unified = await ReadDashboard(client, "/api/Finance/payments/explorer" + period);
        Assert.Equal(1025, unified.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(25, after.GetProperty("sanctionRevenue").GetDecimal());
        Assert.Equal(1000, after.GetProperty("membershipRevenue").GetDecimal());
        foreach (var filter in new[] { "action=Creation", "action=Renewal", "settlementStatus=Settled", "settlementStatus=Unsettled" })
            Assert.Equal(1, Total(await ReadDashboard(client, "/api/Finance/payments/explorer" + period + "&paymentCategory=Membership&" + filter)));
        Assert.Equal(0, Data(await ReadDashboard(client, "finance/summary")).GetProperty("membershipRevenue").GetDecimal());
        foreach (var path in new[] { "/api/Reports/membership-revenue", Members + "/transactions",
                     $"/api/Reports/membership-employees/{admin.Id}/collections" })
        {
            var report = (await client.GetFromJsonAsync<PaymentReport>(path + period))!;
            Assert.Equal((1000m, 500m, 500m), (report.Totals.TotalMembershipRevenue,
                report.Totals.SettledMembershipRevenue, report.Totals.UnsettledMembershipRevenue));
            Assert.All(report.Data, x => Assert.Equal((500m, DateTimeKind.Utc, admin.Id),
                (x.Amount, x.PaymentConfirmedAtUtc.Kind, x.ReceivedByUserId)));
        }
        var activity = $"/api/Reports/membership-supervisors/{data.Supervisor}/settlements";
        Assert.Empty((await client.GetFromJsonAsync<SettlementReport>(activity + period))!.Data);
        var later = await client.GetFromJsonAsync<SettlementReport>(activity + "?from=2026-12-15");
        Assert.Equal(500m, later!.TotalAmount);
        Assert.Equal(first.TransactionId, Assert.Single(Assert.Single(later.Data).Transactions).TransactionId);
        foreach (var path in new[] { "/api/Reports/membership-history", $"{Members}/{first.MembershipId}/History" })
        {
            var report = (await client.GetFromJsonAsync<HistoryReport>(path + period))!;
            Assert.Equal(2, report.TotalItems);
            Assert.All(report.Data, x => Assert.Equal(("Subscription", 500m, 30), (x.PricingSchemeName, x.PricingSchemePrice, x.DurationValue)));
        }
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await client.GetAsync(Members + "/transactions?pageSize=101")).StatusCode);
    }

    [SqlFact]
    public async Task MembershipConcurrentRetriesStaleConfirmationsAndSettlementHaveSingleWinners()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        using var client = await fixture.CreateHttpClientAsync(data.EntryGate, admin.Id);
        using var supervisor = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        var registration = Register(plan.Id);
        var registrations = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            fixture.SendAsync(registration, data.EntryGate, admin.Id, "Admin", "CreateMemberships")));
        var first = Assert.Single(registrations.Select(Success).Distinct());
        var renew = Renew(first);
        var route = $"{Members}/{first.MembershipId}/Renew";
        var same = await Task.WhenAll(client.PostAsJsonAsync(route, renew.Request), client.PostAsJsonAsync(route, renew.Request));
        Assert.All(same, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(await same[0].Content.ReadAsStringAsync(), await same[1].Content.ReadAsStringAsync());
        var extended = (await same[0].Content.ReadFromJsonAsync<MembershipReceipt>())!;
        var stale = Renew(extended);
        var attempts = await Task.WhenAll(client.PostAsJsonAsync(route, stale.Request),
            client.PostAsJsonAsync(route, stale.Request with { RequestId = Guid.NewGuid() }));
        Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.OK);
        await AssertPricingProblemAsync(Assert.Single(attempts, x => x.StatusCode == HttpStatusCode.Conflict),
            HttpStatusCode.Conflict, "Membership.RenewalConflict");
        var member = await db.Set<ParkingMemberships>().AsNoTracking().SingleAsync();
        Assert.Equal(first.NewEndDate.AddDays(60), member.EndDate);
        var edit = new UpdateParkingMembershipCommand
        {
            Id = member.Id, Name = "Concurrent edit", Phone = member.Phone, NationalId = member.NationalId,
            VehicleNumber = member.VehicleNumber, CardNumber = member.CardNumber
        };
        var editTask = fixture.SendAsync(edit, data.EntryGate, admin.Id, "Admin", "UpdateMemberships");
        var renewalTask = client.PostAsJsonAsync(route, renew.Request with { RequestId = Guid.NewGuid(), ExpectedEndDate = member.EndDate });
        (await editTask).ThrowIfFailure();
        Assert.Equal(HttpStatusCode.OK, (await renewalTask).StatusCode);
        var final = await db.Set<ParkingMemberships>().AsNoTracking().SingleAsync();
        Assert.Equal((edit.Name, member.EndDate.AddDays(30)), (final.Name, final.EndDate));
        Assert.Equal(4, await db.Set<MembershipHistory>().CountAsync());
        Assert.Equal(4, await db.Set<MembershipTransaction>().CountAsync());
        var settle = new ConfirmMembershipSettlement(Guid.NewGuid(), admin.Id, [first.TransactionId!.Value], 500);
        var races = await Task.WhenAll(supervisor.PostAsJsonAsync(Settlements, settle),
            supervisor.PostAsJsonAsync(Settlements, settle with { RequestId = Guid.NewGuid() }));
        Assert.Single(races, x => x.StatusCode == HttpStatusCode.OK);
        Assert.Single(races, x => x.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(1, await db.Set<MembershipSettlement>().CountAsync());
        var mixed = settle with { RequestId = Guid.NewGuid(), TransactionIds = [first.TransactionId.Value, extended.TransactionId!.Value],
            ExpectedTotalAmount = 1000 };
        Assert.Equal(HttpStatusCode.Conflict, (await supervisor.PostAsJsonAsync(Settlements, mixed)).StatusCode);
        Assert.Equal(3, await db.Set<MembershipTransaction>().CountAsync(x => x.SettlementId == null));
    }

    private static MultipartFormDataContent Form(AddParkingMembershipCommand x, Guid? editId = null,
        Guid? removeId = null, byte? image = null, Guid? pricing = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(x.Name), "name" }, { new StringContent(x.Phone), "phone" },
            { new StringContent(x.NationalId), "nationalId" },
            { new StringContent(x.VehicleNumber), "vehicleNumber" }
        };
        if (x.CardNumber != null) form.Add(new StringContent(x.CardNumber), "cardNumber");
        if (editId.HasValue)
        {
            form.Add(new StringContent(editId.ToString()!), "id");
            if (removeId.HasValue) form.Add(new StringContent(removeId.ToString()!), "removeAttachmentIds");
            if (pricing.HasValue) form.Add(new StringContent(pricing.ToString()!), "pricingSchemeId");
        }
        else
        {
            form.Add(new StringContent(x.PricingSchemeId.ToString()), "pricingSchemeId");
            form.Add(new StringContent(x.RequestId.ToString()), "requestId");
            form.Add(new StringContent("500.00"), "expectedAmount");
            form.Add(new StringContent("1"), "expectedDurationType");
            form.Add(new StringContent("30"), "expectedDurationValue");
            form.Add(new StringContent("true"), "paymentConfirmed");
            form.Add(new StringContent(Guid.NewGuid().ToString()), "receivedByUserId");
        }
        if (image.HasValue)
            form.Add(new ByteArrayContent([137, 80, 78, 71, image.Value]), editId.HasValue ? "newVehicleImages" : "vehicleImage", "car.png");
        return form;
    }

    [SqlFact]
    public async Task MembershipMultipartAuthorizationProfileHistoryAndLostResponseAcrossRestart()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        var request = Register(plan.Id);
        using var client = await fixture.CreateHttpClientAsync(data.EntryGate, admin.Id);
        using var cashier = await fixture.CreateHttpClientAsync(data.ExitGate, data.ExitCashier);
        using var anonymous = new HttpClient { BaseAddress = client.BaseAddress };
        var path = Members + "/Add";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsync(path, Form(request))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsync(path, Form(request))).StatusCode);
        var accepted = await client.PostAsync(path, Form(request, image: 1));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        var receipt = (await accepted.Content.ReadFromJsonAsync<MembershipReceipt>())!;
        Assert.Equal(admin.Id, (await db.Set<MembershipTransaction>().SingleAsync()).ReceivedByUserId);
        var member = await db.Set<ParkingMemberships>().AsNoTracking().Include(x => x.Attachments).SingleAsync();
        var attachment = Assert.Single(member.Attachments);
        var renewal = Renew(receipt);
        var route = $"{Members}/{member.Id}/Renew";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(route, renewal.Request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PostAsJsonAsync(route, renewal.Request)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.PutAsync(Members, Form(request, member.Id))).StatusCode);
        foreach (var url in new[] { "/api/Reports/membership-revenue", "/api/Dashboard/v2/finance/summary", Members + "/transactions",
            $"{Members}/{member.Id}/History", Settlements, Settlements + "/unsettled" })
            Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync(url)).StatusCode);

        await AssertPricingProblemAsync(await client.PostAsync(path, Form(request, image: 2)),
            HttpStatusCode.Conflict, "Membership.RequestIdConflict");
        var changed = request with { Name = "Updated", VehicleNumber = "CAR 8", CardNumber = "NEW1" };
        await AssertPricingProblemAsync(await client.PutAsync(Members, Form(changed, member.Id, attachment.Id, pricing: Guid.NewGuid())),
            HttpStatusCode.Conflict, "Membership.PlanChangeRequiresRenewal");
        Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsync(Members, Form(changed, member.Id, attachment.Id, 2))).StatusCode);
        var updated = await db.Set<ParkingMemberships>().AsNoTracking().Include(x => x.Attachments).SingleAsync();
        Assert.Equal((member.Id, member.CreatedAt, member.EndDate, member.PricingSchemeId, "Updated", "CAR 8", "NEW1"),
            (updated.Id, updated.CreatedAt, updated.EndDate, updated.PricingSchemeId, updated.Name, updated.VehicleNumber, updated.CardNumber));
        var replacement = Assert.Single(updated.Attachments);
        Assert.NotEqual(attachment.Id, replacement.Id);
        Assert.Single(await db.Set<MembershipHistory>().ToListAsync());
        Assert.Single(await db.Set<MembershipTransaction>().ToListAsync());
        var paid = await client.PostAsJsonAsync(route, renewal.Request);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        (await db.Set<PricingScheme>().FindAsync(plan.Id))!.UpdateSubscription("Different", DurationType.Hours, null, null, 900, null, 1);
        await db.SaveChangesAsync();
        await fixture.RestartAsync();
        using var retry = await fixture.CreateHttpClientAsync(data.EntryGate, admin.Id);
        var replay = await retry.PostAsync(path, Form(request, image: 1));
        Assert.Equal(await accepted.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(await paid.Content.ReadAsStringAsync(), await (await retry.PostAsJsonAsync(route, renewal.Request)).Content.ReadAsStringAsync());
        var replayByOther = await fixture.SendAsync(renewal, data.EntryGate, data.ExitCashier, "Admin", "RenewMemberships");
        Assert.Equal("Membership.Forbidden", Assert.Single(replayByOther.Errors).Code);
        Assert.Equal(2, await db.Set<MembershipHistory>().CountAsync());
        Assert.Equal(2, await db.Set<MembershipTransaction>().CountAsync());
        Assert.Equal(replacement.Id, (await db.Set<ParkingMembershipsAttachment>().SingleAsync()).Id);
        Assert.Equal(HttpStatusCode.NoContent, (await retry.PutAsync(Members, Form(changed, member.Id, replacement.Id))).StatusCode);
        Assert.Empty(await db.Set<ParkingMembershipsAttachment>().ToListAsync());
    }

    [SqlFact]
    public async Task MembershipLegacyEditExpiredBoundaryEarlyPlanSwitchAndFreeRenewal()
    {
        var time = new ManualParkingTime(new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero));
        await using var fixture = await Fixture.StartAsync(time);
        var data = await fixture.SeedAsync();
        var (legacy, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var now = fixture.Clock.LocalNow;
        var original = ParkingMemberships.Create("Legacy", "01000000001", "10000000000001", "CAR", "CARD", plan,
            now.AddMonths(-2), now.AddDays(-10));
        original.AddAttachment("legacy.png");
        var free = PricingScheme.CreateSubscription("Free", DurationType.Hours, null, null, 0, null, 2);
        var yearly = PricingScheme.CreateSubscription("Year", DurationType.Years, null, null, 600, null, null);
        db.Set<PricingScheme>().Attach(plan);
        db.AddRange(original, free, yearly);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE ParkingMemberships SET PricingSchemeId = {legacy.Id} WHERE Id = {original.Id}");
        var profile = new UpdateParkingMembershipCommand
        {
            Id = original.Id, PricingSchemeId = legacy.Id, Phone = "01000000002", Name = original.Name,
            NationalId = original.NationalId, VehicleNumber = original.VehicleNumber, CardNumber = original.CardNumber
        };
        (await fixture.SendAsync(profile, data.EntryGate, data.EntryCashier, "EntranceCashier", "UpdateMemberships")).ThrowIfFailure();
        var edited = await db.Set<ParkingMemberships>().AsNoTracking().SingleAsync();
        Assert.Equal((legacy.Id, original.EndDate, profile.Phone), (edited.PricingSchemeId, edited.EndDate, edited.Phone));
        Assert.Empty(await db.Set<MembershipHistory>().ToListAsync());
        Task<Result<MembershipReceipt>> Extend(RenewalRequest request) => fixture.SendAsync(
            new RenewParkingMembershipCommand(original.Id, request), data.EntryGate, data.EntryCashier, "EntranceCashier", "RenewMemberships");
        var expired = Success(await Extend(new(Guid.NewGuid(), free.Id, 0, DurationType.Hours, 2, false, edited.EndDate)));
        Assert.Equal((now, now.AddHours(2), "NotApplicable"), (expired.PeriodStartDate, expired.NewEndDate, expired.SettlementStatus));
        Assert.Null(expired.TransactionId);
        Assert.False(expired.PaymentConfirmed);
        Assert.Empty(await db.Set<MembershipTransaction>().ToListAsync());
        time.SetUtc(time.GetUtcNow().AddHours(2));
        Assert.Equal(expired.NewEndDate, fixture.Clock.LocalNow);
        using var client = await fixture.CreateHttpClientAsync(data.EntryGate, data.EntryCashier);
        Assert.Empty((await client.GetFromJsonAsync<object[]>(Members + "/GetActiveMembership"))!);
        Assert.Single((await client.GetFromJsonAsync<object[]>(Members + "/GetInactiveMembership"))!);
        var boundary = Success(await Extend(new(Guid.NewGuid(), plan.Id, 500, DurationType.Days, 30, true, expired.NewEndDate)));
        Assert.Equal(expired.NewEndDate.AddDays(30), boundary.NewEndDate);
        var early = Success(await Extend(new(Guid.NewGuid(), yearly.Id, 600, DurationType.Years, 1, true, boundary.NewEndDate)));
        Assert.Equal(boundary.NewEndDate.AddYears(1), early.NewEndDate);
        var current = await db.Set<ParkingMemberships>().Include(x => x.Attachments).AsNoTracking().SingleAsync();
        Assert.Equal((original.Id, original.CreatedAt, yearly.Id, "CARD", "CAR", "legacy.png"),
            (current.Id, current.CreatedAt, current.PricingSchemeId, current.CardNumber, current.VehicleNumber, current.Attachments.Single().FilePath));
        var last = await db.Set<MembershipHistory>().SingleAsync(x => x.Id == early.HistoryId);
        Assert.Equal((plan.Id, yearly.Id, 600m), (last.PreviousPricingSchemeId, last.PricingSchemeId, last.PricingSchemePrice));
        Assert.Equal(3, await db.Set<MembershipHistory>().CountAsync());
        Assert.Equal(1100m, await db.Set<MembershipTransaction>().SumAsync(x => x.Amount));
        var gratis = Success(await fixture.SendAsync(Register(free.Id, 5) with
        {
            ExpectedDurationType = DurationType.Hours, ExpectedDurationValue = 2, PaymentConfirmed = false, ExpectedAmount = null
        }, data.EntryGate, data.EntryCashier, "EntranceCashier", "CreateMemberships"));
        Assert.Null(gratis.TransactionId);
        Assert.Equal(2, await db.Set<MembershipTransaction>().CountAsync());
        Assert.Equal(4, await db.Set<MembershipHistory>().CountAsync());
    }

    [SqlFact]
    public async Task MembershipValidationStalePriceAndDurationAtomicRollbackAndDatabaseGuards()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var employee = data.EntryCashier;
        var request = Register(plan.Id);
        Task<Result<MembershipReceipt>> Add(AddParkingMembershipCommand cmd) =>
            fixture.SendAsync(cmd, data.EntryGate, employee, "EntranceCashier", "CreateMemberships");
        Task<Result<MembershipReceipt>> Extend(RenewParkingMembershipCommand cmd) =>
            fixture.SendAsync(cmd, data.EntryGate, employee, "EntranceCashier", "RenewMemberships");
        foreach (var (invalid, reason) in new[]
        {
            (request with { PaymentConfirmed = false }, "PaymentConfirmationRequired"),
            (request with { ExpectedAmount = null }, "PaymentConfirmationRequired"),
            (request with { RequestId = Guid.Empty }, "RequestIdRequired"),
            (request with { ExpectedAmount = 499 }, "PriceMismatch"),
            (request with { ExpectedDurationValue = null }, "DurationRequired")
        })
            Assert.Equal("Membership." + reason, Assert.Single((await Add(invalid)).Errors).Code);

        var pricing = (await db.Set<PricingScheme>().FindAsync(plan.Id))!;
        pricing.UpdateSubscription("Edited", DurationType.Days, null, null, 500, 5, null);
        await db.SaveChangesAsync();
        Assert.Equal("Membership.DurationMismatch", Assert.Single((await Add(request)).Errors).Code);
        pricing.UpdateSubscription("Edited", DurationType.Days, null, null, 550, 30, null);
        await db.SaveChangesAsync();
        Assert.Equal("Membership.PriceMismatch", Assert.Single((await Add(request)).Errors).Code);
        pricing.UpdateSubscription("Original", DurationType.Days, null, null, 500, 30, null);
        await db.SaveChangesAsync();

        const string reject = "ALTER TABLE MembershipTransactions WITH NOCHECK ADD CONSTRAINT CK_MembershipFault CHECK (Amount < 0)";
        const string allow = "ALTER TABLE MembershipTransactions DROP CONSTRAINT CK_MembershipFault";
        await db.Database.ExecuteSqlRawAsync(reject);
        var failed = await Add(request);
        Assert.Equal("Membership.WriteFailed", Assert.Single(failed.Errors).Code);
        Assert.Empty(await db.Set<ParkingMemberships>().ToListAsync());
        Assert.Empty(await db.Set<MembershipHistory>().ToListAsync());
        Assert.Empty(await db.Set<MembershipTransaction>().ToListAsync());
        await db.Database.ExecuteSqlRawAsync(allow);
        var created = Success(await Add(request));
        Assert.Equal("Membership.Phone.Exists", Assert.Single((await Add(request with { RequestId = Guid.NewGuid() })).Errors).Code);
        var renewal = Renew(created);
        Assert.Equal("Membership.PaymentConfirmationRequired", Assert.Single((await Extend(renewal with
            { Request = renewal.Request with { PaymentConfirmed = false } })).Errors).Code);
        await db.Database.ExecuteSqlRawAsync(reject);
        Assert.True((await Extend(renewal)).IsFailure);
        Assert.Equal(created.NewEndDate, (await db.Set<ParkingMemberships>().AsNoTracking().SingleAsync()).EndDate);
        Assert.Equal(1, await db.Set<MembershipHistory>().CountAsync());
        await db.Database.ExecuteSqlRawAsync(allow);
        var renewed = Success(await Extend(renewal));
        var command = new ConfirmMembershipSettlement(Guid.NewGuid(), employee,
            [created.TransactionId!.Value, renewed.TransactionId!.Value], 1000);
        await db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE MembershipTransactions ADD CONSTRAINT CK_SettlementFault CHECK (TransactionType = 1 OR SettlementId IS NULL)");
        var rollback = await fixture.SendAsync(command, data.EntryGate, data.Supervisor, "Supervisor", "SettleMemberships");
        Assert.True(rollback.IsFailure);
        Assert.Empty(await db.Set<MembershipSettlement>().ToListAsync());
        Assert.Equal(2, await db.Set<MembershipTransaction>().CountAsync(x => x.SettlementId == null));
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE MembershipTransactions DROP CONSTRAINT CK_SettlementFault");
        var settled = Success(await fixture.SendAsync(command, data.EntryGate, data.Supervisor, "Supervisor", "SettleMemberships"));
        Assert.Equal(1000m, settled.TotalAmount);
        foreach (var sql in new[]
        {
            "UPDATE MembershipTransactions SET Amount = 1",
            "UPDATE MembershipTransactions SET SettlementId = NULL, SettledAtUtc = NULL",
            "DELETE FROM MembershipTransactions",
            "UPDATE MembershipHistory SET PricingSchemePrice = 1",
            "UPDATE MembershipSettlements SET TotalAmount = 1",
            "DELETE FROM MembershipSettlements",
            "DELETE FROM ParkingMemberships"
        })
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql));
        Assert.Equal(1000m, await db.Set<MembershipTransaction>().SumAsync(x => x.Amount));
        Assert.Equal(2, await db.Set<MembershipTransaction>().CountAsync(x => x.SettlementId == settled.SettlementId));
        var settledReplay = Success(await Add(request));
        Assert.Equal(created, settledReplay);
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync("""
            INSERT INTO MembershipTransactions (Id, MembershipHistoryId, MembershipId, RequestId, TransactionType,
                Amount, ReceivedByUserId, PaymentConfirmedAtUtc, BusinessDate)
            SELECT NEWID(), MembershipHistoryId, MembershipId, RequestId, TransactionType,
                Amount, ReceivedByUserId, PaymentConfirmedAtUtc, BusinessDate FROM MembershipTransactions
            """));
        Assert.Equal(2601, duplicate.Number);
    }

    [SqlFact]
    public async Task MembershipOfficePaymentsNeverRequireAFabricatedGateOrLeakAcrossScopes()
    {
        await using var fixture = await Fixture.StartAsync();
        var data = await fixture.SeedAsync();
        var (_, plan, _) = await SeedPricingAsync(fixture);
        await using var db = fixture.OpenDb();
        var admin = await db.Set<User>().SingleAsync(x => x.RoleId == SystemRoles.AdminRoleId);
        using var employee = await fixture.CreateHttpClientAsync(null, admin.Id);
        using var office = await fixture.CreateHttpClientAsync(null, data.Supervisor);
        using var gate = await fixture.CreateHttpClientAsync(data.EntryGate, data.Supervisor);
        var create = Register(plan.Id);
        var response = await employee.PostAsync(Members + "/Add", Form(create));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var transaction = await db.Set<MembershipTransaction>().SingleAsync();
        Assert.Null(transaction.GateId);
        var officeBalances = await ReadDashboard(office, "/api/Finance/balances");
        var balance = Assert.Single(Data(officeBalances).EnumerateArray());
        Assert.Equal(500m, balance.GetProperty("membershipAmount").GetDecimal());
        Assert.Equal("null", balance.GetProperty("paymentGateId").GetRawText());
        Assert.Equal(500m, (await Follow(office, balance.GetProperty("drillDown"))).GetProperty("totalAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.Forbidden, (await office.GetAsync("/api/Finance/payments/explorer?paymentCategory=Base")).StatusCode);
        Assert.Empty((await gate.GetFromJsonAsync<PaymentReport>(Settlements + "/unsettled"))!.Data);
        var batch = new ConfirmMembershipSettlement(Guid.NewGuid(), admin.Id, [transaction.Id], 500);
        Assert.Equal(HttpStatusCode.Conflict, (await gate.PostAsJsonAsync(Settlements, batch)).StatusCode);
        var accepted = await office.PostAsJsonAsync(Settlements, batch);
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.Null((await accepted.Content.ReadFromJsonAsync<SettlementResult>())!.GateId);
        Assert.Equal(HttpStatusCode.Conflict, (await employee.PostAsync(Members + "/Add",
            Form(Register(plan.Id, 2) with { RequestId = batch.RequestId }))).StatusCode);
        Assert.Single(await db.Set<MembershipHistory>().ToListAsync());
    }
}
