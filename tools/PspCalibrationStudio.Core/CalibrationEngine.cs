using PspCalibration;
using VRCFT.PicoSpacePro.Protocol;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public enum CaptureMode
{
    Idle,
    Prep,
    Recording,
    Completed,

    /// <summary>
    /// Neutral was recorded off center or unsteady more than once. Waits for ConfirmNeutral or RedoCurrentStage,
    /// because some headsets really do report a resting gaze away from zero.
    /// </summary>
    ConfirmNeutral
}

public sealed record EyeTelemetrySnapshot(
    float LeftGazeX,
    float LeftGazeY,
    float LeftBlink,
    float RightGazeX,
    float RightGazeY,
    float RightBlink,
    float EyeBlinkBar,
    float EyeLookVerticalBar,
    float EyeLookVerticalSigned,
    float EyeLookHorizontalBar,
    float EyeLookHorizontalSigned,
    float JawOpen,
    float MouthSmile,
    float MouthPucker,
    float CheekPuff,
    float TongueOut)
{
    public static EyeTelemetrySnapshot Empty { get; } = new(
        0f, 0f, 0f, 0f, 0f, 0f,
        0f, 0f, 0f, 0f, 0f,
        0f, 0f, 0f, 0f, 0f);

    public static EyeTelemetrySnapshot FromShapes(ReadOnlySpan<float> shapes)
    {
        if (shapes.Length < CalibrationConstants.ShapeCount)
        {
            return Empty;
        }

        float leftBlink = Clamp01(shapes[CalibrationConstants.IdxEyeBlinkL]);
        float rightBlink = Clamp01(shapes[CalibrationConstants.IdxEyeBlinkR]);

        // Left eye: LookInL moves right (+X), LookOutL moves left (-X)
        float leftGazeX = Math.Clamp(shapes[CalibrationConstants.IdxEyeLookInL] - shapes[CalibrationConstants.IdxEyeLookOutL], -1f, 1f);
        float leftGazeY = Math.Clamp(shapes[CalibrationConstants.IdxEyeLookUpL] - shapes[CalibrationConstants.IdxEyeLookDownL], -1f, 1f);

        // Right eye: LookOutR moves right (+X), LookInR moves left (-X)
        float rightGazeX = Math.Clamp(shapes[CalibrationConstants.IdxEyeLookOutR] - shapes[CalibrationConstants.IdxEyeLookInR], -1f, 1f);
        float rightGazeY = Math.Clamp(shapes[CalibrationConstants.IdxEyeLookUpR] - shapes[CalibrationConstants.IdxEyeLookDownR], -1f, 1f);

        float avgGazeY = 0.5f * (leftGazeY + rightGazeY);
        float avgGazeX = 0.5f * (leftGazeX + rightGazeX);

        return new EyeTelemetrySnapshot(
            LeftGazeX: leftGazeX,
            LeftGazeY: leftGazeY,
            LeftBlink: leftBlink,
            RightGazeX: rightGazeX,
            RightGazeY: rightGazeY,
            RightBlink: rightBlink,
            EyeBlinkBar: Clamp01(0.5f * (leftBlink + rightBlink)),
            EyeLookVerticalBar: Clamp01(MathF.Abs(avgGazeY)),
            EyeLookVerticalSigned: avgGazeY,
            EyeLookHorizontalBar: Clamp01(MathF.Abs(avgGazeX)),
            EyeLookHorizontalSigned: avgGazeX,
            JawOpen: Clamp01(shapes[CalibrationConstants.IdxJawOpen]),
            MouthSmile: Clamp01(0.5f * (shapes[CalibrationConstants.IdxMouthSmileL] + shapes[CalibrationConstants.IdxMouthSmileR])),
            MouthPucker: Clamp01(shapes[CalibrationConstants.IdxMouthPucker]),
            CheekPuff: Clamp01(shapes[CalibrationConstants.IdxCheekPuff]),
            TongueOut: Clamp01(shapes[CalibrationConstants.IdxTongueOut]));
    }

    private static float Clamp01(float v) => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 0f;
}

