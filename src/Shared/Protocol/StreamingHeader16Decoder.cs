namespace VRCFT.PicoSpacePro.Protocol;

/// <summary>
/// Allocating decoder for one datagram with a tracking header (UDP 29765). Header layout, identical on
/// PICO Connect 10.6.x (PICO 4 Pro) and 20.x (Space Pro):
///   [0]     byte   startCode1    (0x00)
///   [1]     byte   startCode2    (0x33)
///   [2]     byte   trackingType  (2 = face tracking)
///   [3]     byte   subType
///   [4]     byte   multiPack
///   [5]     byte   currentIndex
///   [6..8)  UInt16 version
///   [8..16) Int64  transport timestamp
/// The 892-byte body follows. Trailing bytes (e.g. 912-byte datagrams) are ignored.
/// </summary>
public static class StreamingHeader16Decoder
{
    public const int HeaderLength = PacketLayout.HeaderLength;
    public const int MinimumDatagramLength = HeaderLength + PacketLayout.BodyLength; // 908
    public const byte FaceTrackingType = PacketLayout.FaceTrackingType;

    public static bool TryDecode(ReadOnlySpan<byte> datagram, out PicoTrackingFrame? frame) =>
        PicoTrackingFrame.TryDecode(WireProtocolKind.StreamingHeader16, datagram, out frame);
}
