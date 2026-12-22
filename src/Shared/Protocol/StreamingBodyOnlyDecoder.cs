namespace VRCFT.PicoSpacePro.Protocol;

/// <summary>Allocating decoder for one 892-byte body (UDP 29763). See <see cref="PacketLayout"/> for the fields.</summary>
public static class StreamingBodyOnlyDecoder
{
    public const int ExpectedBodyLength = PacketLayout.BodyLength;

    public static bool TryDecode(ReadOnlySpan<byte> datagram, out PicoTrackingFrame? frame) =>
        PicoTrackingFrame.TryDecode(WireProtocolKind.StreamingBodyOnly, datagram, out frame);
}
