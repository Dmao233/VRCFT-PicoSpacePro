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
/// Deterministic, composable PICO Space Pro signal processing pipeline:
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
    private readonly EyeResolver _eyeResolver = new();
    private readonly TongueShaper _tongueShaper = new();

    private PicoSpaceProConfig _config;
    private ChannelCurveConfig[] _curveTable;
    private bool[] _filterBypassTable;
    private long _lastTimestampUs = long.MinValue;

    public PspSignalPipeline(PicoSpaceProConfig? initialConfig = null)
    {
        for (int i = 0; i < _channelFilters.Length; i++)
        {
            _channelFilters[i] = new OneEuroFilter();
        }

        _config = initialConfig ?? ConfigPresets.CreatePspDefault();
        _config.ValidateAndSanitize();
        _curveTable = _config.BuildChannelCurveTable();
        _filterBypassTable = _config.BuildFilterBypassTable();
    }

    public PicoSpaceProConfig Config => _config;

    public void ApplyConfig(PicoSpaceProConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.ValidateAndSanitize();
        _config = config;
        _curveTable = config.BuildChannelCurveTable();
        _filterBypassTable = config.BuildFilterBypassTable();
    }

    public void Reset()
    {
        for (int i = 0; i < _channelFilters.Length; i++)
        {
            _channelFilters[i].Reset();
        }

        _eyeResolver.Reset();
        _tongueShaper.Reset();
        _lastTimestampUs = long.MinValue;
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

    public void ProcessFrame(
        PicoTrackingFrame frame,
        int hostMajorVersion,
        ExternalTongueSnapshot? externalTongue,
        ProcessedTrackingResult output)
    {
        float dtSeconds = ComputeDeltaSeconds(frame.FaceTimestamp);
        ProcessInto(frame.Shapes, dtSeconds, hostMajorVersion, externalTongue, output);
    }

    public void ProcessInto(
        ReadOnlySpan<float> rawShapes,
        float dtSeconds,
        int hostMajorVersion,
        ExternalTongueSnapshot? externalTongue,
        ProcessedTrackingResult output)
    {
        if (rawShapes.Length < PicoShapeConstants.ShapeCount)
        {
            throw new ArgumentException($"Expected at least {PicoShapeConstants.ShapeCount} shapes.", nameof(rawShapes));
        }

        PicoSpaceProConfig cfg = _config;
        ChannelCurveConfig[] curves = _curveTable;
        bool[] bypass = _filterBypassTable;
        float[] working = output.ProcessedPicoShapes;

        // Stage 1: Baseline offset, deadzone rescaling, and non-linear response curve
        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            working[i] = ApplyChannelCurve(rawShapes[i], curves[i]);
        }

        // Stage 2: Soft left/right symmetry blending
        if (cfg.Symmetry.Enabled && cfg.Symmetry.BlendFactor > 0f)
        {
            ApplySymmetry(working, cfg.Symmetry);
        }

        // Stage 3: Coupling guards
        if (cfg.Coupling.Enabled)
        {
            ApplyCouplingGuards(working, cfg.Coupling);
        }

        // Stage 4: Adaptive One-Euro filtering
        if (cfg.Filter.Enabled)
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

        // Stage 5: Continuous TongueOut shaping + dropout hold/hysteresis
        float shapedTongue = _tongueShaper.Process(working[(int)PicoShape.TongueOut], cfg.Tongue, dtSeconds);
        working[(int)PicoShape.TongueOut] = shapedTongue;

        // Stage 6: Eye gaze, openness, and host-version-aware pupil convention
        float maxFaceActivity = ComputeMaxFaceActivity(working);
        ResolvedEyesResult eyes = _eyeResolver.Resolve(working, cfg.Eye, dtSeconds, hostMajorVersion, maxFaceActivity);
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
            if (delta >= maxDelta)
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

    private float ComputeDeltaSeconds(long sourceTimestamp)
    {
        const float defaultDt = 1f / 90f;
        if (sourceTimestamp <= 0)
        {
            return defaultDt;
        }

        long prev = _lastTimestampUs;
        _lastTimestampUs = sourceTimestamp;

        if (prev == long.MinValue)
        {
            return defaultDt;
        }

        long diff = sourceTimestamp - prev;
        if (diff <= 0)
        {
            return defaultDt;
        }

        // Auto-scale nanoseconds (PICO Connect 20.x ~11_100_000 ns/frame), microseconds (~11_100 us), or milliseconds (~11 ms).
        float dt;
        if (diff > 500_000L)
        {
            dt = diff / 1_000_000_000f;
        }
        else if (diff > 500L)
        {
            dt = diff / 1_000_000f;
        }
        else
        {
            dt = diff / 1_000f;
        }

        if (dt <= 0f || dt > 1.0f)
        {
            return defaultDt;
        }

        return Math.Clamp(dt, 1f / 1000f, 0.25f);
    }
}
