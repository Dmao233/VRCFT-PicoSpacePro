using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using VRCFT.PicoSpacePro.Protocol;
using VRCFT.PicoSpacePro.Transport;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class ProtocolDecoderTests
{
    [Fact]
    public void StreamingHeader16Decoder_Decodes912ByteDatagram_WithZeroValidityFloats()
    {
        byte[] packet = BuildHeader16Packet(
            totalLength: 912,
            trackingType: 2,
            faceTimestamp: 123_456_789L,
            jawOpen: 0.65f,
            tongueOut: 0.80f,
            laughingProb: 0.42f,
            viseme0: 0.33f,
            emotion0: 0.77f);

        bool ok = StreamingHeader16Decoder.TryDecode(packet, out PicoTrackingFrame? frame);

        Assert.True(ok);
        Assert.NotNull(frame);
        Assert.Equal(WireProtocolKind.StreamingHeader16, frame!.Protocol);
        Assert.Equal(912, frame.DatagramLength);
        Assert.Equal(123_456_789L, frame.FaceTimestamp);
        Assert.Equal(0.65f, frame.GetShape(PicoShape.JawOpen), precision: 4);
        Assert.Equal(0.80f, frame.GetShape(PicoShape.TongueOut), precision: 4);
        Assert.Equal(0.42f, frame.LaughingProb, precision: 4);
        Assert.Equal(0.33f, frame.ExtraVisemes[0], precision: 4);
        Assert.Equal(0.77f, frame.EmotionProb[0], precision: 4);
        Assert.All(frame.VideoInputValid, v => Assert.Equal(0f, v));
    }

    [Fact]
    public void StreamingHeader16Decoder_RejectsNonFaceTrackingType_AndShortPackets()
    {
        byte[] wrongType = BuildHeader16Packet(908, trackingType: 1, faceTimestamp: 100);
        Assert.False(StreamingHeader16Decoder.TryDecode(wrongType, out _));

        byte[] tooShort = new byte[907];
        tooShort[0] = 0x00;
        tooShort[1] = 0x33;
        tooShort[2] = 2;
        Assert.False(StreamingHeader16Decoder.TryDecode(tooShort, out _));
    }

    [Fact]
    public void StreamingBodyOnlyDecoder_DecodesExact892Bytes_AndFlagsNaN()
    {
        byte[] body = BuildBody(faceTimestamp: 987_654L, jawOpen: float.NaN, tongueOut: 0.5f);
        bool ok = StreamingBodyOnlyDecoder.TryDecode(body, out PicoTrackingFrame? frame);

        Assert.True(ok);
        Assert.NotNull(frame);
        Assert.Equal(WireProtocolKind.StreamingBodyOnly, frame!.Protocol);
        Assert.False(frame.HasValidShapes);
        Assert.True(float.IsNaN(frame.GetShape(PicoShape.JawOpen)));
        Assert.Equal(0.5f, frame.GetShape(PicoShape.TongueOut), precision: 4);

        Assert.False(StreamingBodyOnlyDecoder.TryDecode(new byte[893], out _));
    }

    [Fact]
    public async Task UdpStreamingReceiver_RepliesPoloToMarco_AndDeduplicatesTimestamps()
    {
        var opts = new UdpReceiverOptions
        {
            Header16Port = 0, // ephemeral OS-assigned port
            BodyOnlyPort = 0,
            EnableHeader16 = true,
            EnableBodyOnly = false,
            LocalOnly = true,
            StaleTimeoutMs = 150,
            DeduplicateTimestamps = true
        };

        using var receiver = new UdpStreamingReceiver(opts);
        Assert.True(receiver.Start());
        Assert.Equal(StreamConnectionState.Searching, receiver.GetConnectionState());

        using var sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var target = new IPEndPoint(IPAddress.Loopback, receiver.BoundHeader16Port);

        // 1. MARCO\0 -> POLO heartbeat
        byte[] marco = "MARCO\0"u8.ToArray();
        await sender.SendAsync(marco, marco.Length, target);
        using var replyCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        UdpReceiveResult reply = await sender.ReceiveAsync(replyCts.Token);
        Assert.Equal("POLO", Encoding.ASCII.GetString(reply.Buffer));
        Assert.Equal(1, receiver.HeartbeatReplies);

        // 2. Send two frames with identical timestamp -> second is dropped as duplicate
        byte[] p1 = BuildHeader16Packet(912, trackingType: 2, faceTimestamp: 10_000L, jawOpen: 0.4f);
        await sender.SendAsync(p1, p1.Length, target);
        await sender.SendAsync(p1, p1.Length, target);

        // Wait until first frame arrives
        PicoTrackingFrame? received = null;
        for (int i = 0; i < 40 && !receiver.TryTakeLatestFrame(out received); i++)
        {
            await Task.Delay(15);
        }

        Assert.NotNull(received);
        Assert.Equal(0.4f, received!.GetShape(PicoShape.JawOpen), precision: 4);
        Assert.Equal(StreamConnectionState.Receiving, receiver.GetConnectionState());

        await Task.Delay(50);
        Assert.True(receiver.DroppedDuplicateFrames >= 1);

        // 3. Stale detection
        await Task.Delay(200);
        Assert.Equal(StreamConnectionState.MissingFrames, receiver.GetConnectionState());
    }

    private static byte[] BuildHeader16Packet(
        int totalLength,
        int trackingType,
        long faceTimestamp,
        float jawOpen = 0f,
        float tongueOut = 0f,
        float laughingProb = 0f,
        float viseme0 = 0f,
        float emotion0 = 0f)
    {
        byte[] packet = new byte[totalLength];
        packet[0] = 0x00;
        packet[1] = 0x33;
        packet[2] = (byte)trackingType;
        packet[3] = 0x01;
        packet[4] = 0x00;
        packet[5] = 0x01;
        packet[6] = 0x01;
        packet[7] = 0x00;
        BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(8, 8), faceTimestamp);

        byte[] body = BuildBody(faceTimestamp, jawOpen, tongueOut, laughingProb, viseme0, emotion0);
        body.CopyTo(packet.AsSpan(16, body.Length));
        return packet;
    }

    private static byte[] BuildBody(
        long faceTimestamp,
        float jawOpen = 0f,
        float tongueOut = 0f,
        float laughingProb = 0f,
        float viseme0 = 0f,
        float emotion0 = 0f)
    {
        byte[] body = new byte[StreamingBodyOnlyDecoder.ExpectedBodyLength];
        BinaryPrimitives.WriteInt64LittleEndian(body.AsSpan(0, 8), faceTimestamp);
        BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(8 + ((int)PicoShape.JawOpen * 4), 4), jawOpen);
        BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(8 + ((int)PicoShape.TongueOut * 4), 4), tongueOut);
        BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(216, 4), viseme0);
        BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(336, 4), laughingProb);
        BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(340, 4), emotion0);
        return body;
    }
}