public sealed record CalibrationTickState(
    CaptureMode Mode,
    int StageIndex,
    int TotalStages,
    CalibrationStageDefinition CurrentStage,
    double RemainingSeconds,
    double StageProgress01,
    double OverallProgress01,
    int CurrentStageFrames,
    int TotalCapturedFrames,
    bool JustCompleted,
    int NeutralRetryCount = 0,
    string? NeutralWarning = null,
    float NeutralGazeX = 0f,
    float NeutralGazeY = 0f,
    int SubCueIndex = -1);

public sealed class CalibrationEngine
{
    private readonly IReadOnlyList<CalibrationStageDefinition> _stages;
    private readonly double? _prepDurationSec;
    private readonly double? _holdDurationSec;
    private readonly Queue<double> _recentPacketTimes = new();
    private readonly Dictionary<string, List<CalibrationPacketRecord>> _stageRecords = new(StringComparer.Ordinal);
    private readonly List<CalibrationPacketRecord> _currentStageBuffer = new();
    private readonly float[] _latestShapes = new float[CalibrationConstants.ShapeCount];

    private double _phaseStartMono;
    private bool _justCompleted;
    private int _neutralRetries;
    private string? _neutralWarning;
    private float _neutralGazeX, _neutralGazeY;

    /// <summary>A duration given here applies to every stage. Otherwise each stage uses its own.</summary>
    public CalibrationEngine(
        IReadOnlyList<CalibrationStageDefinition>? stages = null,
        double? prepDurationSec = null,
        double? holdDurationSec = null)
    {
        _stages = stages ?? CalibrationConstants.CanonicalStages;
        if (_stages.Count == 0)
        {
            throw new ArgumentException("At least one calibration stage is required.", nameof(stages));
        }

        _prepDurationSec = prepDurationSec;
        _holdDurationSec = holdDurationSec;
    }

    private double PrepDuration => Math.Max(0.1, _prepDurationSec ?? CurrentStage.PrepDurationSec);
    private double HoldDuration => Math.Max(0.1, _holdDurationSec ?? CurrentStage.HoldDurationSec);

    public CaptureMode Mode { get; private set; } = CaptureMode.Idle;
    public int CurrentStageIndex { get; private set; }
    public int TotalStages => _stages.Count;
    public long TotalPacketsSeen { get; private set; }
    public double LastPacketMonoSec { get; private set; } = -1.0;
    public string LastFormat { get; private set; } = string.Empty;
    public int LastPort { get; private set; }

    public CalibrationStageDefinition CurrentStage =>
        _stages[Math.Clamp(CurrentStageIndex, 0, _stages.Count - 1)];

    public EyeTelemetrySnapshot GetLatestTelemetry() => EyeTelemetrySnapshot.FromShapes(_latestShapes);

    public double ComputeLiveHz(double nowMonoSec)
    {
        while (_recentPacketTimes.Count > 0 && (nowMonoSec - _recentPacketTimes.Peek()) > 2.0)
        {
            _recentPacketTimes.Dequeue();
        }

        if (_recentPacketTimes.Count < 2)
        {
            return 0.0;
        }

        double span = nowMonoSec - _recentPacketTimes.Peek();
        return span > 0.05 ? (_recentPacketTimes.Count - 1) / span : 0.0;
    }

    public bool IsStreamActive(double nowMonoSec, double timeoutSec = 2.0) =>
        LastPacketMonoSec >= 0.0 && (nowMonoSec - LastPacketMonoSec) <= timeoutSec;

    public void IngestLivePacket(CalibrationPacketRecord packet)
    {
        TotalPacketsSeen++;
        LastPacketMonoSec = packet.RecvMonoSec;
        LastFormat = packet.Format;
        LastPort = packet.Port;
        _recentPacketTimes.Enqueue(packet.RecvMonoSec);

        if (packet.Body.Shapes.Length >= CalibrationConstants.ShapeCount)
        {
            Array.Copy(packet.Body.Shapes, _latestShapes, CalibrationConstants.ShapeCount);
        }

        if (Mode == CaptureMode.Recording)
        {
            _currentStageBuffer.Add(packet with { Stage = CurrentStage.Key });
        }
    }

