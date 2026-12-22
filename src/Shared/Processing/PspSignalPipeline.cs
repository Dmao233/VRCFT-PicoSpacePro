using System.Diagnostics;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Mapping;
using VRCFT.PicoSpacePro.Protocol;
using VRCFT.PicoSpacePro.Transport;

namespace VRCFT.PicoSpacePro.Processing;

public sealed class ProcessedTrackingResult
{
    public float[] ProcessedPicoShapes { get; } = new float[PicoShapeConstants.ShapeCount];
    public float[] ExpressionChannels { get; } = new float[ExpressionChannelConstants.ChannelCount];
    public float[] UnifiedShapes { get; } = new float[PicoToUnifiedMapper.UnifiedShapeCount];
    public ResolvedEyeState LeftEye { get; set; }
    public ResolvedEyeState RightEye { get; set; }
    public bool HasExternalTongue { get; set; }
    public bool HasExternalExtendedTongue { get; set; }
}

/// <summary>
/// Deterministic, composable signal processing pipeline shared by both headsets:
/// 1. Neutral zero-point offset & deadzone rescaling + per-channel gamma/gain curve
/// 2. Soft left/right symmetry blending (with asymmetry protection for intentional winks/smirks)
/// 3. Coupling guards (frown/jaw, smile/roll, squint/blink, brow inner/down)
/// 4. Adaptive per-channel One-Euro low-pass filtering
/// 5. Continuous TongueOut shaping + dropout hold/hysteresis
/// 6. Eye gaze/openness resolution + VRCFT-version-aware pupil convention
/// 7. UnifiedExpressions mapping + optional external directional tongue overlay
/// </summary>
public sealed class PspSignalPipeline
{
    private static readonly (PicoShape Left, PicoShape Right)[] SymmetryPairs =
    [
        (PicoShape.EyeSquintL, PicoShape.EyeSquintR),
        (PicoShape.EyeWideL, PicoShape.EyeWideR),
        (PicoShape.BrowDownL, PicoShape.BrowDownR),
        (PicoShape.BrowOuterUpL, PicoShape.BrowOuterUpR),
        (PicoShape.CheekSquintL, PicoShape.CheekSquintR),
        (PicoShape.NoseSneerL, PicoShape.NoseSneerR),
        (PicoShape.MouthSmileL, PicoShape.MouthSmileR),
        (PicoShape.MouthFrownL, PicoShape.MouthFrownR),
        (PicoShape.MouthDimpleL, PicoShape.MouthDimpleR),
        (PicoShape.MouthStretchL, PicoShape.MouthStretchR),
        (PicoShape.MouthPressL, PicoShape.MouthPressR),
        (PicoShape.MouthUpperUpL, PicoShape.MouthUpperUpR),
        (PicoShape.MouthLowerDownL, PicoShape.MouthLowerDownR)
    ];

    private readonly OneEuroFilter[] _channelFilters = new OneEuroFilter[PicoShapeConstants.ShapeCount];
    private readonly HeadsetProfile _headset;
    private readonly EyeResolver _eyeResolver;
    private readonly TongueShaper _tongueShaper = new();

    private sealed class Settings(PicoSpaceProConfig config)
    {
        public readonly PicoSpaceProConfig Config = config;
        public readonly CalibrationMode Mode = config.CalibrationMode;
        public readonly int Nonce = config.RecenterNonce;
        public readonly bool AutoFace = config.AutoFace;
        public readonly bool AutoEye = config.AutoEye;
        // Without Auto eye calibration the resolver reads the saved thresholds, exactly as Personal does.
        public readonly CalibrationMode EyeMode = config is { CalibrationMode: CalibrationMode.Auto, AutoEye: false }
            ? CalibrationMode.Personal : config.CalibrationMode;
        public readonly ChannelCurveConfig[] Curves = config.BuildChannelCurveTable();
        public readonly bool[] Bypass = config.BuildFilterBypassTable();
    }

    private Settings _active;
    private Settings? _pending;
    private long _timestamp, _receipt;
    private WireProtocolKind _protocol;
    private int _source;
    private const float FirstDt = 1f / 90f;
    public SessionCalibration Session { get; }
    public float LastDeltaSeconds { get; private set; }

    public PspSignalPipeline(PicoSpaceProConfig? initialConfig = null, HeadsetProfile? headset = null)
    {
        _headset = headset ?? HeadsetProfile.PicoSpacePro;
        _eyeResolver = new EyeResolver(_headset.Session);
        Session = new SessionCalibration(_headset.Session);
        for (int i = 0; i < _channelFilters.Length; i++) _channelFilters[i] = new OneEuroFilter();
        var config = initialConfig ?? _headset.CreateDefault();
        config.ValidateAndSanitize();
        _active = new Settings(config);
    }

