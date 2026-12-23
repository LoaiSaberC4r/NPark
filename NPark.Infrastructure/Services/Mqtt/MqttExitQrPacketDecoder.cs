using System.Buffers.Binary;
using System.Text;
using NPark.Application.Abstraction;
using NPark.Application.Services;

namespace BuildingBlock.Infrastracture.Service;

public sealed class MqttExitQrPacketDecoder : IMqttExitQrPacketDecoder
{
    public MqttExitQrPacketDecodeResult Decode(byte[] payloadBytes)
    {
        if (payloadBytes is not { Length: > 0 })
            return Fail("EmptyPayload", "MQTT payload is empty.");

        if (payloadBytes[0] == 0x7B && payloadBytes[^1] == 0x7D)
            return DecodeFrame(payloadBytes);

        var text = Encoding.ASCII.GetString(payloadBytes).TrimEnd('\r', '\n');
        if (ReadText(text) is { } direct)
            return Success(payloadBytes, Encoding.ASCII.GetBytes(text), direct, null);

        // The outer transport may itself be a hex dump of one complete frame.
        var hex = NormalizeLegacy(text);
        if (hex.Length >= 12 && hex.Length % 2 == 0 && hex.All(char.IsAsciiHexDigit))
            return DecodeFrame(Convert.FromHexString(hex));
        return Fail("UnsupportedPayload", "Expected QR text or a framed QR packet.");
    }

    private static MqttExitQrPacketDecodeResult DecodeFrame(byte[] frame)
    {
        if (frame.Length < 6 || frame[0] != 0x7B || frame[^1] != 0x7D)
            return Fail("MalformedFrame", "Invalid frame length or delimiters.");
        if (frame[3] != 0xBD)
            return Fail("InvalidConstantByte", "Expected QR packet constant BD.");
        var controller = BinaryPrimitives.ReadUInt16BigEndian(frame.AsSpan(1));
        if (controller == 0)
            return Fail("InvalidController", "The exit controller must be nonzero.");

        // Binary data can contain delimiters, CR or LF. Never trim or split it.
        var data = frame[4..^1];
        var qr = data.Length is 5 or DispenserV2QrCodec.Length
            ? Convert.ToHexString(data)
            : ReadText(Encoding.ASCII.GetString(data).TrimEnd('\r', '\n'));
        if (qr == null || qr.Length == 26 && !DispenserV2QrCodec.TryDecode(qr, out _))
            return Fail("UnsupportedQrData", "Expected a legacy or V2 QR.");
        return Success(frame, data, qr, controller);
    }

    private static string? ReadText(string text)
    {
        if (text.Length == 26)
            return DispenserV2QrCodec.TryDecode(text, out _) ? text : null;
        var legacy = NormalizeLegacy(text);
        return legacy.Length == 10 && legacy.All(char.IsAsciiHexDigit) ? legacy : null;
    }

    private static string NormalizeLegacy(string text) =>
        text.Trim().Trim('"').Replace(" ", "").Replace("-", "").Replace(":", "")
            .Replace("0x", "", StringComparison.OrdinalIgnoreCase).ToUpperInvariant();

    private static MqttExitQrPacketDecodeResult Success(byte[] frame, byte[] data, string qr, ushort? controller) => new()
    {
        IsSuccess = true,
        RawFrameHex = Convert.ToHexString(frame),
        HasControllerId = controller.HasValue,
        ControllerId = controller,
        ControllerIdHex = controller?.ToString("X4") ?? string.Empty,
        MyDataHex = Convert.ToHexString(data),
        ActualQrHex = qr,
        QrString = qr
    };

    private static MqttExitQrPacketDecodeResult Fail(string code, string message) => new()
    {
        ErrorCode = "Mqtt.ExitQr." + code,
        ErrorMessage = message
    };
}
