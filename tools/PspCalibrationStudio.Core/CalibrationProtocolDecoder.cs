using VRCFT.PicoSpacePro.Protocol;
using System.Globalization;
using System.Net;
using System.Text;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record Header16Info(
    string Hex16,
    int StartCode1,
    int StartCode2,
    int TrackingType,
    int SubType,
    int MultiPack,
    int CurrentIndex,
    int Version,
    long TransportTimestamp);

public sealed record PicoBodyData(
    long FaceTimestamp,
    float[] Shapes,
    float[] ExtraVisemes,
    float[] Validity,
    float Laughing,
    float[] Emotion,
    int ReservedNonZeroCount);

public sealed record CalibrationPacketRecord(
    double RecvMonoSec,
    int Port,
    int Length,
    string Sender,
    string Format,
    string Stage,
    Header16Info? Header,
    string TrailingHex,
    PicoBodyData Body);

public static class CalibrationProtocolDecoder
{
    public static readonly byte[] PoloBytes = Encoding.ASCII.GetBytes("POLO");

    public static bool IsMarcoHeartbeat(ReadOnlySpan<byte> data)
    {
        if (data.Length != 5 && data.Length != 6)
        {
            return false;
        }

        if (data[0] == 0x4D && data[1] == 0x41 && data[2] == 0x52 && data[3] == 0x43 && data[4] == 0x4F)
        {
            return data.Length == 5 || data[5] == 0x00;
        }

        return false;
    }

    public static string SanitizeSender(IPEndPoint? remoteEndPoint)
    {
        if (remoteEndPoint is null)
        {
            return "peer:0";
        }

        int port = remoteEndPoint.Port;
        return IPAddress.IsLoopback(remoteEndPoint.Address)
            ? $"loopback:{port}"
            : $"peer:{port}";
    }

    public static bool TryDecodeDatagram(
        int port,
        ReadOnlySpan<byte> datagram,
        double recvMonoSec,
        string senderTag,
        out CalibrationPacketRecord? record,
        bool acceptCompact = false)
    {
        record = null;
        var frame = new PicoTrackingFrame();
        foreach (var protocol in (ReadOnlySpan<WireProtocolKind>)[WireProtocolKind.StreamingHeader16, WireProtocolKind.StreamingBodyOnly])
        {
            bool header = protocol == WireProtocolKind.StreamingHeader16;
            int expected = header ? CalibrationConstants.PrimaryPort : CalibrationConstants.LegacyPort;
            // Port 0 stands for "either", for callers without a socket.
            if ((port != expected && port != 0) || !PicoPacketDecoder.TryDecode(protocol, datagram, frame, acceptCompact)) continue;
            if (!frame.HasValidShapes) return false;
            _ = PacketLayout.TryRead(protocol, datagram, acceptCompact, out var layout);
            int end = layout.Tail < 0 ? layout.Weights + PacketLayout.WeightBytes : layout.Tail + PacketLayout.TailLength;
            int reserved = 0;
            if (layout.Tail >= 0)
                foreach (byte value in datagram[(layout.Tail + ReservedInTail)..end])
                    if (value != 0) reserved++;
            record = new CalibrationPacketRecord(
                RecvMonoSec: recvMonoSec,
                Port: expected,
                Length: datagram.Length,
                Sender: string.IsNullOrWhiteSpace(senderTag) ? "peer:0" : senderTag,
                Format: protocol.ToString(),
                Stage: string.Empty,
                Header: header ? new Header16Info(
                    Hex16: FormatHexBytes(datagram[..PacketLayout.HeaderLength]),
                    StartCode1: datagram[0],
                    StartCode2: datagram[1],
                    TrackingType: datagram[2],
                    SubType: datagram[3],
                    MultiPack: datagram[4],
                    CurrentIndex: datagram[5],
                    Version: frame.HeaderVersion,
                    TransportTimestamp: frame.HeaderTimestamp) : null,
                TrailingHex: header ? FormatHexBytes(datagram[end..]) : string.Empty,
                Body: new PicoBodyData(frame.FaceTimestamp, frame.Shapes, frame.ExtraVisemes, frame.VideoInputValid,
                    frame.LaughingProb, frame.EmotionProb, reserved));
            return true;
        }

        return false;
    }

    private const int ReservedInTail = 84;

    private static string FormatHexBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(bytes.Length * 3);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(' ');
            }

            sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
        }

        return sb.ToString();
    }
}
