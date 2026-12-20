using System.Buffers.Binary;

namespace VRCFT.PicoSpacePro.Protocol;

/// <summary>
/// Decodes PICO Connect 20.x StreamingHeader16 face tracking datagrams (UDP 29765).
/// Verified empirical 16-byte header layout (PICO Connect 20.6.7 TMP):
///   [0]     byte  startCode1   (0x00)
///   [1]     byte  startCode2   (0x33)
///   [2]     byte  trackingType (2 = face tracking)
///   [3]     byte  subType      (1)
///   [4]     byte  multiPack    (0)
///   [5]     byte  currentIndex (1)
///   [6]     byte  version      (1)
///   [7]     byte  reserved     (0)
///   [8..16) Int64 transportTs  (nanoseconds)
/// Body (892 bytes starting at offset 16). Trailing bytes (e.g., 912-byte datagrams) are ignored.
/// </summary>
public static class StreamingHeader16Decoder
{
    public const int HeaderLength = 16;
    public const int MinimumDatagramLength = HeaderLength + StreamingBodyOnlyDecoder.ExpectedBodyLength; // 908
    public const byte FaceTrackingType = 2;

    public static bool TryDecode(ReadOnlySpan<byte> datagram, out PicoTrackingFrame? frame)
    {
        if (datagram.Length < MinimumDatagramLength)
        {
            frame = null;
            return false;
        }

        byte trackingType = datagram[2];
        if (trackingType != FaceTrackingType)
        {
            frame = null;
            return false;
        }

        byte version = datagram[6];
        long transportTimestamp = BinaryPrimitives.ReadInt64LittleEndian(datagram.Slice(8, 8));
        ReadOnlySpan<byte> body = datagram.Slice(HeaderLength, StreamingBodyOnlyDecoder.ExpectedBodyLength);

        frame = StreamingBodyOnlyDecoder.DecodeBody(
            body,
            WireProtocolKind.StreamingHeader16,
            headerTrackingType: trackingType,
            headerVersion: version,
            headerTimestamp: transportTimestamp,
            datagramLength: datagram.Length);
        return true;
    }
}
