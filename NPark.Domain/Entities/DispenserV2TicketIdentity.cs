namespace NPark.Domain.Entities;

// Historical values only. Neither ticket archival nor a gate reassignment changes this issuance.
public sealed class DispenserV2TicketIdentity
{
    private byte[] _originalQrBytes = null!;
    private DispenserV2TicketIdentity() { }

    public DispenserV2TicketIdentity(Guid ticketId, int parkingId, Guid gateId, int controllerId, byte hardwareGateId,
        uint ticketSequence, byte[] originalQrBytes, DateTime entryUtc, DateTime receivedAtUtc, Guid hardwareEventId)
    {
        if (ticketId == Guid.Empty || gateId == Guid.Empty || hardwareEventId == Guid.Empty ||
            parkingId <= 0 || controllerId is < 1 or > ushort.MaxValue || hardwareGateId == 0 || ticketSequence == 0)
            throw new ArgumentException("Invalid dispenser ticket identity.");
        if (originalQrBytes is not { Length: 13 })
            throw new ArgumentException("A V2 QR must contain exactly 13 bytes.", nameof(originalQrBytes));

        TicketId = ticketId;
        ParkingSystemConfigurationId = parkingId;
        GateId = gateId;
        ControllerId = controllerId;
        HardwareGateId = hardwareGateId;
        TicketSequence = ticketSequence;
        _originalQrBytes = originalQrBytes.ToArray();
        EntryUtc = entryUtc;
        ReceivedAtUtc = receivedAtUtc;
        HardwareEventId = hardwareEventId;
    }

    public bool Matches(ParkingHardwareEvent hardware, uint sequence, ReadOnlySpan<byte> qr) =>
        hardware.ProcessingStatus == ParkingEventProcessingStatus.Completed && hardware.Id == HardwareEventId &&
        hardware.TicketId == TicketId && hardware.GateId == GateId && hardware.ControllerId == ControllerId &&
        hardware.Lane == HardwareGateId && hardware.HardwareOccurredAtUtc == EntryUtc &&
        sequence == TicketSequence && qr.SequenceEqual(_originalQrBytes);

    public long Id { get; private set; }
    public Guid TicketId { get; private set; }
    public int ParkingSystemConfigurationId { get; private set; }
    public Guid GateId { get; private set; }
    public int ControllerId { get; private set; }
    public byte HardwareGateId { get; private set; }
    public long TicketSequence { get; private set; }
    public byte[] OriginalQrBytes => _originalQrBytes.ToArray();
    public DateTime EntryUtc { get; private set; }
    public DateTime ReceivedAtUtc { get; private set; }
    public Guid HardwareEventId { get; private set; }
}
