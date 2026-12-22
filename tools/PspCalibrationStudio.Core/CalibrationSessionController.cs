using System.Diagnostics;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record PortState(int Port, bool Bound, int Hz, string? Format);
public sealed record TelemetryFrame(
    CalibrationTickState Tick, EyeTelemetrySnapshot Eye, long Packets, int Hz,
    PortState[] Ports, bool Running, bool Active);

public sealed class CalibrationSessionController : IDisposable
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CalibrationEngine _engine = new();
    private readonly CalibrationEngine[] _meters = [new(), new()];
    private HeadsetProfile _headset = HeadsetProfile.PicoSpacePro;
    private LiveSessionTracker _session = new();
    private UdpCaptureReceiver? _receiver;
    private double _lastCheck = -1;
    private bool _running;
    private bool _listen = true;
    private bool _live;
    public bool Recording => _engine.Mode is CaptureMode.Prep or CaptureMode.Recording;

    public void Listen(bool enabled)
    {
        _listen = enabled;
        if (!enabled && !Recording) ReleasePorts();
        Rebind();
    }

    public void Rebind() => _lastCheck = -1;

    /// <summary>Nothing learned or recorded on one headset may be saved for the other.</summary>
    public void SelectHeadset(HeadsetProfile headset)
    {
        if (Recording) throw new InvalidOperationException("recording");
        if (headset == _headset) return;
        _headset = headset;
        _session = new(headset);
        _engine.CancelCapture();
        ReleasePorts();
        Rebind();
    }

    /// <summary>The fit learned from packets Studio received itself, or null before the first packet.</summary>
    public SessionSnapshot? SessionFit => _session.Snapshot;
    public bool Live => _live;
    public void ResetSession(bool recenter = false) => _session.Reset(recenter);

    public void Start()
    {
        if (Recording || _receiver == null || !_engine.IsStreamActive(_clock.Elapsed.TotalSeconds, 0.5))
            throw new InvalidOperationException("stream");
        _engine.StartCapture(_clock.Elapsed.TotalSeconds);
    }

    public void Redo() => _engine.RedoCurrentStage(_clock.Elapsed.TotalSeconds);
    public void Cancel() => _engine.CancelCapture();

    public IReadOnlyDictionary<string, IReadOnlyList<CalibrationPacketRecord>> Snapshot() =>
        _engine.Mode == CaptureMode.Completed ? _engine.GetStageRecordsSnapshot() : throw new InvalidOperationException();

    public TelemetryFrame Tick()
    {
        double now = _clock.Elapsed.TotalSeconds;
        // A starting VRCFT needs the ports, so give them up quickly.
        if (now - _lastCheck >= (_receiver == null ? 1 : 0.5))
        {
            _lastCheck = now;
            _running = VrcftHostDetector.IsRunning();
            if ((_listen || Recording) && !_running)
            {
                _receiver ??= new(_clock, _headset.AcceptCompactPackets);
                _receiver.TryBindMissingPorts();
            }
            else ReleasePorts();
        }

        for (int i = 0; i < 512 && _receiver != null && _receiver.TryDequeue(out var packet); i++)
        {
            if (packet is null) continue;
            bool primary = packet.Port == CalibrationConstants.PrimaryPort;
            _meters[primary ? 0 : 1].IngestLivePacket(packet);
            if (!primary && _meters[0].IsStreamActive(now, 0.5)) continue;
            _engine.IngestLivePacket(packet);
            _session.Add(packet);
        }

        PortState Meter(CalibrationEngine meter, int port, bool bound)
        {
            int hz = (int)Math.Round(meter.ComputeLiveHz(now));
            bool live = bound && meter.IsStreamActive(now, 0.5);
            return new(port, bound, live ? hz : 0, live ? meter.LastFormat : null);
        }
        bool active = _live = _receiver != null && _engine.IsStreamActive(now, 0.5);
        int rate = (int)Math.Round(_engine.ComputeLiveHz(now));
        if (Recording && !active) _engine.RedoCurrentStage(now);
        return new(_engine.Tick(now), active ? _engine.GetLatestTelemetry() : EyeTelemetrySnapshot.Empty,
            _engine.TotalPacketsSeen, active ? rate : 0,
            [Meter(_meters[0], CalibrationConstants.PrimaryPort, _receiver?.IsPort29765Bound == true),
             Meter(_meters[1], CalibrationConstants.LegacyPort, _receiver?.IsPort29763Bound == true)], _running, active);
    }

    public void Dispose() => ReleasePorts();

    private void ReleasePorts()
    {
        _receiver?.Dispose();
        _receiver = null;
    }
}

public static class CaptureExporter
{
    public static CalibrationBundleResult Export(string output, IReadOnlyDictionary<string, IReadOnlyList<CalibrationPacketRecord>> stages,
        HeadsetProfile? headset = null)
    {
        // Preserve sample intervals without exporting wall-clock, device or remote endpoint identifiers.
        var first = stages.Values.SelectMany(s => s).MinBy(r => r.RecvMonoSec) ?? throw new InvalidDataException();
        var clean = new Dictionary<string, IReadOnlyList<CalibrationPacketRecord>>();
        foreach (var stage in CalibrationConstants.CanonicalStages)
        {
            clean[stage.Key] = stages[stage.Key].Select(r => r with
            {
                RecvMonoSec = r.RecvMonoSec - first.RecvMonoSec,
                Sender = "peer:0",
                Format = r.Header == null ? "StreamingBodyOnly" : "StreamingHeader16",
                Stage = stage.Key,
                Header = r.Header is null ? null : r.Header with { Hex16 = "", TransportTimestamp = 0 },
                TrailingHex = "",
                Body = r.Body with { FaceTimestamp = 1 + r.Body.FaceTimestamp - first.Body.FaceTimestamp }
            }).ToArray();
        }
        return CalibrationCaptureWriter.WriteAndPack(output, clean, headset: headset);
    }
}
