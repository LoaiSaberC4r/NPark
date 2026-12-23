using BuildingBlock.Application.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NPark.Application.Abstraction.Security;
using NPark.Domain.Entities;

namespace NPark.Application.Services;

internal sealed record TicketQrMatch(Ticket? Ticket = null, string? Failure = null, TicketArchive? Archive = null);

internal interface ITicketQrResolver
{
    Task<TicketQrMatch> ResolveAsync(byte[] bytes, int parkingId, CancellationToken ct);
    Task<string> PrintableAsync(Guid ticketId, byte[] uniquePart, CancellationToken ct);
}

internal sealed class TicketQrResolver(IDbContextProvider provider, IByteVerificationService verification,
    ILogger<TicketQrResolver> logger) : ITicketQrResolver
{
    public const string NotSynchronized = "DispenserV2TicketNotSynchronized";

    public async Task<TicketQrMatch> ResolveAsync(byte[] bytes, int parkingId, CancellationToken ct)
    {
        var db = provider.Context;
        var identities = db.Set<DispenserV2TicketIdentity>().AsNoTracking();
        var active = db.Set<Ticket>().AsNoTracking().Where(t => t.ParkingGate.ParkingSystemConfigurationId == parkingId);
        var archives = db.Set<TicketArchive>().AsNoTracking().Where(t => t.ParkingGate.ParkingSystemConfigurationId == parkingId);

        if (bytes.Length == DispenserV2QrCodec.Length)
        {
            if (!DispenserV2QrCodec.TryDecode(bytes, out var qr))
                return new(Failure: "QrCode.InvalidChecksum");

            var issued = await identities.Where(x => x.ParkingSystemConfigurationId == parkingId && x.OriginalQrBytes == bytes)
                .Select(x => new { x.TicketId, x.GateId }).SingleOrDefaultAsync(ct);
            if (issued == null)
            {
                logger.LogWarning("V2 QR not synchronized. ParkingSystemConfigurationId={ParkingSystemConfigurationId}, " +
                    "ControllerId={ControllerId}, HardwareGateId={HardwareGateId}, TicketSequence={TicketSequence}",
                    parkingId, qr.ControllerId, qr.HardwareGateId, qr.TicketSequence);
                return new(Failure: NotSynchronized);
            }
            active = active.Where(t => t.Id == issued.TicketId && t.GateId == issued.GateId);
            archives = archives.Where(t => t.Id == issued.TicketId && t.GateId == issued.GateId);
        }
        else
        {
            if (bytes.Length != 5)
                return new(Failure: "QrCode.InvalidBytes");
            if (!verification.VerifyByte5(bytes))
                return new(Failure: "QrCode.InvalidChecksum");

            // A V2 ticket retains its internal code for reports only. Never let it act as a second QR.
            var code = Convert.ToHexString(bytes.AsSpan(0, 4));
            active = active.Where(t => t.UniqueCode == code && !identities.Any(x => x.TicketId == t.Id));
            archives = archives.Where(t => t.UniqueCode == code && !identities.Any(x => x.TicketId == t.Id));
        }

        var tickets = await active.Take(2).ToListAsync(ct);
        if (tickets.Count > 1)
            return new(Failure: "AmbiguousTicket");
        if (tickets.Count == 1)
            return new(tickets[0]);

        var history = await archives.Take(2).ToListAsync(ct);
        return history.Count switch
        {
            0 => new(Failure: "TicketNotFound"),
            1 => new(Failure: "TicketArchived", Archive: history[0]),
            _ => new(Failure: "AmbiguousTicket")
        };
    }

    public async Task<string> PrintableAsync(Guid ticketId, byte[] uniquePart, CancellationToken ct)
    {
        var original = await provider.Context.Set<DispenserV2TicketIdentity>().AsNoTracking()
            .Where(x => x.TicketId == ticketId).Select(x => x.OriginalQrBytes).SingleOrDefaultAsync(ct);
        return Convert.ToHexString(original ?? [.. uniquePart, verification.GenerateComplexByte5FromGuid(uniquePart)]);
    }
}
