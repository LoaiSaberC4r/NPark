using BuildingBlock.Application.Repositories;
using BuildingBlock.Domain.Results;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NPark.Application.Abstraction;
using NPark.Application.Feature.TicketsManagement.Command.RegisterDispenserV2Ticket;
using NPark.Application.Options;
using NPark.Application.Services;
using NPark.Application.Shared.Dto;
using NPark.Domain.Entities;

namespace NPark.Infrastructure.Services.Mqtt;

internal sealed class ParkingEventStorage(IServiceScopeFactory scopes, IMqttPublisher publisher,
    IOptions<AutomaticVisitorEntryOptions> entryOptions, TimeProvider time, ILogger<ParkingEventStorage> logger)
{
    public async Task StoreAndAcknowledgeAsync(ParkingEventPacket packet, byte[] payload, DateTime receivedAtUtc,
        CancellationToken ct)
    {
        using var logging = logger.BeginScope(new Dictionary<string, object>
        {
            ["ControllerId"] = packet.ControllerId,
            ["EventId"] = Convert.ToHexString(packet.EventId),
            ["ReceivedAtUtc"] = receivedAtUtc
        });

        ParkingHardwareEvent stored;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NParkDBContext>();
            var existing = await FindAsync(db, packet, ct);
            if (existing is null)
            {
                var clock = scope.ServiceProvider.GetRequiredService<ParkingBusinessClock>();
                stored = new ParkingHardwareEvent(packet.ControllerId, packet.EventId, packet.Schema, packet.Lane,
                    packet.Outcome, packet.Flags, packet.CardNumber, packet.RawTimestamp,
                    DecodeHardwareTime(packet, clock), receivedAtUtc, payload);
                if (packet.Schema == 3)
                {
                    // Pin the receipt-time mapping across a crash or disabled processing. Registration
                    // rechecks it under the mapping lock. Replays above never consult a new mapping.
                    var gate = await GateOperationService.ResolveEntranceAsync(
                        scope.ServiceProvider.GetRequiredService<IUnitOfWork>(), packet.ControllerId, ct);
                    if (gate == null || gate.GateNumber != packet.Lane)
                    {
                        var reason = gate == null ? "EntranceControllerNotMapped" : "DispenserV2ControllerMappingConflict";
                        stored.Finish(ParkingEventProcessingStatus.Rejected, reason, clock.UtcNow);
                        logger.LogWarning("V2 mapping rejected. HardwareEventId={HardwareEventId}, ControllerId={ControllerId}, " +
                            "HardwareGateId={HardwareGateId}, FailureReasonCode={FailureReasonCode}",
                            stored.Id, packet.ControllerId, packet.Lane, reason);
                    }
                    else
                        stored.ResolveGate(gate.Id);
                }
                else if (!entryOptions.Value.Enabled)
                    stored.Finish(ParkingEventProcessingStatus.Ignored, "AutomaticVisitorEntryDisabled", clock.UtcNow);

                db.ParkingHardwareEvents.Add(stored);
                await db.SaveChangesAsync(ct);
                logger.LogInformation("Parking event stored. EventRecordId={EventRecordId}, Schema={Schema}, " +
                    "Lane={Lane}, Outcome={Outcome}, Flags={Flags}, ProcessingStatus={ProcessingStatus}",
                    stored.Id, stored.Schema, stored.Lane, stored.Outcome, stored.Flags, stored.ProcessingStatus);
            }
            else
            {
                stored = existing;
            }
        }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 })
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NParkDBContext>();
            stored = await FindAsync(db, packet, ct) ?? throw new InvalidOperationException(
                "The conflicting parking event was not found after the insert failed.", error);
        }

        if (!stored.RawPayload.AsSpan().SequenceEqual(payload))
        {
            logger.LogWarning("Parking event ID has a conflicting payload. EventRecordId={EventRecordId}, ReasonCode={ReasonCode}",
                stored.Id, "ParkingEventPayloadConflict");
            return;
        }
        if (stored.StorageAckSentAtUtc.HasValue || stored.ReceivedAtUtc.Ticks != receivedAtUtc.Ticks)
            logger.LogDebug("Duplicate parking event. EventRecordId={EventRecordId}", stored.Id);

        if (packet.Schema == 3)
        {
            logger.LogInformation("V2 paper event received. HardwareEventId={HardwareEventId}, HardwareGateId={HardwareGateId}, " +
                "TicketSequence={TicketSequence}, EntryUtc={EntryUtc}", stored.Id, packet.Lane,
                packet.PaperTicket?.TicketSequence, stored.HardwareOccurredAtUtc);
            if (stored.ProcessingStatus == ParkingEventProcessingStatus.Received && stored.RetryAfterUtc > time.GetUtcNow().UtcDateTime)
                return;
        }
        await AcknowledgeAsync(stored, ct);
    }

    public async Task AcknowledgeAsync(ParkingHardwareEvent stored, CancellationToken ct)
    {
        if (stored.Schema != 3)
        {
            await PublishAckAsync(stored, ct);
            return;
        }

        TicketAddedNotification? added = null;
        if (stored.ProcessingStatus == ParkingEventProcessingStatus.Received && entryOptions.Value.Enabled)
        {
            var registration = await RegisterAsync(stored.Id, ct);
            if (registration.Rejection != null)
                return;
            added = registration.Added;
        }
        else if (stored.ProcessingStatus != ParkingEventProcessingStatus.Completed)
            return;

        // Re-read committed evidence after the pipeline has committed or resolved an uncertain commit.
        // No dependency on the active Ticket row, which might already have been archived.
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NParkDBContext>();
        var committed = await db.ParkingHardwareEvents.AsNoTracking().SingleAsync(x => x.Id == stored.Id, ct);
        var identity = await db.DispenserV2TicketIdentities.AsNoTracking().SingleOrDefaultAsync(x => x.HardwareEventId == stored.Id, ct);
        if (identity == null || !committed.RawPayload.AsSpan().SequenceEqual(stored.RawPayload) ||
            !ParkingEventPacketCodec.TryReadPaperTicket(committed, out var qr) ||
            !identity.Matches(committed, qr.TicketSequence, qr.OriginalQrBytes))
            throw new InvalidOperationException("DispenserV2IdentityConflict");

        logger.LogInformation("V2 {Outcome}. HardwareEventId={HardwareEventId}, TicketId={TicketId}, " +
            "ParkingSystemConfigurationId={ParkingSystemConfigurationId}, GateId={GateId}, TicketSequence={TicketSequence}",
            added == null ? "duplicate event" : "ticket registered", stored.Id, identity.TicketId,
            identity.ParkingSystemConfigurationId, identity.GateId, identity.TicketSequence);
        try
        {
            await PublishAckAsync(committed, ct);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(error, "V2 storage ACK publication or timestamp persistence failed. HardwareEventId={HardwareEventId}", stored.Id);
            throw;
        }
        finally
        {
            if (added != null)
            {
                try
                {
                    var realtime = scope.ServiceProvider.GetRequiredService<IRealtimeNotifier>();
                    await realtime.NotifyTicketAddedAsync(added).WaitAsync(TimeSpan.FromSeconds(1), ct);
                    await realtime.InvalidateAsync(added.GateId, balance: false, tickets: true).WaitAsync(TimeSpan.FromSeconds(1), ct);
                }
                catch (Exception error) when (!ct.IsCancellationRequested)
                {
                    logger.LogWarning(error, "V2 post-commit notification failed. TicketId={TicketId}", added.TicketId);
                }
            }
        }
    }

    private async Task<DispenserRegistration> RegisterAsync(Guid id, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var result = await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(new RegisterDispenserV2TicketCommand(id), ct);
            if (result.IsSuccess)
                return result.Value;
            // The pipeline rolls back and maps SQL 2601/2627, deadlocks and rowversion conflicts.
            // A fresh scope rechecks the committed identity and reserves a new GUID if needed.
            if (attempt != 0 || !result.Errors.Any(x => x.Code == ErrorCodes.Common.Conflict))
                throw new InvalidOperationException(string.Join(",", result.Errors.Select(x => x.Code)));
            logger.LogWarning("V2 registration retry after conflict. HardwareEventId={HardwareEventId}", id);
        }
    }

    private async Task PublishAckAsync(ParkingHardwareEvent stored, CancellationToken ct)
    {
        var payload = ParkingEventPacketCodec.EncodeStorageAck(stored.RawPayload);
        var topic = ParkingEventPacketCodec.StorageAckTopic(stored.ControllerId);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(2));
        await publisher.PublishBytesAsync(topic, payload, new MqttPublishOptions(), budget.Token);
        if (stored.Schema == 3)
            logger.LogInformation("V2 storage ACK published. HardwareEventId={HardwareEventId}, ControllerId={ControllerId}",
                stored.Id, stored.ControllerId);
        logger.LogDebug("MQTT parking storage ACK published. Direction={Direction}, Topic={Topic}, PayloadLength={PayloadLength}, " +
            "PayloadHex={PayloadHex}, Qos={Qos}, Retain={Retain}, EventRecordId={EventRecordId}",
            "Outbound", topic, payload.Length, Convert.ToHexString(payload), 1, false, stored.Id);

        if (stored.StorageAckSentAtUtc is null)
        {
            var sentAt = time.GetUtcNow().UtcDateTime;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NParkDBContext>();
            await db.ParkingHardwareEvents.Where(x => x.Id == stored.Id && x.StorageAckSentAtUtc == null)
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.StorageAckSentAtUtc, sentAt), ct);
        }
    }

    private static Task<ParkingHardwareEvent?> FindAsync(NParkDBContext db, ParkingEventPacket packet, CancellationToken ct) =>
        db.ParkingHardwareEvents.AsNoTracking().SingleOrDefaultAsync(
            x => x.ControllerId == packet.ControllerId && x.EventId == packet.EventId, ct);

    private static DateTime? DecodeHardwareTime(ParkingEventPacket packet, ParkingBusinessClock clock)
    {
        if (packet.PaperTicket is { } qr)
            return qr.EntryUtc;

        if ((packet.Flags & 0x11) != 0x11 || packet.RawTimestamp == 0)
            return null;

        var local = DateTimeOffset.FromUnixTimeSeconds(packet.RawTimestamp).DateTime;
        return clock.TryConvertHardwareTime(local);
    }
}