    public PicoSpaceProConfig Config => _active.Config;

    // Producer publishes one fully built snapshot. Only the frame consumer touches filters.
    public void QueueConfig(PicoSpaceProConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.ValidateAndSanitize();
        Interlocked.Exchange(ref _pending, new Settings(config));
    }

    public bool ApplyPendingConfig()
    {
        var next = Interlocked.Exchange(ref _pending, null);
        if (next == null) return false;
        var old = _active;
        _active = next;
        bool recenter = next.Nonce != old.Nonce;
        if (recenter || old.Mode != next.Mode)
        {
            ResetFilters();
            Session.Reset(manual: recenter && next.Mode == CalibrationMode.Auto);
            _timestamp = _receipt = 0;
        }
        else
        {
            if (old.AutoFace != next.AutoFace)
            {
                Session.ResetFace();
                foreach (var filter in _channelFilters) filter.Reset();
            }
            if (old.AutoEye != next.AutoEye)
            {
                Session.ResetEye();
                _eyeResolver.Reset();
            }
        }
        return true;
    }

    public void ApplyConfig(PicoSpaceProConfig config)
    {
        QueueConfig(config);
        ApplyPendingConfig();
    }

    private void ResetFilters()
    {
        foreach (var filter in _channelFilters) filter.Reset();
        _eyeResolver.Reset();
        _tongueShaper.Reset();
    }

    public void Reset()
    {
        ResetFilters();
        Session.Reset();
        _timestamp = _receipt = 0;
    }

    public ProcessedTrackingResult Process(
        ReadOnlySpan<float> rawShapes,
        float dtSeconds,
        int hostMajorVersion = 6,
        ExternalTongueSnapshot? externalTongue = null)
    {
        var result = new ProcessedTrackingResult();
        ProcessInto(rawShapes, dtSeconds, hostMajorVersion, externalTongue, result);
        return result;
    }

    public bool ProcessFrame(
        PicoTrackingFrame frame,
        int hostMajorVersion,
        ExternalTongueSnapshot? externalTongue,
        ProcessedTrackingResult output)
    {
        if (!frame.HasValidShapes || frame.FaceTimestamp <= 0) return false;
        if (_timestamp != 0 && (frame.Protocol != _protocol || frame.SourceId != _source)) Reset();
        long delta = frame.FaceTimestamp - _timestamp;
        if (delta <= 0)
        {
            // Ignore delayed duplicates. A restarted clock begins a new epoch, but the
            // backward packet itself must not contribute a calibration sample.
            if (frame.IsClockResetFrom(_timestamp)) Reset();
            return false;
        }

        double dt = _timestamp == 0 ? FirstDt : PicoTrackingFrame.SecondsBetween(delta,
            _receipt > 0 ? (frame.ReceivedStopwatchTicks - _receipt) / (double)Stopwatch.Frequency : 0,
            _headset.SourceClockIsNanoseconds);
        _timestamp = frame.FaceTimestamp;
        _receipt = frame.ReceivedStopwatchTicks;
        _source = frame.SourceId;
        _protocol = frame.Protocol;
        ProcessCore(frame.Shapes, (float)dt, hostMajorVersion, externalTongue, output, dt > 0.15, dt >= 5);
        return true;
    }

    public void ProcessInto(
        ReadOnlySpan<float> rawShapes,
        float dtSeconds,
        int hostMajorVersion,
        ExternalTongueSnapshot? externalTongue,
        ProcessedTrackingResult output) =>
        ProcessCore(rawShapes, dtSeconds, hostMajorVersion, externalTongue, output, dtSeconds > 0.15f, dtSeconds >= 5f);

    private void ProcessCore(ReadOnlySpan<float> rawShapes, float dtSeconds, int hostMajorVersion,
        ExternalTongueSnapshot? externalTongue, ProcessedTrackingResult output, bool gap, bool disconnected)
    {
        if (rawShapes.Length < PicoShapeConstants.ShapeCount)
        {
            throw new ArgumentException($"Expected at least {PicoShapeConstants.ShapeCount} shapes.", nameof(rawShapes));
        }

        LastDeltaSeconds = dtSeconds;
        if (gap)
        {
            ResetFilters();
            if (disconnected) Session.Reset();
            else Session.ClearUnconfirmed();
            dtSeconds = FirstDt;
        }

        var cfg = _active.Config;
        bool raw = _active.Mode == CalibrationMode.Raw;
        bool auto = _active.Mode == CalibrationMode.Auto;
        bool[] bypass = _active.Bypass;
        float[] working = output.ProcessedPicoShapes;
        if (auto && float.IsFinite(dtSeconds) && dtSeconds > 0 && PicoShapeConstants.IsValid(rawShapes))
            Session.Update(rawShapes, dtSeconds, _active.AutoFace, _active.AutoEye);

        // Stage 1. The signal paths are exclusive, even for programmatic configs.
        float smile = 0;
        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            var shape = (PicoShape)i;
            float v = _active.Mode switch
            {
                CalibrationMode.Raw => rawShapes[i],
                CalibrationMode.Auto => Session.Normalize(i, rawShapes[i]),
                CalibrationMode.Personal when !PicoShapeConstants.IsFaceCurve(shape) => rawShapes[i],
                _ => ApplyChannelCurve(rawShapes[i], _active.Curves[i])
            };
            if (shape is PicoShape.MouthSmileL or PicoShape.MouthSmileR) smile = MathF.Max(smile, v);
            working[i] = auto ? Session.Shape(shape, v) : cfg.SessionResponse ? _headset.Session.Respond(shape, v) : v;
        }

