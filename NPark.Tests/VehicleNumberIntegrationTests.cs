using System.Net.Http.Json;
using BuildingBlock.Domain.Results;
using Microsoft.EntityFrameworkCore;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.MemberShipExist;
using NPark.Application.Feature.ParkingMembershipsManagement.Query.MemberShipExistByVehicleNumber;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.SearchTicket;
using NPark.Application.Feature.TicketsManagement.Command.ValidateExitByText;
using NPark.Application.Feature.TicketsManagement.Query.ReportTickets;
using NPark.Application.Feature.TicketsManagement.Query.SearchTicket;
using NPark.Application.Feature.TicketsManagement.Query.ValidateExitByVehicleNumber;
using NPark.Application.Specifications;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Shared;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlFact]
    public async Task VehicleNumberMembershipRoutesAndEligibilityPreserveIdentityAndAmbiguity()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 60);
        var seed = await fixture.SeedAsync(sameDay: true);
        await using (var db = fixture.OpenDb())
        {
            var price = PricingScheme.CreateSubscription("Plate tests", DurationType.Days, null, null, 80, 30, null);
            var now = fixture.Clock.LocalNow;
            ParkingMemberships Member(string vehicle, string card, DateTime end) =>
                ParkingMemberships.Create(card, "100", card, vehicle, card, price, now.AddDays(-2), end);

            db.AddRange(Member("أ ب\u00A0ج١٢٣", "CARD01", now.AddDays(1)),
                Member("a c\u202Fc123", "CARD02", now.AddDays(1)),
                Member("OLD\t123", "CARD03", now.AddDays(-1)),
                Member("DUP\u2003123", "CARD04", now.AddDays(1)),
                Member("D U P123", "CARD05", now.AddDays(1)),
                Member("IN\t123", "CARD06", now.AddDays(1)),
                Member(" \t\u00A0", "CARD07", now.AddDays(1)));
            var active = Ticket.Create(now, 0, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
            active.SetSubscriber("Other national ID", "I N 123", "OTHER-CARD");
            active.ConfirmEntry(fixture.Clock.UtcNow);
            db.Add(active);
            await db.SaveChangesAsync();
        }

        using var client = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        foreach (var (term, expected) in new[]
        {
            ("أبج١٢٣", true), ("ا ب ج١٢٣", false), ("أ ب ج123", false), ("أب-ج١٢٣", false),
            ("ACC123", true), ("A\tC\u3000c123", true), ("ＡCC123", false), ("AC-C123", false),
            ("OLD123", true), ("dup123", true)
        })
        {
            var query = Uri.EscapeDataString(term);
            var dedicated = await client.GetFromJsonAsync<MemberShipExistByVehicleNumberQueryResponse>(
                $"/api/ParkingMemberships/IsMemberShip?VehicleNumber={query}");
            var general = await client.GetFromJsonAsync<MemberShipExistQueryResponse>(
                $"/api/ParkingMemberships/membership-exists?searchValue={query}");
            Assert.Equal(expected, dedicated!.IsExist);
            if (!expected || term == "dup123")
                Assert.Null(dedicated.Summary);
            else
            {
                var summary = Assert.IsType<SubscriberSummary>(dedicated.Summary);
                Assert.Equal(summary.CardNumber, summary.Name);
                Assert.Equal(VehicleNumberNormalizer.NormalizeForComparison(term),
                    VehicleNumberNormalizer.NormalizeForComparison(summary.VehicleNumber));
                Assert.Equal(term == "OLD123", summary.EndDate < fixture.Clock.LocalNow);
            }
            Assert.Equal(expected, general!.IsExist);
        }
        Assert.True((await client.GetFromJsonAsync<MemberShipExistQueryResponse>(
            "/api/ParkingMemberships/membership-exists?searchValue=CARD01"))!.IsExist);
        Assert.False((await client.GetFromJsonAsync<MemberShipExistQueryResponse>(
            "/api/ParkingMemberships/membership-exists?searchValue=C%20ARD01"))!.IsExist);

        using var anonymous = new HttpClient { BaseAddress = client.BaseAddress };
        using var exit = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.ExitCashier);
        foreach (var restricted in new[] { anonymous, exit })
        {
            var limited = await restricted.GetFromJsonAsync<MemberShipExistByVehicleNumberQueryResponse>(
                "/api/ParkingMemberships/IsMemberShip?VehicleNumber=ACC123");
            Assert.True(limited!.IsExist);
            Assert.Null(limited.Summary);
        }

        Task<Result<AddTicketCommandResponse>> ApplyAsync(string plate, string? card = null) =>
            fixture.SendAsync(new AddTicketCommand
            {
                ClientRequestId = Guid.NewGuid(), IsSubscriber = true, CardNumber = card, VehicleNumber = plate
            }, seed.EntryGate, seed.EntryCashier, "EntranceCashier");

        Assert.Contains((await ApplyAsync("OLD123")).Errors, x => x.Code == "Subscriber.Card.InvalidDate");
        Assert.Contains((await ApplyAsync("DU P123", "CARD04")).Errors, x => x.Code == "EntrySubscriberIdentityMismatch");
        Assert.Contains((await ApplyAsync("ACC123", "CARD01")).Errors, x => x.Code == "EntrySubscriberIdentityMismatch");
        Assert.Contains((await ApplyAsync("AC-C123", "CARD02")).Errors, x => x.Code == "EntrySubscriberIdentityMismatch");
        Assert.Contains((await ApplyAsync("in123")).Errors, x => x.Code == "Subscriber.AlreadyInsidePark");
        Assert.Contains((await ApplyAsync(" \t\u00A0")).Errors, x => x.Code == "Subscriber.Card.NotFound");
        var accepted = await ApplyAsync(" a c c 123 ", "CARD02");
        accepted.ThrowIfFailed();
        Assert.False(accepted.Value.TicketIssued);
    }

    [SqlFact]
    public async Task VehicleNumberSqlComparisonsAgreeWithDomainWhitespaceCaseAndPunctuation()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync(sameDay: true);
        await using var db = fixture.OpenDb();
        string?[] stored =
        [
            $" a{VehicleNumberNormalizer.WhitespaceCharacters}bج١٢٣ ",
            "ABج١٢٣", "ABج123", "A-Bج١٢٣", "A\u200BBج١٢٣", "A\0Bج١٢٣",
            "آBC[%]_123", "اBCx123", "aéج123", "aÉج123", "ＡBج١٢٣", " \t\u2003", null
        ];
        foreach (var plate in stored)
        {
            var ticket = Ticket.Create(fixture.Clock.LocalNow, 0, seed.EntryGate, seed.EntryCashier, fixture.Clock.BusinessDate, PriceType.Enter);
            if (plate is not null)
                ticket.SetVehicleNumber(plate);
            db.Add(ticket);
        }
        await db.SaveChangesAsync();

        var tickets = db.Set<Ticket>().Where(x => x.Id != seed.TicketId);
        foreach (var term in new[] { "a b\u3000 ج١٢٣", "ABج123", "A-Bج١٢٣", "A\u200BBج١٢٣", "A\0Bج١٢٣",
                     "آBC[%]_123", "اBC[%]_123", "[%]_", "aéج123", "  \t\u2003" })
        {
            var key = VehicleNumberNormalizer.NormalizeForComparison(term);
            var exact = tickets.Where(VehicleNumberComparison.Exact<Ticket>(t => t.VehicleNumber, term));
            var partial = tickets.Where(VehicleNumberComparison.Contains<Ticket>(t => t.VehicleNumber, term));
            var expectedExact = stored.Where(x => key.Length > 0 && VehicleNumberNormalizer.NormalizeForComparison(x) == key);
            var expectedPartial = stored.Where(x => key.Length > 0 &&
                VehicleNumberNormalizer.NormalizeForComparison(x).Contains(key, StringComparison.Ordinal));
            Assert.Equal(expectedExact.Order(StringComparer.Ordinal),
                (await exact.Select(x => x.VehicleNumber).ToListAsync()).Order(StringComparer.Ordinal));
            Assert.Equal(expectedPartial.Order(StringComparer.Ordinal),
                (await partial.Select(x => x.VehicleNumber).ToListAsync()).Order(StringComparer.Ordinal));
        }
        var sql = tickets.Where(VehicleNumberComparison.Exact<Ticket>(x => x.VehicleNumber, "abج١٢٣")).ToQueryString();
        Assert.Contains("TRANSLATE(", sql);
        Assert.Contains("COLLATE Latin1_General_100_BIN2", sql);
        Assert.Contains("= @", sql);
    }

    [SqlFact]
    public async Task VehicleNumberExitAndTicketSearchPreserveAmbiguityAndReportPrices()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1);
        var seed = await fixture.SeedAsync(sameDay: true);
        var activePlate = "T\u00A0E ST123";
        var archivedPlate = "te\tst124";
        var hostToday = DateTime.Now.Date.AddHours(1);
        Guid archivedId;
        await using (var db = fixture.OpenDb())
        {
            var active = (await db.Set<Ticket>().FindAsync(seed.TicketId))!;
            active.SetVehicleNumber(activePlate);
            db.Entry(active).Property(x => x.CreatedOnUtc).CurrentValue = hostToday;
            var closed = Ticket.Create(fixture.Clock.LocalNow, 35, seed.EntryGate, seed.EntryCashier,
                fixture.Clock.BusinessDate, PriceType.Enter);
            closed.SetVehicleNumber(archivedPlate);
            closed.CompleteExit(seed.ExitGate, fixture.Clock.LocalNow);
            var archive = TicketArchive.CreateFromTicket(closed, Guid.NewGuid());
            db.Add(archive);
            db.Entry(archive).Property(x => x.CreatedOnUtc).CurrentValue = hostToday;
            await db.SaveChangesAsync();
            archivedId = archive.Id;
        }

        var dedicated = await fixture.SendAsync(new ValidateExitByVehicleNumberQuery("t e\u2003st 123"),
            seed.ExitGate, seed.ExitCashier, "ExitCashier");
        Assert.Equal(seed.TicketId, dedicated.Value.TicketId);
        var text = await fixture.SendAsync(new ValidateExitByTextCommand { Text = "test\t123" },
            seed.ExitGate, seed.ExitCashier, "ExitCashier");
        Assert.Equal(seed.TicketId, text.Value.TicketId);
        Assert.Equal("VehicleNumber", text.Value.MatchType);
        foreach (var invalid in new[] { "TE-ST123", "\"TEST123\"", "0xTEST123", "{TEST123}", "TEST١٢٣" })
        {
            var result = await fixture.SendAsync(new ValidateExitByTextCommand { Text = invalid },
                seed.ExitGate, seed.ExitCashier, "ExitCashier");
            Assert.Null(result.Value.TicketId);
        }

        var search = await fixture.SendAsync(new SearchTicketCommand { SearchText = "es\u00A0t12", PageSize = 10 },
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        Assert.Equal(new[] { activePlate, archivedPlate }.Order(StringComparer.Ordinal),
            search.Value.Select(x => x.TicketInfo).Order(StringComparer.Ordinal));
        var activeSearch = await fixture.SendAsync(new SearchTicketQuery { SearchText = "es\u00A0t12", PageSize = 10 },
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        Assert.Equal(seed.TicketId, Assert.Single(activeSearch.Value).Id);
        var reportQuery = new ReportTicketsQuery { FromDate = seed.StartDate, ToDate = seed.StartDate };
        var compact = await fixture.SendAsync(reportQuery with { SearchTerm = "EST12" }, seed.ExitGate, seed.Supervisor, "Supervisor");
        var spaced = await fixture.SendAsync(reportQuery with { SearchTerm = "e\u00a0s t 12" }, seed.ExitGate, seed.Supervisor, "Supervisor");
        Assert.Equal(new[] { archivedId, seed.TicketId }.Order(), spaced.Value.Select(x => x.TicketId).Order());
        Assert.Equal(55m, compact.Value.Sum(x => x.Price));
        Assert.Equal(compact.Value.Sum(x => x.Price), spaced.Value.Sum(x => x.Price));

        await using (var db = fixture.OpenDb())
        {
            var duplicate = Ticket.Create(fixture.Clock.LocalNow, 0, seed.EntryGate, seed.EntryCashier,
                fixture.Clock.BusinessDate, PriceType.Enter);
            duplicate.SetVehicleNumber("test\t123");
            db.Add(duplicate);
            await db.SaveChangesAsync();
        }
        var ambiguous = await fixture.SendAsync(new ValidateExitByVehicleNumberQuery("T E ST123"),
            seed.ExitGate, seed.ExitCashier, "ExitCashier");
        Assert.Equal("AmbiguousTicket", ambiguous.Value.ReasonCode);
        var ambiguousText = await fixture.SendAsync(new ValidateExitByTextCommand { Text = "TEST123" },
            seed.ExitGate, seed.ExitCashier, "ExitCashier");
        Assert.Equal("AmbiguousTicket", ambiguousText.Value.ReasonCode);
    }

    [SqlFact]
    public async Task VehicleNumberLegacyReservationStillBlocksEquivalentPlateWithDifferentSubscriberAndCard()
    {
        await using var fixture = await Fixture.StartAsync(EntranceTime(), brokerPort: 1, recoveryIntervalSeconds: 60);
        var seed = await fixture.SeedAsync(sameDay: true);
        var now = fixture.Clock.LocalNow;
        const string legacyPlate = "أ\tب 101";
        Guid firstMemberId;
        Guid secondGate;
        await using (var db = fixture.OpenDb())
        {
            var gate = ParkingGate.Create(3, GateType.Entrance, (await db.Set<ParkingSystemConfiguration>().SingleAsync()).Id,
                controlIp: "54322");
            var price = PricingScheme.CreateSubscription("Legacy reservation", DurationType.Days, null, null, 80, 30, null);
            var member = ParkingMemberships.Create("First owner", "123", "FIRST", legacyPlate, "FIRSTCARD", price,
                now.AddDays(-1), now.AddDays(1));
            db.AddRange(gate, member);
            await db.SaveChangesAsync();
            firstMemberId = member.Id;
            secondGate = gate.Id;
        }

        var first = await fixture.SendAsync(new AddTicketCommand
        {
            ClientRequestId = Guid.NewGuid(), IsSubscriber = true, CardNumber = "FIRSTCARD", VehicleNumber = "أ ب101"
        }, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        first.ThrowIfFailed();
        var legacyKey = legacyPlate.Replace(" ", "").Trim().ToUpperInvariant();
        await using (var db = fixture.OpenDb())
        {
            var entry = await db.PendingEntryRequests.SingleAsync();
            Assert.Equal(legacyPlate, entry.VehicleNumber);
            Assert.NotEqual(legacyKey, entry.SubscriberVehicleKey);
            db.Entry(entry).Property(x => x.SubscriberVehicleKey).CurrentValue = legacyKey;
            var originalMember = await db.Set<ParkingMemberships>().Include(x => x.PricingScheme).SingleAsync(x => x.Id == firstMemberId);
            originalMember.UpdateVehicleNumber("CHANGED");
            db.Add(ParkingMemberships.Create("Second owner", "234", "SECOND", "أب\u00A0101", "SECONDCARD",
                originalMember.PricingScheme, now.AddDays(-1), now.AddDays(1)));
            db.Add(ParkingMemberships.Create("Distinct plate owner", "345", "THIRD", "اب101", "THIRDCARD",
                originalMember.PricingScheme, now.AddDays(-1), now.AddDays(1)));
            await db.SaveChangesAsync();
        }

        var blocked = await fixture.SendAsync(new AddTicketCommand
        {
            ClientRequestId = Guid.NewGuid(), IsSubscriber = true, CardNumber = "SECONDCARD", VehicleNumber = "أب101"
        }, secondGate, seed.EntryCashier, "EntranceCashier");
        Assert.Contains(blocked.Errors, x => x.Code == "EntryResourceReserved");
        var distinct = await fixture.SendAsync(new AddTicketCommand
        {
            ClientRequestId = Guid.NewGuid(), IsSubscriber = true, CardNumber = "THIRDCARD", VehicleNumber = "ا ب101"
        }, secondGate, seed.EntryCashier, "EntranceCashier");
        distinct.ThrowIfFailed();

        await using var verify = fixture.OpenDb();
        Assert.Equal(2, await verify.PendingEntryRequests.CountAsync(x => x.ResourcesReserved));
        var original = await verify.PendingEntryRequests.SingleAsync(x => x.Id == first.Value.EntryRequestId);
        Assert.Equal((legacyKey, legacyPlate, "FIRSTCARD"), (original.SubscriberVehicleKey, original.VehicleNumber, original.CardReservationKey));
        Assert.Equal(first.Value.OperationId, original.CurrentOperationId);
    }
}
