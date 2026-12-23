using System.Buffers.Binary;
using System.Text;
using BuildingBlock.Infrastracture.Service;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NPark.Application.Services;
using NPark.Domain.Entities;
using NPark.Infrastructure.Bootstrap;
using NPark.Infrastructure.Options;
using NPark.Infrastructure.Services;
using Xunit;

namespace NPark.Tests;

public sealed class DispenserV2ProtocolTests
{
    private const string Topic = "parking/v1/event/101";
    private const string Qr = "0000002AED020065016B2B9830";
    private const string Frame = "7B00656B2B98300000002A030101076B2B98300D" + Qr + "7D";

    [Fact]
    public void DispenserV2ExactFrameUtcAndApplicationAck()
    {
        var raw = Convert.FromHexString(Frame);
        Assert.True(ParkingEventPacketCodec.TryDecode(Topic, raw, out var packet, out var reason), reason);
        Assert.False(packet.IsVisitorCardPickup);
        Assert.Null(packet.CardNumber);
        var ticket = packet.PaperTicket!.Value;
        Assert.Equal(42u, ticket.TicketSequence);
        Assert.Equal(101, ticket.ControllerId);
        Assert.Equal(1, ticket.HardwareGateId);
        Assert.Equal(1798019120u, ticket.EntryEpoch);
        Assert.Equal(new DateTime(2026, 12, 23, 9, 45, 20, DateTimeKind.Utc), ticket.EntryUtc);
        Assert.Equal(Qr, Convert.ToHexString(ticket.OriginalQrBytes));
        Assert.Equal("7B00656B2B98300000002A007D", Convert.ToHexString(ParkingEventPacketCodec.EncodeStorageAck(raw)));
        Assert.Equal("7B00650102030405060708AEBEC1B17D", Convert.ToHexString(GatePacketCodec.EncodeOpen(101, 0x0102030405060708)));
    }

    [Theory]
    [InlineData("000000016B020065016B2BAA33", "AAAAAWsCAGUBayuqMw==")]
    [InlineData("0000000261020065016B2BAA48", "AAAAAmECAGUBayuqSA==")]
    public void DispenserV2ReceiptBytesArePreserved(string hex, string base64)
    {
        Assert.True(DispenserV2QrCodec.TryDecode(hex, out var payload));
        Assert.Equal(base64, Convert.ToBase64String(payload.OriginalQrBytes));
        Assert.False(DispenserV2QrCodec.TryDecode(hex.ToLowerInvariant(), out _));
        Assert.False(DispenserV2QrCodec.TryDecode(hex + "00", out _));
        Assert.False(DispenserV2QrCodec.TryDecode(hex[..25] + "Z", out _));
    }

    [Fact]
    public void DispenserV2RejectsEveryChangedByteAndWrongTopicOrLength()
    {
        var raw = Convert.FromHexString(Frame);
        for (var i = 0; i < raw.Length; i++)
        {
            var changed = raw.ToArray();
            changed[i] ^= 1;
            Assert.False(ParkingEventPacketCodec.TryDecode(Topic, changed, out _, out _), $"Offset {i}");
        }
        Assert.False(ParkingEventPacketCodec.TryDecode(Topic, raw[..^1], out _, out _));
        Assert.False(ParkingEventPacketCodec.TryDecode(Topic, [.. raw, 0x7D], out _, out _));
        Assert.False(ParkingEventPacketCodec.TryDecode(Topic + "1", raw, out _, out _));
        Assert.False(ParkingEventPacketCodec.TryDecode(Topic, Paper(101, 0, 0, 42), out _, out _));
        Assert.False(ParkingEventPacketCodec.TryDecode(Topic, Paper(101, 1, 0, 0), out _, out _));
        Assert.False(ParkingEventPacketCodec.TryDecode("parking/v1/event/0", Paper(0, 1, 0, 42), out _, out _));
    }

