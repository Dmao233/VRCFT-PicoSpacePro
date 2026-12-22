namespace VRCFT.PicoSpacePro.Protocol;

public enum WireProtocolKind
{
    Unknown = 0,
    StreamingHeader16 = 1,
    StreamingBodyOnly = 2
}

/// <summary>
/// Decoded snapshot of a single PICO face tracking datagram.
/// </summary>
public sealed class PicoTrackingFrame
{
    public WireProtocolKind Protocol { get; init; }
    public int SourceId { get; internal set; }
    public bool HasValidShapes => PicoShapeConstants.IsValid(Shapes);
    public bool IsClockResetFrom(long previous) => IsClockReset(previous, FaceTimestamp);
    public static bool IsClockReset(long previous, long current) => previous - current >= 1_000_000_000L ||
        (current < 50_000_000L && previous - current > 150_000_000L);
    public int HeaderTrackingType { get; init; }
    public int HeaderVersion { get; init; }
    public long HeaderTimestamp { get; init; }
    public long FaceTimestamp { get; init; }
    public long ReceivedStopwatchTicks { get; init; }
    public int DatagramLength { get; init; }

    /// <summary>52 PICO blendshapes in <see cref="PicoShape"/> order.</summary>
    public float[] Shapes { get; init; } = new float[PicoShapeConstants.ShapeCount];

    /// <summary>20 extra viseme / lip-sync weights captured for diagnostics.</summary>
    public float[] ExtraVisemes { get; init; } = new float[PicoShapeConstants.ExtraVisemeCount];

    /// <summary>10 validity floats (may all be zero on PICO Space Pro / PICO Connect 20.x).</summary>
    public float[] VideoInputValid { get; init; } = new float[PicoShapeConstants.VideoInputValidCount];

    public float LaughingProb { get; init; }

    /// <summary>10 emotion probability floats captured for diagnostics.</summary>
    public float[] EmotionProb { get; init; } = new float[PicoShapeConstants.EmotionProbCount];

    public float GetShape(PicoShape shape) => Shapes[(int)shape];
}