    public void StartCapture(double nowMonoSec)
    {
        CancelCapture();
        BeginPrep(nowMonoSec);
    }

    public void RedoCurrentStage(double nowMonoSec)
    {
        if (Mode == CaptureMode.ConfirmNeutral)
        {
            _stageRecords.Remove(CurrentStage.Key);
            _neutralRetries++;
        }
        else if (Mode is not (CaptureMode.Prep or CaptureMode.Recording))
        {
            return;
        }

        BeginPrep(nowMonoSec);
    }

    /// <summary>The user was looking straight ahead: keep the recorded neutral stage and go on.</summary>
    public void ConfirmNeutral(double nowMonoSec)
    {
        if (Mode != CaptureMode.ConfirmNeutral)
        {
            return;
        }

        _neutralWarning = null;
        Advance(nowMonoSec);
    }

    public void CancelCapture()
    {
        _stageRecords.Clear();
        _currentStageBuffer.Clear();
        CurrentStageIndex = 0;
        _justCompleted = false;
        _neutralRetries = 0;
        _neutralWarning = null;
        _neutralGazeX = _neutralGazeY = 0f;
        Mode = CaptureMode.Idle;
    }

    public void ResetToIdle()
    {
        CancelCapture();
    }

    public CalibrationTickState Tick(double nowMonoSec)
    {
        double remaining = 0.0;
        double stageProgress = 0.0;

        if (Mode == CaptureMode.Prep)
        {
            double elapsed = Math.Max(0.0, nowMonoSec - _phaseStartMono);
            if (elapsed >= PrepDuration)
            {
                Mode = CaptureMode.Recording;
                _phaseStartMono = nowMonoSec;
                _currentStageBuffer.Clear();
                remaining = HoldDuration;
            }
            else
            {
                remaining = Math.Max(0.0, PrepDuration - elapsed);
                stageProgress = Math.Clamp(elapsed / PrepDuration, 0.0, 1.0);
            }
        }
        else if (Mode == CaptureMode.Recording)
        {
            double elapsed = Math.Max(0.0, nowMonoSec - _phaseStartMono);
            if (elapsed >= HoldDuration)
            {
                FinishStage(nowMonoSec);
                remaining = Mode == CaptureMode.Prep ? PrepDuration : 0.0;
            }
            else
            {
                remaining = Math.Max(0.0, HoldDuration - elapsed);
                stageProgress = Math.Clamp(elapsed / HoldDuration, 0.0, 1.0);
            }
        }

        if (Mode is CaptureMode.Completed or CaptureMode.ConfirmNeutral)
        {
            stageProgress = 1.0;
        }

        bool justCompleted = _justCompleted;
        _justCompleted = false;

        double overallProgress = Mode switch
        {
            CaptureMode.Idle => 0.0,
            CaptureMode.Completed => 1.0,
            CaptureMode.Prep => (CurrentStageIndex + (0.25 * stageProgress)) / _stages.Count,
            CaptureMode.Recording => (CurrentStageIndex + 0.25 + (0.75 * stageProgress)) / _stages.Count,
            CaptureMode.ConfirmNeutral => (CurrentStageIndex + 1.0) / _stages.Count,
            _ => 0.0
        };

        return new CalibrationTickState(
            Mode: Mode,
            StageIndex: CurrentStageIndex,
            TotalStages: _stages.Count,
            CurrentStage: CurrentStage,
            RemainingSeconds: remaining,
            StageProgress01: stageProgress,
            OverallProgress01: Math.Clamp(overallProgress, 0.0, 1.0),
            CurrentStageFrames: _currentStageBuffer.Count,
            TotalCapturedFrames: GetTotalCapturedFrames(),
            JustCompleted: justCompleted,
            NeutralRetryCount: _neutralRetries,
            NeutralWarning: _neutralWarning,
            NeutralGazeX: _neutralGazeX,
            NeutralGazeY: _neutralGazeY,
            SubCueIndex: Mode == CaptureMode.Recording && CurrentStage.Key == CalibrationConstants.EyeGazeStage
                ? Math.Min(3, (int)(4 * stageProgress)) : -1);
    }