        // Stage 2: Soft left/right symmetry blending
        if (!raw && cfg.Symmetry.Enabled && cfg.Symmetry.BlendFactor > 0f)
        {
            ApplySymmetry(working, cfg.Symmetry);
        }

        // Stage 3: Coupling guards
        if (!raw && cfg.Coupling.Enabled)
        {
            ApplyCouplingGuards(working, cfg.Coupling);
        }

        // Stage 4: Adaptive One-Euro filtering
        if (!raw && cfg.Filter.Enabled)
        {
            for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
            {
                if (!bypass[i])
                {
                    working[i] = Math.Clamp(
                        _channelFilters[i].Filter(working[i], dtSeconds, cfg.Filter.MinCutoff, cfg.Filter.Beta, cfg.Filter.DCutoff),
                        0f,
                        1f);
                }
            }
        }

        // Each independent low-pass may retain a tail after direction reversal.
        if (!raw && cfg.Coupling.Enabled && cfg.Coupling.MouthLeftRightDifferential &&
            cfg.Coupling.MouthLeftRightDifferentialStrength > 0)
        {
            float diff = working[(int)PicoShape.MouthLeft] - working[(int)PicoShape.MouthRight];
            working[(int)PicoShape.MouthLeft] = MathF.Max(0, diff);
            working[(int)PicoShape.MouthRight] = MathF.Max(0, -diff);
        }

        // Stage 5: Continuous TongueOut shaping + dropout hold/hysteresis
        float shapedTongue = raw ? working[(int)PicoShape.TongueOut] : _tongueShaper.Process(working[(int)PicoShape.TongueOut], cfg.Tongue, dtSeconds);
        working[(int)PicoShape.TongueOut] = shapedTongue;

        // Stage 6: Eye gaze, openness, and host-version-aware pupil convention
        float maxFaceActivity = _active.Mode == CalibrationMode.Legacy ? ComputeMaxFaceActivity(working) : 0;
        float bonus = cfg.SmileBlinkCompensation ? MathF.Min(cfg.SmileBlinkCap, cfg.SmileBlinkSlope * smile) : 0;
        ResolvedEyesResult eyes = _eyeResolver.Resolve(working, cfg.Eye, dtSeconds, hostMajorVersion, maxFaceActivity, _active.EyeMode, Session, bonus);
        output.LeftEye = eyes.Left;
        output.RightEye = eyes.Right;

        // Stage 7: UnifiedExpressions mapping + optional external directional tongue
        Array.Clear(output.UnifiedShapes);
        bool hasExternal = externalTongue is { HasData: true };
        output.HasExternalTongue = hasExternal;
        output.HasExternalExtendedTongue = externalTongue is { HasData: true, HasExtendedShapes: true };

