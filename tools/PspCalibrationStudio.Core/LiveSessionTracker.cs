using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

/// <summary>
/// Runs the module's own session estimator on packets Studio receives while VRCFT is closed.
/// Clock, source and gap handling follow PspSignalPipeline, so both reach the same fit.
/// </summary>
public sealed class LiveSessionTracker(HeadsetProfile? headset = null)
{
    private const float FirstDt = 1f / 90f;
    private readonly HeadsetProfile _headset = headset ?? HeadsetProfile.PicoSpacePro;
    private readonly SessionCalibration _session = new((headset ?? HeadsetProfile.PicoSpacePro).Session);
    private long _timestamp;
    private double _received;
    private int _port;
    private DateTime _seen;

    public SessionSnapshot? Snapshot => _seen == default ? null : SessionSnapshot.Capture(_session, CalibrationMode.Auto, _seen);

    public void Reset(bool recenter = false)
    {
        _session.Reset(manual: recenter);
        _timestamp = 0;
        _seen = default;
    }

    public void Add(CalibrationPacketRecord packet)
    {
        long timestamp = packet.Body.FaceTimestamp;
        if (timestamp <= 0 || !PicoShapeConstants.IsValid(packet.Body.Shapes)) return;
        if (_timestamp != 0 && packet.Port != _port) Reset();
        if (_timestamp != 0 && timestamp <= _timestamp)
        {
            // A delayed duplicate is ignored. A restarted clock starts over without using this packet.
            if (PicoTrackingFrame.IsClockReset(_timestamp, timestamp)) Reset();
            return;
        }

        double dt = _timestamp == 0 ? FirstDt : PicoTrackingFrame.SecondsBetween(timestamp - _timestamp, packet.RecvMonoSec - _received,
            _headset.SourceClockIsNanoseconds);
        _timestamp = timestamp;
        _received = packet.RecvMonoSec;
        _port = packet.Port;
        _seen = DateTime.UtcNow;
        if (dt > 0.15)
        {
            if (dt >= 5) _session.Reset();
            else _session.ClearUnconfirmed();
            dt = FirstDt;
        }
        _session.Update(packet.Body.Shapes, (float)dt, autoFace: true, autoEye: true);
    }
}
