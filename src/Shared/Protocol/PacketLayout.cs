namespace VRCFT.PicoSpacePro.Protocol;

/// <summary>
/// Offsets of the parts of one face tracking datagram, or -1 for a part it does not carry.
/// Modules and Studio both decode through this type, so lengths are checked in one place.
///
/// The full body is 892 bytes on every PICO Connect version seen so far:
///   [0..8)     Int64    face timestamp, nanoseconds
///   [8..296)   float72  weights: 52 blendshapes in PicoShape order, then 20 visemes
///   [296..336) float10  video input validity (all zero on Space Pro)
///   [336..340) float    laughing probability
///   [340..380) float10  emotion probabilities
///   [380..892) float128 reserved
/// UDP 29765 puts a 16-byte tracking header in front and may append padding.
/// Compact datagrams hold only the 288 bytes of weights, optionally preceded by the timestamp.
/// </summary>
public readonly record struct PacketLayout(int HeaderTimestamp, int FaceTimestamp, int Weights, int Tail)
{
    public const int HeaderLength = 16;
    public const int BodyLength = 892;
    public const int WeightCount = PicoShapeConstants.ShapeCount + PicoShapeConstants.ExtraVisemeCount;
    public const int WeightBytes = WeightCount * sizeof(float);
    public const int TailLength = BodyLength - TimestampLength - WeightBytes;
    public const byte FaceTrackingType = 2;
    private const int TimestampLength = sizeof(long);
    private const int Padding = 4;

    public static bool TryRead(WireProtocolKind protocol, ReadOnlySpan<byte> datagram, bool acceptCompact, out PacketLayout layout)
    {
        layout = default;
        bool header = protocol == WireProtocolKind.StreamingHeader16;
        if (header && (datagram.Length < HeaderLength || datagram[2] != FaceTrackingType)) return false;
        int start = header ? HeaderLength : 0;
        int body = datagram.Length - start;
        int clock = header ? 8 : -1;
        if (body == BodyLength || (header && body > BodyLength))
        {
            layout = new(clock, start, start + TimestampLength, start + TimestampLength + WeightBytes);
            return true;
        }
        if (!acceptCompact) return false;
        // The two compact sizes are 8 bytes apart, so four bytes of padding cannot confuse them.
        int bare = header && body is WeightBytes + Padding or WeightBytes + TimestampLength + Padding ? body - Padding : body;
        if (bare == WeightBytes) layout = new(clock, -1, start, -1);
        else if (bare == WeightBytes + TimestampLength) layout = new(clock, start, start + TimestampLength, -1);
        else return false;
        return true;
    }
}