    [Theory]
    [InlineData(uint.MaxValue)]
    [InlineData(0x7B7D0001u)]
    public void DispenserV2UnsignedValuesAndEmbeddedDelimiters(uint sequence)
    {
        var bytes = Paper(65535, 255, 0x7D7B7B7D, sequence);
        Assert.True(ParkingEventPacketCodec.TryDecode("parking/v1/event/65535", bytes, out var packet, out _));
        Assert.Equal(sequence, packet.PaperTicket!.Value.TicketSequence);
    }

    [Theory]
    [InlineData(Qr)]
    [InlineData("CA692015F4")]
    public void DispenserV2ReaderTransportsKeepExitAndEntranceControllersSeparate(string hex)
    {
        var decoder = new MqttExitQrPacketDecoder();
        var text = Encoding.ASCII.GetBytes(hex);
        Assert.Equal(hex, decoder.Decode(text).QrString);
        Assert.Equal(hex, decoder.Decode([.. text, 13, 10]).QrString);
        foreach (var data in new[] { text, Convert.FromHexString(hex) })
        {
            byte[] raw = [0x7B, 0, 5, 0xBD, .. data, 0x7D];
            foreach (var encoded in new[] { raw, Encoding.ASCII.GetBytes(Convert.ToHexString(raw)) })
            {
                var decoded = decoder.Decode(encoded);
                Assert.True(decoded.IsSuccess);
                Assert.Equal(5, decoded.ControllerId);
                Assert.Equal(hex, decoded.QrString);
            }
            raw[3] = 0;
            Assert.False(decoder.Decode(raw).IsSuccess);
        }
        Assert.False(decoder.Decode([.. text, 65]).IsSuccess);
        Assert.False(decoder.Decode([0x7B, 0, 0, 0xBD, .. text, 0x7D]).IsSuccess);
    }

    [Fact]
    public void DispenserV2RegistryDefensivelyCopiesBinaryValues()
    {
        var bytes = Convert.FromHexString(Qr);
        DispenserV2TicketIdentity Create(byte[] value) => new(Guid.NewGuid(), 1, Guid.NewGuid(), 101, 1,
            42, value, DateTime.UtcNow, DateTime.UtcNow, Guid.NewGuid());
        var identity = Create(bytes);
        bytes[0]++;
        identity.OriginalQrBytes[1]++;
        Assert.Equal(Qr, Convert.ToHexString(identity.OriginalQrBytes));
        Assert.Throws<ArgumentException>(() => Create(bytes[..12]));
        Assert.Throws<ArgumentException>(() => Create([.. bytes, 0]));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("1,65535", true)]
    [InlineData("0", false)]
    [InlineData("65536", false)]
    [InlineData("2,2", false)]
    [InlineData("abc", false)]
    public void DispenserV2HeartbeatExclusionsAreOptionalAndValidated(string? list, bool valid)
    {
        var settings = new Dictionary<string, string?> { ["ConnectionStrings:Database"] = "Server=(localdb)\\test" };
        var ids = list?.Split(',') ?? [];
        for (var i = 0; i < ids.Length; i++)
            settings["MqttHeartbeat:ExcludedControllerIds:" + i] = ids[i];
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        using var services = new ServiceCollection().AddLogging().InfrastructureInjection(config).BuildServiceProvider();
        var options = services.GetRequiredService<IOptions<MqttHeartbeatOptions>>();
        if (valid)
            Assert.Equal(ids.Select(int.Parse), options.Value.ExcludedControllerIds);
        else
            Assert.True(Record.Exception(() => options.Value) is OptionsValidationException or InvalidOperationException);
    }

    internal static byte[] Paper(ushort controller, byte lane, uint utc, uint sequence)
    {
        var raw = Convert.FromHexString(Frame);
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(1), controller);
        BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(26), controller);
        foreach (var offset in new[] { 3, 15, 29 })
            BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(offset), utc);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(7), sequence);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(20), sequence);
        raw[12] = raw[28] = lane;
        raw[24] = new ByteVerificationService().GenerateComplexByte5FromGuid(raw[20..24]);
        return raw;
    }
}