    private void BeginPrep(double nowMonoSec)
    {
        _currentStageBuffer.Clear();
        _phaseStartMono = nowMonoSec;
        Mode = CaptureMode.Prep;
    }

    private void FinishStage(double nowMonoSec)
    {
        bool isNeutral = CurrentStage.Key == CalibrationConstants.NeutralStage;
        if (isNeutral)
        {
            _neutralWarning = CheckNeutralGaze();
            if (_neutralWarning != null && _neutralRetries == 0)
            {
                _neutralRetries++;
                BeginPrep(nowMonoSec);
                return;
            }
        }

        _stageRecords[CurrentStage.Key] = [.. _currentStageBuffer];
        _currentStageBuffer.Clear();
        if (isNeutral && _neutralWarning != null)
        {
            Mode = CaptureMode.ConfirmNeutral;
            return;
        }

        Advance(nowMonoSec);
    }

    private void Advance(double nowMonoSec)
    {
        if (CurrentStageIndex + 1 < _stages.Count)
        {
            CurrentStageIndex++;
            BeginPrep(nowMonoSec);
        }
        else
        {
            Mode = CaptureMode.Completed;
            _justCompleted = true;
        }
    }

    /// <summary>The median gaze becomes the personal center, so a glance to the side must not pass unnoticed.</summary>
    private string? CheckNeutralGaze()
    {
        var all = (X: new List<float>(), Y: new List<float>());
        var open = (X: new List<float>(), Y: new List<float>());
        foreach (CalibrationPacketRecord record in _currentStageBuffer)
        {
            float[] shapes = record.Body.Shapes;
            if (!PicoShapeConstants.IsValid(shapes)) continue;
            var gaze = PicoShapeConstants.Gaze(shapes);
            all.X.Add(gaze.X);
            all.Y.Add(gaze.Y);
            // A closing eye loses its pupil and can report a hard look down. That is a blink, not a glance.
            if (MathF.Max(shapes[CalibrationConstants.IdxEyeBlinkL], shapes[CalibrationConstants.IdxEyeBlinkR]) > 0.44f) continue;
            open.X.Add(gaze.X);
            open.Y.Add(gaze.Y);
        }

        var (xs, ys) = 2 * open.X.Count >= all.X.Count ? open : all;
        _neutralGazeX = CalibrationFitter.Percentile(xs, 0.5f);
        _neutralGazeY = CalibrationFitter.Percentile(ys, 0.5f);
        if (MathF.Max(MathF.Abs(_neutralGazeX), MathF.Abs(_neutralGazeY)) > CalibrationConstants.NeutralGazeOffsetLimit)
        {
            return "off_center";
        }

        return MathF.Max(Spread(xs), Spread(ys)) > CalibrationConstants.NeutralGazeSpreadLimit ? "unsteady" : null;

        static float Spread(List<float> values) =>
            CalibrationFitter.Percentile(values, 0.9f) - CalibrationFitter.Percentile(values, 0.1f);
    }

    public int GetTotalCapturedFrames()
    {
        int sum = _currentStageBuffer.Count;
        foreach (List<CalibrationPacketRecord> list in _stageRecords.Values)
        {
            sum += list.Count;
        }

        return sum;
    }

    public IReadOnlyDictionary<string, IReadOnlyList<CalibrationPacketRecord>> GetStageRecordsSnapshot()
    {
        var result = new Dictionary<string, IReadOnlyList<CalibrationPacketRecord>>(StringComparer.Ordinal);
        foreach (CalibrationStageDefinition st in _stages)
        {
            if (_stageRecords.TryGetValue(st.Key, out List<CalibrationPacketRecord>? list))
            {
                result[st.Key] = [.. list];
            }
            else
            {
                result[st.Key] = [];
            }
        }

        return result;
    }
}
