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

/// <summary>Why a datagram did not become a face tracking frame.</summary>
public enum DatagramRejectReason
{
    /// <summary>Accepted.</summary>
    None,
    /// <summary>MARCO keep-alive. PICO Connect is there, but it carries no tracking data.</summary>
    Heartbeat,
    /// <summary>A known layout whose 52 shapes are all zero.</summary>
    AllZeroShapes,
    /// <summary>A tracking header for something other than the face.</summary>
    NonFaceTrackingType,
    /// <summary>A usable compact datagram, which only the PICO 4 Pro profile accepts.</summary>
    CompactRequiresP4p,
    /// <summary>No known layout has this length.</summary>
    InvalidLength,
    /// <summary>A known layout that belongs on the other port.</summary>
    WrongPort,
    /// <summary>A known layout with NaN or infinity among its shapes.</summary>
    NonFiniteShapes
}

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
        bool acceptCompact = false) =>
        TryDecodeDatagramDetailed(port, datagram, recvMonoSec, senderTag, acceptCompact, out record, out _, out _, out _);

    /// <summary>
    /// Decodes one datagram, or says why it cannot be used. <paramref name="trackingType"/> and
    /// <paramref name="subType"/> are the header bytes of anything read as a UDP 29765 datagram, accepted or not.
    /// </summary>
    public static bool TryDecodeDatagramDetailed(
        int port,
        ReadOnlySpan<byte> datagram,
        double recvMonoSec,
        string senderTag,
        bool acceptCompact,
        out CalibrationPacketRecord? record,
        out DatagramRejectReason reason,
        out int? trackingType,
        out int? subType)
    {
        record = null;
        trackingType = subType = null;
        if (IsMarcoHeartbeat(datagram))
        {
            reason = DatagramRejectReason.Heartbeat;
            return false;
        }

        // Port 0 stands for "either", for callers without a socket.
        bool headerPort = port is CalibrationConstants.PrimaryPort or 0;
        bool bodyPort = port is CalibrationConstants.LegacyPort or 0;
        bool headerFits = PacketLayout.TryRead(WireProtocolKind.StreamingHeader16, datagram, acceptCompact: true, out _);
        bool bodyFits = PacketLayout.TryRead(WireProtocolKind.StreamingBodyOnly, datagram, acceptCompact: true, out _);
        bool useHeader = headerPort && headerFits;
        if (!useHeader && !(bodyPort && bodyFits))
        {
            if (headerFits || bodyFits)
            {
                // A body without a header has a timestamp where the tracking type would be, so test this first.
                reason = DatagramRejectReason.WrongPort;
            }
            else if (headerPort && datagram.Length >= PacketLayout.HeaderLength)
            {
                (trackingType, subType) = (datagram[2], datagram[3]);
                reason = trackingType == PacketLayout.FaceTrackingType
                    ? DatagramRejectReason.InvalidLength
                    : DatagramRejectReason.NonFaceTrackingType;
            }
            else
            {
                reason = DatagramRejectReason.InvalidLength;
            }

            return false;
        }

        if (useHeader) (trackingType, subType) = (datagram[2], datagram[3]);
        var protocol = useHeader ? WireProtocolKind.StreamingHeader16 : WireProtocolKind.StreamingBodyOnly;
        var frame = new PicoTrackingFrame();
        bool accepted = PicoPacketDecoder.TryDecode(protocol, datagram, frame, acceptCompact);
        if (!accepted) PicoPacketDecoder.TryDecode(protocol, datagram, frame, acceptCompact: true);
        if (!frame.HasValidShapes)
        {
            reason = Array.TrueForAll(frame.Shapes, float.IsFinite)
                ? DatagramRejectReason.AllZeroShapes
                : DatagramRejectReason.NonFiniteShapes;
            return false;
        }

        if (!accepted)
        {
            reason = DatagramRejectReason.CompactRequiresP4p;
            return false;
        }

        reason = DatagramRejectReason.None;
        record = CreateRecord(protocol, datagram, frame, recvMonoSec, senderTag, acceptCompact);
        return true;
    }

    private static CalibrationPacketRecord CreateRecord(WireProtocolKind protocol, ReadOnlySpan<byte> datagram,
        PicoTrackingFrame frame, double recvMonoSec, string senderTag, bool acceptCompact)
    {
        bool header = protocol == WireProtocolKind.StreamingHeader16;
        _ = PacketLayout.TryRead(protocol, datagram, acceptCompact, out var layout);
        int end = layout.Tail < 0 ? layout.Weights + PacketLayout.WeightBytes : layout.Tail + PacketLayout.TailLength;
        int reserved = 0;
        if (layout.Tail >= 0)
            foreach (byte value in datagram[(layout.Tail + ReservedInTail)..end])
                if (value != 0) reserved++;
        return new CalibrationPacketRecord(
            RecvMonoSec: recvMonoSec,
            Port: header ? CalibrationConstants.PrimaryPort : CalibrationConstants.LegacyPort,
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
