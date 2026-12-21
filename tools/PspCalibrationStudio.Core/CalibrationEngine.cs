namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public enum CaptureMode
{
    Idle,
    Prep,
    Recording,
    Completed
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
    bool JustCompleted);

public sealed class CalibrationEngine
{
    private readonly IReadOnlyList<CalibrationStageDefinition> _stages;
    private readonly double _prepDurationSec;
    private readonly double _holdDurationSec;
    private readonly Queue<double> _recentPacketTimes = new();
    private readonly Dictionary<string, List<CalibrationPacketRecord>> _stageRecords = new(StringComparer.Ordinal);
    private readonly List<CalibrationPacketRecord> _currentStageBuffer = new();
    private readonly float[] _latestShapes = new float[CalibrationConstants.ShapeCount];

    private double _phaseStartMono;

    public CalibrationEngine(
        IReadOnlyList<CalibrationStageDefinition>? stages = null,
        double prepDurationSec = CalibrationConstants.PrepDurationSec,
        double holdDurationSec = CalibrationConstants.HoldDurationSec)
    {
        _stages = stages ?? CalibrationConstants.CanonicalStages;
        if (_stages.Count == 0)
        {
            throw new ArgumentException("At least one calibration stage is required.", nameof(stages));
        }

        _prepDurationSec = Math.Max(0.1, prepDurationSec);
        _holdDurationSec = Math.Max(0.1, holdDurationSec);
    }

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
        _stageRecords.Clear();
        _currentStageBuffer.Clear();
        CurrentStageIndex = 0;
        _phaseStartMono = nowMonoSec;
        Mode = CaptureMode.Prep;
    }

    public void RedoCurrentStage(double nowMonoSec)
    {
        if (Mode is not (CaptureMode.Prep or CaptureMode.Recording))
        {
            return;
        }

        _currentStageBuffer.Clear();
        _phaseStartMono = nowMonoSec;
        Mode = CaptureMode.Prep;
    }

    public void CancelCapture()
    {
        _stageRecords.Clear();
        _currentStageBuffer.Clear();
        CurrentStageIndex = 0;
        Mode = CaptureMode.Idle;
    }

    public void ResetToIdle()
    {
        CancelCapture();
    }

    public CalibrationTickState Tick(double nowMonoSec)
    {
        bool justCompleted = false;
        double remaining = 0.0;
        double stageProgress = 0.0;

        if (Mode == CaptureMode.Prep)
        {
            double elapsed = Math.Max(0.0, nowMonoSec - _phaseStartMono);
            if (elapsed >= _prepDurationSec)
            {
                Mode = CaptureMode.Recording;
                _phaseStartMono = nowMonoSec;
                _currentStageBuffer.Clear();
                remaining = _holdDurationSec;
                stageProgress = 0.0;
            }
            else
            {
                remaining = Math.Max(0.0, _prepDurationSec - elapsed);
                stageProgress = Math.Clamp(elapsed / _prepDurationSec, 0.0, 1.0);
            }
        }
        else if (Mode == CaptureMode.Recording)
        {
            double elapsed = Math.Max(0.0, nowMonoSec - _phaseStartMono);
            if (elapsed >= _holdDurationSec)
            {
                _stageRecords[CurrentStage.Key] = [.. _currentStageBuffer];
                _currentStageBuffer.Clear();

                if (CurrentStageIndex + 1 < _stages.Count)
                {
                    CurrentStageIndex++;
                    Mode = CaptureMode.Prep;
                    _phaseStartMono = nowMonoSec;
                    remaining = _prepDurationSec;
                    stageProgress = 0.0;
                }
                else
                {
                    Mode = CaptureMode.Completed;
                    justCompleted = true;
                    remaining = 0.0;
                    stageProgress = 1.0;
                }
            }
            else
            {
                remaining = Math.Max(0.0, _holdDurationSec - elapsed);
                stageProgress = Math.Clamp(elapsed / _holdDurationSec, 0.0, 1.0);
            }
        }
        else if (Mode == CaptureMode.Completed)
        {
            stageProgress = 1.0;
        }

        double overallProgress = Mode switch
        {
            CaptureMode.Idle => 0.0,
            CaptureMode.Completed => 1.0,
            CaptureMode.Prep => (CurrentStageIndex + (0.25 * stageProgress)) / _stages.Count,
            CaptureMode.Recording => (CurrentStageIndex + 0.25 + (0.75 * stageProgress)) / _stages.Count,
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
            JustCompleted: justCompleted);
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
