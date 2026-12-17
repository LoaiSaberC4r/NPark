namespace NPark.Application.Options;

public sealed class LprExitOptions
{
    public string AutomationMode { get; set; } = "Backend";
    public int DuplicateCaptureWindowSeconds { get; set; } = 5;
    public bool Backend => AutomationMode == "Backend";
    public bool Valid(GateOperationOptions gates) => DuplicateCaptureWindowSeconds is >= 1 and <= 3600 &&
        (AutomationMode == "Frontend" || Backend && gates.EnableExitGateMqtt);
}

public sealed class LprDeviceOptions
{
    public LprDevice[] Devices { get; set; } = [];
}

public sealed class LprDevice
{
    public string Id { get; set; } = "";
    public Guid GateId { get; set; }
    public int ParkingSystemConfigurationId { get; set; }
    public bool Enabled { get; set; }
    public string[] KeyHashes { get; set; } = [];
}
