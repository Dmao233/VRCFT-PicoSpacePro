namespace VRCFT.PicoSpacePro.Protocol;

public enum WireProtocolKind
{
    Unknown = 0,
    StreamingHeader16 = 1,
    StreamingBodyOnly = 2
}

/// <summary>
/// Decoded snapshot of a single PICO face tracking datagram. The receiver reuses frames.
/// </summary>
public sealed class PicoTrackingFrame
{
    public WireProtocolKind Protocol { get; set; }
    public int SourceId { get; internal set; }
    public bool HasValidShapes => PicoShapeConstants.IsValid(Shapes);
    public bool IsClockResetFrom(long previous) => IsClockReset(previous, FaceTimestamp);
    public static bool IsClockReset(long previous, long current) => previous - current >= 1_000_000_000L ||
        (current < 50_000_000L && previous - current > 150_000_000L);

    /// <summary>
    /// Time between two accepted frames. The source clock is smoother than arrival, so it is preferred while the
    /// two agree. After a gap the longer one counts. Without a verified unit, firmware that counts in micro- or
    /// milliseconds would look almost frozen, so a clock fifty times slower than arrival is then not used at all.
    /// </summary>
    public static double SecondsBetween(long sourceDelta, double arrivalSeconds, bool verifiedNanoseconds)
    {
        double source = sourceDelta / 1_000_000_000d;
        if (arrivalSeconds > 0.15) return Math.Max(arrivalSeconds, source);
        return !verifiedNanoseconds && arrivalSeconds > 0.002 && source * 50 < arrivalSeconds ? arrivalSeconds : source;
    }

    public int HeaderTrackingType { get; set; }
    public int HeaderVersion { get; set; }
    public long HeaderTimestamp { get; set; }
    public long FaceTimestamp { get; set; }
    public long ReceivedStopwatchTicks { get; set; }
    public int DatagramLength { get; set; }

    /// <summary>52 PICO blendshapes in <see cref="PicoShape"/> order.</summary>
    public float[] Shapes { get; init; } = new float[PicoShapeConstants.ShapeCount];

    /// <summary>20 extra viseme / lip-sync weights captured for diagnostics.</summary>
    public float[] ExtraVisemes { get; init; } = new float[PicoShapeConstants.ExtraVisemeCount];

    /// <summary>10 validity floats (may all be zero on PICO Space Pro / PICO Connect 20.x).</summary>
    public float[] VideoInputValid { get; init; } = new float[PicoShapeConstants.VideoInputValidCount];

    public float LaughingProb { get; set; }

    /// <summary>10 emotion probability floats captured for diagnostics.</summary>
    public float[] EmotionProb { get; init; } = new float[PicoShapeConstants.EmotionProbCount];

    public float GetShape(PicoShape shape) => Shapes[(int)shape];

    internal static bool TryDecode(WireProtocolKind protocol, ReadOnlySpan<byte> datagram, out PicoTrackingFrame? frame)
    {
        frame = null;
        if (!PacketLayout.TryRead(protocol, datagram, acceptCompact: false, out _)) return false;
        frame = new PicoTrackingFrame();
        return PicoPacketDecoder.TryDecode(protocol, datagram, frame);
    }
}
