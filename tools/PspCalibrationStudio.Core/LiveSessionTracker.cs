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

    // A second estimator that differs only in its jaw limit. Whatever it learns is a face at rest by every other
    // measure, so its jaw level tells whether the real limit is what keeps Auto from learning.
    private const float ProbeJawLimit = 0.45f;
    private readonly SessionCalibration _probe = new((headset ?? HeadsetProfile.PicoSpacePro).Session with { RestJaw = ProbeJawLimit });
    private long _timestamp;
    private double _received;
    private int _port;
    private DateTime _seen;

    public SessionSnapshot? Snapshot => _seen == default ? null : SessionSnapshot.Capture(_session, CalibrationMode.Auto, _seen);

    /// <summary>Jaw level of the latest 1.5 seconds of resting face, or null until there was one.</summary>
    public float? ObservedRestJaw { get; private set; }

    /// <summary>The highest resting jaw Auto accepts on this headset.</summary>
    public float RestJawLimit => _headset.Session.RestJaw;

    /// <summary>Auto cannot learn this face because its jaw rests too high. Guided calibration can.</summary>
    public bool HighRestJawBlockingAuto => !_session.FaceLocked && ObservedRestJaw > RestJawLimit;

    public void Reset(bool recenter = false)
    {
        ResetSession(recenter);
        _timestamp = 0;
        _seen = default;
    }

    private void ResetSession(bool recenter = false)
    {
        _session.Reset(manual: recenter);
        _probe.Reset();
        ObservedRestJaw = null;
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
            if (dt >= 5) ResetSession();
            else
            {
                _session.ClearUnconfirmed();
                _probe.ClearUnconfirmed();
            }
            dt = FirstDt;
        }
        _session.Update(packet.Body.Shapes, (float)dt, autoFace: true, autoEye: true);
        _probe.Update(packet.Body.Shapes, (float)dt, autoFace: true, autoEye: false);
        if (_probe.FaceLocked)
        {
            ObservedRestJaw = _probe.LearnedFloor(PicoShape.JawOpen);
            _probe.Reset();
        }
    }
}
