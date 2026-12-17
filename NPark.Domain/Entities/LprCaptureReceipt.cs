namespace NPark.Domain.Entities;

// This identity outlives the live capture and its transfer to LprCapturesArchive.
public sealed class LprCaptureReceipt
{
    private LprCaptureReceipt() { }

    public LprCaptureReceipt(LprCapture capture, string device, Guid? externalId, string plateHash,
        int parkingId, string mode)
    {
        CaptureId = capture.Id;
        DeviceId = device;
        ExternalId = externalId;
        GateId = capture.GateId;
        ControllerId = capture.ControllerId;
        ParkingId = parkingId;
        PlateHash = plateHash;
        ReceivedAtUtc = capture.CapturedAtUtc;
        Mode = mode;
    }

    public Guid CaptureId { get; private set; }
    public string DeviceId { get; private set; } = null!;
    public Guid? ExternalId { get; private set; }
    public Guid GateId { get; private set; }
    public int ParkingId { get; private set; }
    public int? ControllerId { get; private set; }
    public string PlateHash { get; private set; } = null!;
    public DateTime ReceivedAtUtc { get; private set; }
    public string Mode { get; private set; } = null!;
    public string Disposition { get; private set; } = "FrontendAccepted";
    public string? ReasonCode { get; private set; }
    public Guid? TicketId { get; private set; }
    public Guid? OperationId { get; private set; }
    public Guid? DuplicateOf { get; private set; }
    public DateTime? LastReplayAtUtc { get; private set; }

    public void Replay(DateTime utc) => LastReplayAtUtc = utc;

    public void Record(string disposition, Guid? ticketId, string? reason = null,
        Guid? operationId = null, Guid? duplicateOf = null)
    {
        Disposition = disposition;
        TicketId = ticketId;
        ReasonCode = reason;
        OperationId = operationId;
        DuplicateOf = duplicateOf;
    }
}
