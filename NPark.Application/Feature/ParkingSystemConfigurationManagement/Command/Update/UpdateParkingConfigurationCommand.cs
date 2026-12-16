using BuildingBlock.Application.Abstraction;
using NPark.Domain.Enums;

namespace NPark.Application.Feature.ParkingSystemConfigurationManagement.Command.Update
{
    public class UpdateParkingConfigurationCommand : ITransactionalCommand
    {
        public int EntryGatesCount { get; set; }
        public int ExitGatesCount { get; set; }
        public int? AllowedParkingSlots { get; set; }

        public PriceType PriceType { get; set; }
        public int? gracePeriodMinutes { get; set; }

        public VehiclePassengerData VehiclePassengerData { get; set; }
        public PrintType PrintType { get; set; } = PrintType.Both;

        public bool DateTimeFlag { get; set; }
        public bool TicketIdFlag { get; set; }
        public bool FeesFlag { get; set; }

        // Deprecated. Accepted for compatibility and ignored.
        public Guid? PricingSchemaId { get; set; }

        public List<GateInfo> EntryGates { get; set; } = new();
        public List<GateInfo> ExitGates { get; set; } = new();
    }

    public record GateInfo
    {
        public bool? HasScanner { get; set; }
        public Guid? GateId { get; set; }

        public int GateNumber { get; set; }

        public string? LprIp { get; set; } = string.Empty;
        public string? PcIp { get; set; } = string.Empty;
        public string? ControlIp { get; set; } = string.Empty;

        public ONVIFCameraSettingDto? ONVIFCameraSetting { get; set; }

        public bool IsAssigned { get; set; }
        public Guid? AssignedTo { get; set; }

        public bool HasQrPrinterName { get; set; }
        public string? QrPrinterName { get; set; }

        public bool HasReceiptPrinterName { get; set; }
        public string? ReceiptPrinterName { get; set; }
    }

    public record ONVIFCameraSettingDto
    {
        public string UrlRequest { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }
}