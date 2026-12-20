using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MQTTnet;
using NPark.Application.Feature.GateManagement.Command.OpenGate;
using NPark.Application.Feature.Reports.Query.GetEntranceCashierTicketsReport;
using NPark.Application.Feature.Reports.Query.GetSupervisorCollectionsReport;
using NPark.Application.Feature.TicketsManagement.Command.Add;
using NPark.Application.Feature.TicketsManagement.Command.CollectEnterTickets;
using NPark.Application.Feature.TicketsManagement.Query.GetUncollectedEnterTickets;
using NPark.Application.Feature.TicketsManagement.Query.ValidateExitByVehicleNumber;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using Xunit;

namespace NPark.Tests;

public sealed partial class ParkingWorkflowIntegrationTests
{
    [SqlBrokerFact]
    public async Task PaidEntryReplaysAndRetriesAcrossMidnightWithOnePaymentAndOneTicket()
    {
        var time = new ManualParkingTime(new DateTimeOffset(2026, 12, 1, 21, 59, 59, TimeSpan.Zero));
        await using var fixture = await Fixture.StartAsync(time);
        var seed = await fixture.SeedAsync(sameDay: true);
        var (tariff, _, _) = await SeedPricingAsync(fixture);
        var originalDay = fixture.Clock.BusinessDate;
        using var simulator = new MqttFactory().CreateMqttClient();
        var frames = Channel.CreateUnbounded<MqttApplicationMessage>();
        await SubscribeToCommandsAsync(simulator, fixture.Port, frames.Writer);
        using var cashier = await fixture.CreateHttpClientAsync(seed.EntryGate, seed.EntryCashier);
        using var wrongGate = await fixture.CreateHttpClientAsync(seed.ExitGate, seed.EntryCashier);
        using var anonymous = new HttpClient { BaseAddress = cashier.BaseAddress };
        var key = Guid.NewGuid();
        using var firstResponse = await SubmitAsync("PAID ENTRY");
        Assert.True(firstResponse.StatusCode == HttpStatusCode.Accepted, await firstResponse.Content.ReadAsStringAsync());
        var statusPath = firstResponse.Headers.Location!;
        var recover = $"/api/Ticket/EntryRequests/by-client-request/{key}";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(recover)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await wrongGate.GetAsync(recover)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await cashier.GetAsync(recover.Replace(key.ToString(), "invalid"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await cashier.GetAsync(recover.Replace(key.ToString(), Guid.Empty.ToString()))).StatusCode);
        var first = (await firstResponse.Content.ReadFromJsonAsync<AddTicketCommandResponse>())!;
        Assert.Equal((false, true, 20m), (first.TicketIssued, first.PaymentConfirmed, first.PaidAmount));
        Assert.Null(first.TicketId);
        Assert.Null(first.QrCode);

        using var replay = await SubmitAsync("PAID ENTRY");
        Assert.Equal(first.EntryRequestId, (await replay.Content.ReadFromJsonAsync<AddTicketCommandResponse>())!.EntryRequestId);
        using var changed = await SubmitAsync("OTHER VEHICLE");
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await wrongGate.GetAsync(statusPath.PathAndQuery)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(statusPath.PathAndQuery)).StatusCode);
        var attemptPath = $"/api/Ticket/EntryRequests/{first.EntryRequestId}/Attempts";
        Assert.Equal(HttpStatusCode.NotFound, (await wrongGate.PostAsJsonAsync(attemptPath, new { attemptRequestId = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(attemptPath, new { attemptRequestId = Guid.NewGuid() })).StatusCode);

        var frame = await ReadFrameAsync(frames.Reader);
        Assert.Equal(GatePacketCodec.EncodeOpen(EntranceController, ulong.Parse(first.CommandId)), frame.PayloadSegment.ToArray());
        await fixture.WaitForStatusAsync(first.OperationId, GateOperationStatus.Published);
        Guid reservedId;
        await using (var db = fixture.OpenDb())
        {
            var entry = await db.PendingEntryRequests.SingleAsync();
            reservedId = entry.TicketId;
            Assert.Equal((seed.EntryCashier, seed.EntryGate, 20m), (entry.UserId, entry.GateId, entry.BaseAmount));
            Assert.False(await db.Set<Ticket>().AnyAsync(x => x.Id == reservedId));
        }
        Assert.Empty(fixture.Notifications.Added);

        var wrongAck = MakeAck(frame);
        wrongAck[10] ^= 0x40;
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", wrongAck);
        await fixture.Logs.WaitForAsync(log => log.Contains("NoMatchingOperation"));
        var wrongController = MakeAck(frame);
        wrongController[2] ^= 1;
        await PublishAckAsync(simulator, $"ack/network/{EntranceController ^ 1}", wrongController);
        var pending = (await cashier.GetFromJsonAsync<AddTicketCommandResponse>(statusPath.PathAndQuery))!;
        Assert.Equal("Published", pending.Status);
        Assert.Equal(pending, await cashier.GetFromJsonAsync<AddTicketCommandResponse>(recover));
        Assert.False(pending.TicketIssued);

        time.Advance(TimeSpan.FromSeconds(2));
        await fixture.WaitForStatusAsync(first.OperationId, GateOperationStatus.TimedOut);
        using var admissionAdmin = await DashboardAdmin(fixture);
        Assert.Equal(0, Total(await ReadDashboard(admissionAdmin, "gate-operations?view=ReservedEntries")));
        var failed = (await cashier.GetFromJsonAsync<AddTicketCommandResponse>(statusPath.PathAndQuery))!;
        Assert.Equal(("TimedOut", "AttemptFailed", true, 20m), (failed.Status, failed.EntryStatus, failed.RetryAllowed, failed.PaidAmount));
        Assert.Equal(failed, await cashier.GetFromJsonAsync<AddTicketCommandResponse>(recover));
        var forSettlement = await fixture.SendAsync(new GetUncollectedEnterTicketsQuery(), seed.EntryGate, seed.Supervisor, "Supervisor");
        forSettlement.ThrowIfFailed();
        Assert.Equal(first.EntryRequestId, Assert.Single(forSettlement.Value.PendingEntryPayments).EntryRequestId);
        var cashierReport = await CashierReportAsync();
        Assert.Equal(20m, cashierReport.Summary.ConfirmedBasePaidToCashier);
        Assert.Equal(20m, Assert.Single(cashierReport.PendingEntryPayments).Amount);

        var settlement = await fixture.SendAsync(new CollectEnterTicketsCommand(), seed.EntryGate, seed.Supervisor, "Supervisor");
        settlement.ThrowIfFailed();
        Assert.Contains(settlement.Value.Tickets, item => item.Source == "PendingEntryPayment" && item.OriginalPrice == 20m);
        var supervisorBefore = await SupervisorReportAsync();
        Assert.Equal(20m, Assert.Single(supervisorBefore.SettledPendingEntryPayments).Amount);

        await SetPricingModeAsync(fixture, PriceType.Exit);
        await using (var db = fixture.OpenDb())
        {
            await db.Set<PricingScheme>().Where(x => x.Id == tariff.Id).ExecuteUpdateAsync(x => x.SetProperty(t => t.Salary, 55m));
        }
        var attempt = new { attemptRequestId = Guid.NewGuid() };
        using var retry = await cashier.PostAsJsonAsync(attemptPath, attempt);
        Assert.True(retry.StatusCode == HttpStatusCode.Accepted, await retry.Content.ReadAsStringAsync());
        var next = (await retry.Content.ReadFromJsonAsync<AddTicketCommandResponse>())!;
        Assert.NotEqual(first.CommandId, next.CommandId);
        Assert.Equal((first.EntryRequestId, 20m), (next.EntryRequestId, next.PaidAmount));
        var nextFrame = await ReadFrameAsync(frames.Reader);
        await fixture.WaitForStatusAsync(next.OperationId, GateOperationStatus.Published);
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(frame));
        await fixture.Logs.WaitForAsync(log => log.Contains("LateAckForTerminalOperation"));
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(nextFrame));
        await fixture.WaitForStatusAsync(next.OperationId, GateOperationStatus.Completed);
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(nextFrame));
        await fixture.Logs.WaitForAsync(log => log.Contains("Reason=Duplicate"));

        using var repeat = await SubmitAsync("PAID ENTRY");
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        var final = (await repeat.Content.ReadFromJsonAsync<AddTicketCommandResponse>())!;
        Assert.Equal((reservedId, originalDay, 20m, "Confirmed"), (final.TicketId!.Value, final.ValidExitDate!.Value, final.Price!.Value,
            final.EntryConfirmationStatus));
        Assert.Equal(await fixture.GetTicketQrAsync(reservedId), final.TicketInfo);
        Assert.NotEmpty(final.QrCode!);
        Assert.Equal(await cashier.GetStringAsync(statusPath.PathAndQuery), await cashier.GetStringAsync(recover));
        var retryReplay = (await (await cashier.PostAsJsonAsync(attemptPath, attempt)).Content.ReadFromJsonAsync<AddTicketCommandResponse>())!;
        Assert.Equal(final.TicketInfo, retryReplay.TicketInfo);
        var lateOpen = await fixture.SendAsync(new OpenGateCommand { OperationType = "Entry", TicketId = reservedId,
            ControllerId = EntranceController.ToString() }, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        Assert.True(lateOpen.IsFailure);
        Assert.False(frames.Reader.TryRead(out _));

        await using (var db = fixture.OpenDb())
        {
            var issued = await db.Set<Ticket>().SingleAsync(x => x.Id == reservedId);
            Assert.Equal((PriceType.Enter, BasePaymentStatus.Paid, seed.Supervisor, fixture.Clock.UtcNow),
                (issued.PricingModeSnapshot!.Value, issued.BasePaymentStatus, issued.CollectedBy!.Value, issued.EntryConfirmedAtUtc!.Value));
            Assert.Equal(1, await db.Set<TicketCollectionTransactionTicket>().CountAsync(x => x.SourceRecordId == reservedId));
        }
        Assert.True((await fixture.SendAsync(new CollectEnterTicketsCommand(), seed.EntryGate, seed.Supervisor, "Supervisor")).IsFailure);
        Assert.Equal(20m, (await CashierReportAsync()).Summary.ConfirmedBasePaidToCashier);
        var supervisorAfter = await SupervisorReportAsync();
        Assert.Empty(supervisorAfter.SettledPendingEntryPayments);
        Assert.Contains(supervisorAfter.ActiveTicketCollections, x => x.TicketId == reservedId);
        Assert.Equal(supervisorBefore.Summary.GrandTotalCollectionsAmount, supervisorAfter.Summary.GrandTotalCollectionsAmount);
        var exit = await fixture.SendAsync(new ValidateExitByVehicleNumberQuery("PAID ENTRY"), seed.ExitGate, seed.ExitCashier, "ExitCashier");
        Assert.Equal("OvernightPenaltyRequired", exit.Value.ReasonCode);
        Assert.Single(fixture.Notifications.Added);

        async Task<HttpResponseMessage> SubmitAsync(string vehicle)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(key.ToString()), "ClientRequestId");
            form.Add(new StringContent(vehicle), "VehicleNumber");
            form.Add(new StringContent(tariff.Id.ToString()), "PricingSchemaId");
            return await cashier.PostAsync("/api/Ticket/AddTicket", form);
        }

        async Task<EntranceCashierTicketsReportResponse> CashierReportAsync()
        {
            var report = await fixture.SendAsync(new GetEntranceCashierTicketsReportQuery
            {
                UserId = seed.EntryCashier, From = originalDay.ToDateTime(TimeOnly.MinValue), To = originalDay.ToDateTime(TimeOnly.MinValue)
            }, seed.EntryGate, seed.Supervisor, "Supervisor");
            report.ThrowIfFailed();
            return report.Value;
        }

        async Task<SupervisorCollectionsReportResponse> SupervisorReportAsync()
        {
            var report = await fixture.SendAsync(new GetSupervisorCollectionsReportQuery
            {
                SupervisorId = seed.Supervisor, From = fixture.Clock.LocalNow.Date, To = fixture.Clock.LocalNow.Date
            }, seed.EntryGate, seed.Supervisor, "Supervisor");
            report.ThrowIfFailed();
            return report.Value;
        }
    }

    [SqlBrokerFact]
    public async Task AcknowledgedEntrySurvivesDatabaseFailureAndRestartWithoutRepublishing()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, failNotifications: true);
        var seed = await fixture.SeedAsync(sameDay: true);
        await SetPricingModeAsync(fixture, PriceType.Exit);
        using var simulator = new MqttFactory().CreateMqttClient();
        var frames = Channel.CreateUnbounded<MqttApplicationMessage>();
        await SubscribeToCommandsAsync(simulator, fixture.Port, frames.Writer);
        await using (var db = fixture.OpenDb())
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [Tickets] ADD CONSTRAINT [TestBlockEntryTicket] CHECK ([VehicleNumber] <> 'BLOCKED ENTRY')");
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [GateOperations] ADD CONSTRAINT [TestBlockEntryAck] CHECK ([AckStatusCode] IS NULL)");
        }

        var request = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), VehicleNumber = "BLOCKED ENTRY" };
        var prepared = await fixture.SendAsync(request, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        prepared.ThrowIfFailed();
        var frame = await ReadFrameAsync(frames.Reader);
        await fixture.WaitForStatusAsync(prepared.Value.OperationId, GateOperationStatus.Published);
        var receivedAt = fixture.Clock.UtcNow;
        await PublishAckAsync(simulator, $"ack/network/{EntranceController}", MakeAck(frame));
        await fixture.Logs.WaitForAsync(log => log.Contains("Hardware ACK persistence attempt failed"));
        await using (var db = fixture.OpenDb())
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [GateOperations] DROP CONSTRAINT [TestBlockEntryAck]");
        await fixture.WaitForStatusAsync(prepared.Value.OperationId, GateOperationStatus.Acknowledged);
        await fixture.Logs.WaitForAsync(log => log.Contains("Gate transition Complete failed"));
        await using (var db = fixture.OpenDb())
        {
            var entry = await db.PendingEntryRequests.SingleAsync();
            Assert.Equal(EntryRequestStatus.Acknowledged, entry.Status);
            var blocked = await fixture.SendAsync(request with { ClientRequestId = Guid.NewGuid(), VehicleNumber = "blockedEntry" },
                seed.EntryGate, seed.EntryCashier, "EntranceCashier");
            Assert.Contains(blocked.Errors, e => e.Code == "EntryResourceReserved");
            Assert.True(entry.ResourcesReserved);
            var gate = await db.Set<GateOperation>().SingleAsync();
            Assert.Null(gate.ReservedControllerId);
            Assert.Equal(receivedAt, gate.AcknowledgedAtUtc);
            Assert.False(await db.Set<Ticket>().AnyAsync(x => x.Id == entry.TicketId));
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE [Tickets] DROP CONSTRAINT [TestBlockEntryTicket]");
        }
        Assert.Empty(fixture.Notifications.Added);
        await fixture.RestartAsync();
        await fixture.WaitForStatusAsync(prepared.Value.OperationId, GateOperationStatus.Completed);
        var final = await fixture.SendAsync(request, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        final.ThrowIfFailed();
        Assert.True(final.Value.TicketIssued);
        Assert.Equal(prepared.Value.CommandId, final.Value.CommandId);
        await fixture.Logs.WaitForAsync(log => log.Contains("Post-commit notification failed"));
        Assert.False(frames.Reader.TryRead(out _));
        await using var verify = fixture.OpenDb();
        Assert.Single(await verify.Set<GateOperation>().ToListAsync());
        Assert.Single(await verify.Set<Ticket>().Where(x => x.VehicleNumber == request.VehicleNumber).ToListAsync());
    }

    [SqlFact]
    public async Task VehicleNumberSubscriberReservationIsExclusiveAcrossGatesAndRetryRechecksEligibility()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, brokerPort: 1, recoveryIntervalSeconds: 60);
        var seed = await fixture.SeedAsync(sameDay: true);
        Guid otherGate;
        Guid membership;
        await using (var db = fixture.OpenDb())
        {
            var gate = ParkingGate.Create(3, GateType.Entrance, (await db.Set<ParkingSystemConfiguration>().SingleAsync()).Id,
                controlIp: "54322");
            var pricing = PricingScheme.CreateSubscription("Entry membership", DurationType.Days, null, null, 30, 10, null);
            var subscriber = ParkingMemberships.Create("Subscriber", "100", "12345", "CAR\t1", "9234", pricing,
                fixture.Clock.LocalNow.AddDays(-1), fixture.Clock.LocalNow.AddMinutes(1));
            db.AddRange(gate, subscriber);
            await db.SaveChangesAsync();
            otherGate = gate.Id;
            membership = subscriber.Id;
        }
        var request = new AddTicketCommand { ClientRequestId = Guid.NewGuid(), IsSubscriber = true, CardNumber = "9234", VehicleNumber = "CAR1" };
        var candidates = new[]
        {
            (Gate: seed.EntryGate, Request: request),
            (Gate: otherGate, Request: request with { ClientRequestId = Guid.NewGuid(), VehicleNumber = "c\u00A0a r1" })
        };
        var results = await Task.WhenAll(candidates.Select(x => fixture.SendAsync(x.Request, x.Gate, seed.EntryCashier, "EntranceCashier")));
        var won = Assert.Single(results, x => x.IsSuccess).Value;
        var winner = candidates[Array.FindIndex(results, x => x.IsSuccess)].Gate;
        var controller = winner == seed.EntryGate ? EntranceController : (ushort)54322;
        var winningRequest = Assert.Single(candidates, x => x.Gate == winner).Request;
        var replay = await fixture.SendAsync(winningRequest with { VehicleNumber = "C A R 1" },
            winner, seed.EntryCashier, "EntranceCashier");
        Assert.Contains(replay.Errors, x => x.Code == "EntryClientRequestConflict");

        var dispatch = await fixture.SendAsync(new AdvanceGateOperation(won.OperationId, GateTransition.Dispatch),
            winner, seed.EntryCashier, "EntranceCashier");
        dispatch.ThrowIfFailed();
        var failed = await fixture.SendAsync(new RecordGateAcknowledgment(new GateAck(controller, ulong.Parse(won.CommandId), 2)),
            winner, seed.EntryCashier, "EntranceCashier");
        failed.ThrowIfFailed();
        Assert.Equal("GateBusy", failed.Value.Operation?.ReasonCode);
        time.Advance(TimeSpan.FromMinutes(1));
        var retry = await fixture.SendAsync(new RetryEntryRequest(won.EntryRequestId, Guid.NewGuid()), winner, seed.EntryCashier, "EntranceCashier");
        Assert.Contains(retry.Errors, x => x.Code == "Subscriber.Card.InvalidDate");
        await using (var db = fixture.OpenDb())
        {
            Assert.False((await db.PendingEntryRequests.SingleAsync()).ResourcesReserved);
            Assert.False(await db.Set<Ticket>().AnyAsync(x => x.IsSubscriber));
            var subscriber = (await db.Set<ParkingMemberships>().FindAsync(membership))!;
            subscriber.UpdateEndDate(fixture.Clock.LocalNow.AddSeconds(1));
            await db.SaveChangesAsync();
        }
        var accepted = await fixture.SendAsync(new RetryEntryRequest(won.EntryRequestId, Guid.NewGuid()), winner, seed.EntryCashier, "EntranceCashier");
        accepted.ThrowIfFailed();
        time.Advance(TimeSpan.FromSeconds(1));
        var ticket = await AcknowledgeEntryInDatabaseAsync(fixture, seed with { EntryGate = winner }, accepted.Value, controller);
        Assert.True(ticket.IsSubscriber);
        Assert.Equal(0m, ticket.Price);
        Assert.False(ticket.PaymentConfirmed);
        Assert.Empty(ticket.QrCode!);
    }

    [SqlFact]
    public async Task ConcurrentReplayAndFailedAttemptsKeepOneStagedImageUntilIssuance()
    {
        var time = EntranceTime();
        await using var fixture = await Fixture.StartAsync(time, brokerPort: 1, recoveryIntervalSeconds: 60);
        var seed = await fixture.SeedAsync(sameDay: true);
        await SetPricingModeAsync(fixture, PriceType.Exit);
        await using (var db = fixture.OpenDb())
        {
            var gate = (await db.Set<ParkingGate>().FindAsync(seed.EntryGate))!;
            gate.SetScanner(true);
            await db.SaveChangesAsync();
        }

        var key = Guid.NewGuid();
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aD1sAAAAASUVORK5CYII=");
        var noScan = await fixture.SendAsync(new AddTicketCommand { ClientRequestId = key }, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        Assert.Contains(noScan.Errors, x => x.Code == "ScannerPhoto.RequiredForScannerGate");

        async Task<AddTicketCommandResponse> SendAsync()
        {
            using var stream = new MemoryStream(png);
            var request = new AddTicketCommand { ClientRequestId = key, ScannerPhoto = new FormFile(stream, 0, png.Length, "scannerPhoto", "scan.png") };
            var result = await fixture.SendAsync(request, seed.EntryGate, seed.EntryCashier, "EntranceCashier");
            result.ThrowIfFailed();
            return result.Value;
        }

        var replays = await Task.WhenAll(SendAsync(), SendAsync());
        var current = replays[0];
        Assert.Equal(current.OperationId, replays[1].OperationId);
        string image;
        await using (var db = fixture.OpenDb())
            image = (await db.PendingEntryAttachments.SingleAsync()).Path;
        Assert.True(Guid.TryParse(Path.GetFileNameWithoutExtension(image), out _));
        var mediaPath = Path.Combine("wwwroot", "Media", NPark.Domain.FileNames.FileNames.TicketAttachments, image);
        try
        {
            Assert.True(File.Exists(mediaPath));
            foreach (var expected in new[] { "GateDispatchTimeout", "GateDeliveryUnknown", "GateExecutionFailed", "GateRejected" })
            {
                var operationId = current.OperationId;
                if (expected == "GateDispatchTimeout")
                {
                    time.Advance(TimeSpan.FromMinutes(1));
                    (await fixture.SendAsync(new AdvanceGateOperation(operationId, GateTransition.CheckTimeout), seed.EntryGate,
                        seed.EntryCashier, "EntranceCashier")).ThrowIfFailed();
                }
                else
                {
                    (await fixture.SendAsync(new AdvanceGateOperation(operationId, GateTransition.Dispatch), seed.EntryGate,
                        seed.EntryCashier, "EntranceCashier")).ThrowIfFailed();
                    if (expected == "GateDeliveryUnknown")
                        (await fixture.SendAsync(new AdvanceGateOperation(operationId, GateTransition.DeliveryUnknown), seed.EntryGate,
                            seed.EntryCashier, "EntranceCashier")).ThrowIfFailed();
                    else
                        (await fixture.SendAsync(new RecordGateAcknowledgment(new GateAck(EntranceController, ulong.Parse(current.CommandId),
                            expected == "GateRejected" ? (byte)3 : (byte)1)), seed.EntryGate, seed.EntryCashier, "EntranceCashier")).ThrowIfFailed();
                }

                using var admissionAdmin = await DashboardAdmin(fixture);
                Assert.Equal(0, Total(await ReadDashboard(admissionAdmin, "gate-operations?view=ReservedEntries")));
                var status = await SendAsync();
                Assert.Equal((operationId, expected, false), (status.OperationId, status.ReasonCode, status.TicketIssued));
                Assert.True(File.Exists(mediaPath));
                await using (var db = fixture.OpenDb())
                    Assert.Equal(1, await db.Set<Ticket>().CountAsync());
                var next = await fixture.SendAsync(new RetryEntryRequest(current.EntryRequestId, Guid.NewGuid()), seed.EntryGate,
                    seed.EntryCashier, "EntranceCashier");
                next.ThrowIfFailed();
                current = next.Value;
                Assert.Equal(1, Total(await ReadDashboard(admissionAdmin, "gate-operations?view=ReservedEntries")));
            }

            var ticket = await AcknowledgeEntryInDatabaseAsync(fixture, seed, current);
            await using var verify = fixture.OpenDb();
            Assert.Equal(image, (await verify.Set<TicketAttachment>().SingleAsync(x => x.TicketId == ticket.TicketId)).FilePath);
            Assert.Equal(5, await verify.Set<GateOperation>().CountAsync());
        }
        finally
        {
            File.Delete(mediaPath);
        }
    }

    [SqlFact]
    public async Task EntryMigrationPreservesLegacyPendingTicketsAndGuardsRollbackAfterUse()
    {
        const string pricing = "20261201132947_SeparatePricingSchemeTypes";
        await using var fixture = await Fixture.StartAsync(recoveryIntervalSeconds: 60);
        var seed = await fixture.SeedAsync(sameDay: true);
        var legacy = await fixture.CreateTicketAsync(seed, 25, confirmEntry: false);
        await using var db = fixture.OpenDb();
        var migrations = db.GetService<IMigrator>();
        await migrations.MigrateAsync(pricing);
        await migrations.MigrateAsync();
        var preserved = await db.Set<Ticket>().AsNoTracking().SingleAsync(x => x.Id == legacy.Id);
        Assert.Equal((legacy.Price, legacy.EntryConfirmationStatus, legacy.BasePaymentStatus, legacy.StartDate, legacy.UniqueCode),
            (preserved.Price, preserved.EntryConfirmationStatus, preserved.BasePaymentStatus, preserved.StartDate, preserved.UniqueCode));
        await SetPricingModeAsync(fixture, PriceType.Exit);
        var prepared = await fixture.SendAsync(new AddTicketCommand { ClientRequestId = Guid.NewGuid() },
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        prepared.ThrowIfFailed();
        var rollback = await Assert.ThrowsAsync<SqlException>(() => migrations.MigrateAsync(pricing));
        Assert.Equal(51000, rollback.Number);
        Assert.Single(await db.PendingEntryRequests.ToListAsync());
    }

    private static async Task<AddTicketCommandResponse> AcknowledgeEntryInDatabaseAsync(Fixture fixture, Seed seed,
        AddTicketCommandResponse prepared, ushort controller = EntranceController)
    {
        var claim = await fixture.SendAsync(new AdvanceGateOperation(prepared.OperationId, GateTransition.Dispatch),
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        claim.ThrowIfFailed();
        Assert.NotNull(claim.Value.Operation);
        var ack = await fixture.SendAsync(new RecordGateAcknowledgment(new GateAck(controller, ulong.Parse(prepared.CommandId), 0)),
            seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        ack.ThrowIfFailed();
        Assert.Equal("Acknowledged", ack.Value.Operation?.Status);
        var completion = new AdvanceGateOperation(prepared.OperationId, GateTransition.Complete);
        var results = await Task.WhenAll(
            fixture.SendAsync(completion, seed.EntryGate, seed.EntryCashier, "EntranceCashier"),
            fixture.SendAsync(completion, seed.EntryGate, seed.EntryCashier, "EntranceCashier"));
        Assert.Single(results, x => x.IsSuccess && x.Value.Operation?.Status == "Completed");
        var final = await fixture.SendAsync(new GetEntryRequest(prepared.EntryRequestId), seed.EntryGate, seed.EntryCashier, "EntranceCashier");
        final.ThrowIfFailed();
        return final.Value;
    }
}
