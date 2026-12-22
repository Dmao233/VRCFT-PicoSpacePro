using VRCFT.PicoSpacePro.Protocol;
using System.Buffers.Binary;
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
    public const int Header16Length = 16;
    public const int ExpectedBodyLength = 892;
    public const int MinimumHeader16DatagramLength = Header16Length + ExpectedBodyLength; // 908
    public const byte FaceTrackingType = 2;

    private const int ShapesOffset = 8;
    private const int ExtraVisemesOffset = 216;
    private const int VideoInputValidOffset = 296;
    private const int LaughingProbOffset = 336;
    private const int EmotionProbOffset = 340;
    private const int ReservedOffset = 380;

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
        out CalibrationPacketRecord? record)
    {
        record = null;

        if ((port == CalibrationConstants.PrimaryPort || port == 0) &&
            datagram.Length >= MinimumHeader16DatagramLength)
        {
            byte trackingType = datagram[2];
            if (trackingType != FaceTrackingType)
            {
                return false;
            }

            var header = new Header16Info(
                Hex16: FormatHexBytes(datagram.Slice(0, Header16Length)),
                StartCode1: datagram[0],
                StartCode2: datagram[1],
                TrackingType: trackingType,
                SubType: datagram[3],
                MultiPack: datagram[4],
                CurrentIndex: datagram[5],
                Version: datagram[6],
                TransportTimestamp: BinaryPrimitives.ReadInt64LittleEndian(datagram.Slice(8, 8)));

            PicoBodyData body = DecodeBody(datagram.Slice(Header16Length, ExpectedBodyLength));
            string trailingHex = datagram.Length > MinimumHeader16DatagramLength
                ? FormatHexBytes(datagram.Slice(MinimumHeader16DatagramLength))
                : string.Empty;

            if (!PicoShapeConstants.IsValid(body.Shapes)) return false;
            record = new CalibrationPacketRecord(
                RecvMonoSec: recvMonoSec,
                Port: port == 0 ? CalibrationConstants.PrimaryPort : port,
                Length: datagram.Length,
                Sender: string.IsNullOrWhiteSpace(senderTag) ? "peer:0" : senderTag,
                Format: "StreamingHeader16",
                Stage: string.Empty,
                Header: header,
                TrailingHex: trailingHex,
                Body: body);
            return true;
        }

        if ((port == CalibrationConstants.LegacyPort || port == 0) &&
            datagram.Length == ExpectedBodyLength)
        {
            PicoBodyData body = DecodeBody(datagram);
            if (!PicoShapeConstants.IsValid(body.Shapes)) return false;
            record = new CalibrationPacketRecord(
                RecvMonoSec: recvMonoSec,
                Port: port == 0 ? CalibrationConstants.LegacyPort : port,
                Length: datagram.Length,
                Sender: string.IsNullOrWhiteSpace(senderTag) ? "peer:0" : senderTag,
                Format: "StreamingBodyOnly",
                Stage: string.Empty,
                Header: null,
                TrailingHex: string.Empty,
                Body: body);
            return true;
        }

        return false;
    }

    internal static PicoBodyData DecodeBody(ReadOnlySpan<byte> body)
    {
        long faceTs = BinaryPrimitives.ReadInt64LittleEndian(body.Slice(0, 8));

        var shapes = new float[CalibrationConstants.ShapeCount];
        for (int i = 0; i < shapes.Length; i++)
        {
            shapes[i] = BinaryPrimitives.ReadSingleLittleEndian(body.Slice(ShapesOffset + (i * 4), 4));
        }

        var extraVisemes = new float[CalibrationConstants.ExtraVisemeCount];
        for (int i = 0; i < extraVisemes.Length; i++)
        {
            extraVisemes[i] = SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(body.Slice(ExtraVisemesOffset + (i * 4), 4)));
        }

        var validity = new float[CalibrationConstants.VideoInputValidCount];
        for (int i = 0; i < validity.Length; i++)
        {
            validity[i] = SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(body.Slice(VideoInputValidOffset + (i * 4), 4)));
        }

        float laughing = SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(body.Slice(LaughingProbOffset, 4)));

        var emotion = new float[CalibrationConstants.EmotionProbCount];
        for (int i = 0; i < emotion.Length; i++)
        {
            emotion[i] = SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(body.Slice(EmotionProbOffset + (i * 4), 4)));
        }

        int reservedNonZero = 0;
        for (int i = ReservedOffset; i < ExpectedBodyLength; i++)
        {
            if (body[i] != 0)
            {
                reservedNonZero++;
            }
        }

        return new PicoBodyData(
            FaceTimestamp: faceTs,
            Shapes: shapes,
            ExtraVisemes: extraVisemes,
            Validity: validity,
            Laughing: laughing,
            Emotion: emotion,
            ReservedNonZeroCount: reservedNonZero);
    }

    private static float SanitizeFloat(float value) =>
        float.IsFinite(value) ? value : 0f;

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
