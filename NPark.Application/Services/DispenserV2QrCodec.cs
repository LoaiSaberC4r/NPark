using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace NPark.Application.Services;

public readonly record struct DispenserV2QrPayload(uint TicketSequence, ushort ControllerId, byte HardwareGateId,
    uint EntryEpoch, byte[] OriginalQrBytes)
{
    public DateTime EntryUtc => DateTimeOffset.FromUnixTimeSeconds(EntryEpoch).UtcDateTime;
}

public static class DispenserV2QrCodec
{
    public const int Length = 13;

    public static bool TryDecode(string hex, out DispenserV2QrPayload payload)
    {
        payload = default;
        return hex is { Length: Length * 2 } && hex.All(char.IsAsciiHexDigitUpper) &&
            TryDecode(Convert.FromHexString(hex), out payload);
    }

    public static bool TryDecode(ReadOnlySpan<byte> bytes, out DispenserV2QrPayload payload)
    {
        payload = default;
        if (bytes.Length != Length || bytes[5] != 2 || bytes[8] == 0)
            return false;
        var sequence = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        var controller = BinaryPrimitives.ReadUInt16BigEndian(bytes[6..]);
        if (sequence == 0 || controller == 0 || bytes[4] != VerificationByte(bytes[..4]))
            return false;
        payload = new(sequence, controller, bytes[8], BinaryPrimitives.ReadUInt32BigEndian(bytes[9..]), bytes.ToArray());
        return true;
    }

    // The controller checks only the sequence. All metadata must also match the recorded issuance.
    private static byte VerificationByte(ReadOnlySpan<byte> sequence)
    {
        uint sum = 0;
        foreach (var value in sequence)
            sum += value;
        Span<byte> input = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(input, BitOperations.RotateLeft((sum * 12345u) ^ 0xAAu, 3));
        return SHA256.HashData(input)[0];
    }
}
