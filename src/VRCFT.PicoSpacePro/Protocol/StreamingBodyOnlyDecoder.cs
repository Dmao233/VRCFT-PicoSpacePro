using System.Buffers.Binary;
using System.Diagnostics;

namespace VRCFT.PicoSpacePro.Protocol;

/// <summary>
/// Decodes the 892-byte PICO PxrFTInfo face tracking body (UDP 29763).
/// Layout:
///   [0..8)     Int64   faceTimestamp
///   [8..216)   float52 blendShapeWeight (PicoShape 0..51)
///   [216..296) float20 extraVisemes
///   [296..336) float10 videoInputValid (not required to be non-zero)
///   [336..340) float   laughingProb
///   [340..380) float10 emotionProb
///   [380..892) float128 reserved
/// </summary>
public static class StreamingBodyOnlyDecoder
{
    public const int ExpectedBodyLength = 892;

    private const int ShapesOffset = 8;
    private const int ExtraVisemesOffset = 216;
    private const int VideoInputValidOffset = 296;
    private const int LaughingProbOffset = 336;
    private const int EmotionProbOffset = 340;

    public static bool TryDecode(ReadOnlySpan<byte> datagram, out PicoTrackingFrame? frame)
    {
        if (datagram.Length != ExpectedBodyLength)
        {
            frame = null;
            return false;
        }

        frame = DecodeBody(
            datagram,
            WireProtocolKind.StreamingBodyOnly,
            headerTrackingType: 2,
            headerVersion: 0,
            headerTimestamp: 0,
            datagramLength: datagram.Length);
        return true;
    }

    internal static PicoTrackingFrame DecodeBody(
        ReadOnlySpan<byte> body,
        WireProtocolKind protocol,
        int headerTrackingType,
        int headerVersion,
        long headerTimestamp,
        int datagramLength)
    {
        long faceTimestamp = BinaryPrimitives.ReadInt64LittleEndian(body.Slice(0, 8));

        var shapes = new float[PicoShapeConstants.ShapeCount];
        for (int i = 0; i < shapes.Length; i++)
        {
            shapes[i] = SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(body.Slice(ShapesOffset + (i * 4), 4)));
        }

        var extraVisemes = new float[PicoShapeConstants.ExtraVisemeCount];
        for (int i = 0; i < extraVisemes.Length; i++)
        {
            extraVisemes[i] = SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(body.Slice(ExtraVisemesOffset + (i * 4), 4)));
        }

        var validity = new float[PicoShapeConstants.VideoInputValidCount];
        for (int i = 0; i < validity.Length; i++)
        {
            validity[i] = SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(body.Slice(VideoInputValidOffset + (i * 4), 4)));
        }

        float laughing = SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(body.Slice(LaughingProbOffset, 4)));

        var emotions = new float[PicoShapeConstants.EmotionProbCount];
        for (int i = 0; i < emotions.Length; i++)
        {
            emotions[i] = SanitizeFloat(BinaryPrimitives.ReadSingleLittleEndian(body.Slice(EmotionProbOffset + (i * 4), 4)));
        }

        return new PicoTrackingFrame
        {
            Protocol = protocol,
            HeaderTrackingType = headerTrackingType,
            HeaderVersion = headerVersion,
            HeaderTimestamp = headerTimestamp,
            FaceTimestamp = faceTimestamp,
            ReceivedStopwatchTicks = Stopwatch.GetTimestamp(),
            DatagramLength = datagramLength,
            Shapes = shapes,
            ExtraVisemes = extraVisemes,
            VideoInputValid = validity,
            LaughingProb = laughing,
            EmotionProb = emotions
        };
    }

    private static float SanitizeFloat(float value) =>
        float.IsFinite(value) ? value : 0f;
}
