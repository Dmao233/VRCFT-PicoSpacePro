using System.Text;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;

namespace PspReplayCalibrator;

/// <summary>Metrics use only accepted frames, and distinguish absent stages from genuine zeros.</summary>
public sealed class SessionMetrics
{
    private sealed class Window
    {
        private double _open, _gaze;
        private int _count, _false;
        public void Add(float open, float gaze, bool active)
        {
            _open += open;
            _gaze += gaze;
            _count++;
            if (active) _false++;
        }
        public string Row(string name) => _count == 0 ? $"| {name} | 0 | — | — | — |" :
            $"| {name} | {_count} | {_open / _count:F6} | {_gaze / _count:F6} | {_false} |";
    }

    private sealed class Peak(string name, string stage, PicoShape left, PicoShape? right = null)
    {
        private float? _stage, _all;
        public void Add(string key, float[] shapes)
        {
            float v = MathF.Max(shapes[(int)left], shapes[(int)(right ?? left)]);
            _all = MathF.Max(_all ?? 0, v);
            if (key.Equals(stage, StringComparison.OrdinalIgnoreCase)) _stage = MathF.Max(_stage ?? 0, v);
        }
        public string Row() => $"| {name} | {stage} | {Format(_stage)} | {Format(_all)} |";
    }

    private readonly Window _cold = new(), _warm = new(), _afterFace = new(), _afterCenter = new();
    private readonly Peak[] _peaks =
    [
        new("Smile", "smile", MouthSmileL, MouthSmileR),
        new("JawOpen", "jaw_open", JawOpen),
        new("Pucker", "pucker_puff", MouthPucker),
        new("Puff", "pucker_puff", CheekPuff),
        new("TongueOut", "tongue_misc", TongueOut)
    ];
    private static readonly PicoShape[] Mouth = Enum.GetValues<PicoShape>().Where(s =>
        s.ToString().StartsWith("Mouth", StringComparison.Ordinal) || s.ToString().StartsWith("Jaw", StringComparison.Ordinal)
        || s == CheekPuff).ToArray();
    private int _smileCount;
    private double _smileOpen;
    private float? _blinkMin;
    private double? _blinkLock, _faceLock, _centerLock;
    private static string Format(double? value) => value?.ToString("F6") ?? "—";

    internal void Add(CaptureFrameRecord frame, double time, ProcessedTrackingResult result, SessionCalibration session)
    {
        float openness = (result.LeftEye.Openness + result.RightEye.Openness) * 0.5f;
        float y = (result.LeftEye.GazeY + result.RightEye.GazeY) * 0.5f;
        if (session.FaceLocked) _faceLock ??= time;
        if (session.BlinkLocked) _blinkLock ??= time;
        if (session.CenterLocked) _centerLock ??= time;

        var shapes = result.ProcessedPicoShapes;
        foreach (var peak in _peaks) peak.Add(frame.Stage, shapes);
        switch (frame.Stage.ToLowerInvariant())
        {
            case "neutral":
                bool active = Mouth.Any(s => shapes[(int)s] >= 0.10f);
                (time < 2.5 ? _cold : _warm).Add(openness, y, active);
                if (session.FaceLocked) _afterFace.Add(openness, y, active);
                if (session.CenterLocked) _afterCenter.Add(openness, y, active);
                break;
            case "blink_squint":
                _blinkMin = MathF.Min(_blinkMin ?? 1, openness);
                break;
            case "smile":
                _smileOpen += openness;
                _smileCount++;
                break;
        }
    }

    internal void Write(StringBuilder sb)
    {
        sb.AppendLine("## Session calibration");
        sb.AppendLine($"First lock (s) — blink {Format(_blinkLock)}, center {Format(_centerLock)}, face {Format(_faceLock)}");
        sb.AppendLine($"\nBlink stage min openness {Format(_blinkMin)} · Smile stage mean openness {Format(_smileCount == 0 ? null : _smileOpen / _smileCount)}");
        sb.AppendLine("\n| Neutral window | Frames | Mean openness | Mean gaze Y | Frames with any mouth, jaw or puff ≥ 0.10 |");
        sb.AppendLine("| --- | ---: | ---: | ---: | ---: |");
        sb.AppendLine(_cold.Row("Cold (<2.5 s)"));
        sb.AppendLine(_warm.Row("Warm (≥2.5 s)"));
        sb.AppendLine(_afterFace.Row("Face locked"));
        sb.AppendLine(_afterCenter.Row("Center locked"));
        sb.AppendLine("\n| Peak (max of sides) | Stage | Stage peak | Full capture peak |");
        sb.AppendLine("| --- | --- | ---: | ---: |");
        foreach (var peak in _peaks) sb.AppendLine(peak.Row());
        sb.AppendLine();
    }
}
