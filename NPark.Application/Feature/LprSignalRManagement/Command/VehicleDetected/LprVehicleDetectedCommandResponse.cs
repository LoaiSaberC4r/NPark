namespace NPark.Application.Feature.LprSignalRManagement.Command.VehicleDetected
{
    public sealed record LprVehicleDetectedCommandResponse
    {
        public Guid? CaptureId { get; init; }
        public Guid? DuplicateOf { get; init; }
        public string AutomationMode { get; init; } = string.Empty;
        public string Disposition { get; init; } = string.Empty;
        public string? ReasonCode { get; init; }
        public Guid? TicketId { get; init; }
        public NPark.Application.Services.GateOperationResponse? Operation { get; init; }
        public Guid GateId { get; init; }
        public string VehicleNumberKey { get; init; } = string.Empty;
        public string VehicleNumber { get; init; } = string.Empty;
    }
}