        PicoToUnifiedMapper.Map(
            working,
            shapedTongue,
            externalTongue,
            cfg.ExternalTongue.OverrideTongueOut,
            output.UnifiedShapes,
            output.ExpressionChannels);
    }

    public static float ApplyChannelCurve(float rawValue, ChannelCurveConfig curve)
    {
        if (!float.IsFinite(rawValue))
        {
            return curve.Min;
        }

        float shifted = MathF.Max(0f, rawValue - curve.Offset);
        float normalized;
        if (shifted <= curve.Deadzone)
        {
            normalized = 0f;
        }
        else
        {
            float denom = MathF.Max(1e-4f, 1f - curve.Offset - curve.Deadzone);
            normalized = Math.Clamp((shifted - curve.Deadzone) / denom, 0f, 1f);
        }

        float shaped = normalized > 0f
            ? MathF.Pow(normalized, curve.Gamma) * curve.Gain
            : 0f;

        return Math.Clamp(shaped, curve.Min, curve.Max);
    }

    private static void ApplySymmetry(float[] shapes, SymmetryConfig cfg)
    {
        float blend = Math.Clamp(cfg.BlendFactor, 0f, 1f);
        float maxDelta = MathF.Max(0.05f, cfg.MaxDeltaForBlend);

        foreach ((PicoShape leftIdx, PicoShape rightIdx) in SymmetryPairs)
        {
            float left = shapes[(int)leftIdx];
            float right = shapes[(int)rightIdx];
            float delta = MathF.Abs(left - right);
            if (left <= 0 || right <= 0 || delta >= maxDelta)
            {
                continue;
            }

            // Taper blend smoothly toward 0 as left/right delta approaches MaxDeltaForBlend
            float effectiveBlend = blend * (1f - (delta / maxDelta));
            float mean = 0.5f * (left + right);
            shapes[(int)leftIdx] = left + ((mean - left) * effectiveBlend);
            shapes[(int)rightIdx] = right + ((mean - right) * effectiveBlend);
        }
    }

    private static void ApplyCouplingGuards(float[] shapes, CouplingConfig cfg)
    {
        // 1. Frown / JawOpen attenuation: wide open jaw should not falsely trigger strong frown.
        if (cfg.FrownJawAttenuation > 0f)
        {
            float jaw = shapes[(int)PicoShape.JawOpen];
            float scale = Math.Clamp(1f - (jaw * cfg.FrownJawAttenuation), 0f, 1f);
            shapes[(int)PicoShape.MouthFrownL] *= scale;
            shapes[(int)PicoShape.MouthFrownR] *= scale;
        }

        // 2. Smile / Roll suppression: wide smile suppresses spurious lip-suck/roll bleed.
        if (cfg.SmileRollSuppression > 0f)
        {
            float smile = MathF.Max(shapes[(int)PicoShape.MouthSmileL], shapes[(int)PicoShape.MouthSmileR]);
            float scale = Math.Clamp(1f - (smile * cfg.SmileRollSuppression), 0f, 1f);
            shapes[(int)PicoShape.MouthRollUpper] *= scale;
            shapes[(int)PicoShape.MouthRollLower] *= scale;
        }

        // 3. Squint / Blink protection: closed eyes suppress excessive squint bleed.
        if (cfg.SquintBlinkProtection > 0f)
        {
            shapes[(int)PicoShape.EyeSquintL] *= Math.Clamp(1f - (shapes[(int)PicoShape.EyeBlinkL] * cfg.SquintBlinkProtection), 0f, 1f);
            shapes[(int)PicoShape.EyeSquintR] *= Math.Clamp(1f - (shapes[(int)PicoShape.EyeBlinkR] * cfg.SquintBlinkProtection), 0f, 1f);
        }

        // 4. BrowInnerUp / BrowDown separation: strong brow lowering dampens BrowInnerUp crosstalk.
        if (cfg.BrowInnerDownSeparation > 0f)
        {
            float browDown = 0.5f * (shapes[(int)PicoShape.BrowDownL] + shapes[(int)PicoShape.BrowDownR]);
            shapes[(int)PicoShape.BrowInnerUp] *= Math.Clamp(1f - (browDown * cfg.BrowInnerDownSeparation), 0f, 1f);
        }

        // 5. Mouth Left/Right differential crosstalk guard: eliminates opposing-side bleed during lateral mouth shifts.
        if (cfg.MouthLeftRightDifferential && cfg.MouthLeftRightDifferentialStrength > 0f)
        {
            float rawL = shapes[(int)PicoShape.MouthLeft];
            float rawR = shapes[(int)PicoShape.MouthRight];
            float strength = cfg.MouthLeftRightDifferentialStrength;
            shapes[(int)PicoShape.MouthLeft] = Math.Clamp(rawL - (strength * rawR), 0f, 1f);
            shapes[(int)PicoShape.MouthRight] = Math.Clamp(rawR - (strength * rawL), 0f, 1f);
        }
    }

    private static float ComputeMaxFaceActivity(ReadOnlySpan<float> shapes)
    {
        float max = 0f;
        ReadOnlySpan<PicoShape> monitored =
        [
            PicoShape.EyeWideL, PicoShape.EyeWideR,
            PicoShape.EyeSquintL, PicoShape.EyeSquintR,
            PicoShape.BrowInnerUp, PicoShape.BrowOuterUpL, PicoShape.BrowOuterUpR,
            PicoShape.BrowDownL, PicoShape.BrowDownR,
            PicoShape.JawOpen,
            PicoShape.MouthSmileL, PicoShape.MouthSmileR,
            PicoShape.MouthFrownL, PicoShape.MouthFrownR,
            PicoShape.MouthPucker
        ];

        for (int i = 0; i < monitored.Length; i++)
        {
            float v = shapes[(int)monitored[i]];
            if (v > max)
            {
                max = v;
            }
        }

        return max;
    }
}
