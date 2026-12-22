using System.Buffers.Binary;
using System.Diagnostics;

namespace VRCFT.PicoSpacePro.Protocol;

/// <summary>Decodes a datagram into an existing frame, so a running stream allocates nothing.</summary>
public static class PicoPacketDecoder
{
    public static bool TryDecode(WireProtocolKind protocol, ReadOnlySpan<byte> datagram, PicoTrackingFrame frame, bool acceptCompact = false)
    {
        if (!PacketLayout.TryRead(protocol, datagram, acceptCompact, out var layout)) return false;
        frame.Protocol = protocol;
        frame.SourceId = 0;
        frame.HeaderTrackingType = PacketLayout.FaceTrackingType;
        frame.HeaderVersion = layout.HeaderTimestamp < 0 ? 0 : BinaryPrimitives.ReadUInt16LittleEndian(datagram[6..]);
        frame.HeaderTimestamp = Int64(datagram, layout.HeaderTimestamp);
        frame.FaceTimestamp = Int64(datagram, layout.FaceTimestamp);
        frame.ReceivedStopwatchTicks = Stopwatch.GetTimestamp();
        frame.DatagramLength = datagram.Length;
        if (acceptCompact && frame.FaceTimestamp <= 0)
        {
            // Without a sample time, the transport clock is next best, then the time of arrival.
            frame.FaceTimestamp = frame.HeaderTimestamp > 0 ? frame.HeaderTimestamp
                : (long)(frame.ReceivedStopwatchTicks * (1_000_000_000d / Stopwatch.Frequency));
        }

        // Shapes stay as sent. A non-finite value makes the whole frame invalid instead of a silent zero.
        var weights = datagram.Slice(layout.Weights, PacketLayout.WeightBytes);
        for (int i = 0; i < frame.Shapes.Length; i++) frame.Shapes[i] = BinaryPrimitives.ReadSingleLittleEndian(weights[(i * 4)..]);
        ReadFinite(weights[(PicoShapeConstants.ShapeCount * 4)..], frame.ExtraVisemes);
        if (layout.Tail < 0)
        {
            Array.Clear(frame.VideoInputValid);
            Array.Clear(frame.EmotionProb);
            frame.LaughingProb = 0;
            return true;
        }
        var tail = datagram.Slice(layout.Tail, PacketLayout.TailLength);
        ReadFinite(tail, frame.VideoInputValid);
        frame.LaughingProb = Finite(BinaryPrimitives.ReadSingleLittleEndian(tail[40..]));
        ReadFinite(tail[44..], frame.EmotionProb);
        return true;
    }

    private static long Int64(ReadOnlySpan<byte> datagram, int offset) =>
        offset < 0 ? 0 : BinaryPrimitives.ReadInt64LittleEndian(datagram[offset..]);
    private static float Finite(float value) => float.IsFinite(value) ? value : 0f;

    private static void ReadFinite(ReadOnlySpan<byte> source, float[] target)
    {
        for (int i = 0; i < target.Length; i++) target[i] = Finite(BinaryPrimitives.ReadSingleLittleEndian(source[(i * 4)..]));
    }
}
