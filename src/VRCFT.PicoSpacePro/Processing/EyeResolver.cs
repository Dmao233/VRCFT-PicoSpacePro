using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Protocol;

namespace VRCFT.PicoSpacePro.Processing;

public readonly record struct ResolvedEyeState(
    float GazeX,
    float GazeY,
    float Openness,
    float PupilDiameterMm);

public readonly record struct ResolvedEyesResult(
    ResolvedEyeState Left,
    ResolvedEyeState Right);

/// <summary>
/// Resolves left/right eye gaze, eyelid openness, and VRCFT-version-aware pupil diameter
/// from PICO blendshapes using dual-state critically-damped gaze dynamics, conjugate gaze
/// + clamped vergence, guarded adaptive baseline tracking, single-eye wink collapse latching,
/// and restrained physiological eyelid-gaze coupling.
/// </summary>
public sealed class EyeResolver
{
    private readonly OneEuroFilter _leftGazeX = new();
    private readonly OneEuroFilter _leftGazeY = new();
    private readonly OneEuroFilter _rightGazeX = new();
    private readonly OneEuroFilter _rightGazeY = new();
    private readonly EyeGazeDynamics _leftDynamics = new();
    private readonly EyeGazeDynamics _rightDynamics = new();
    private readonly EyeWinkCollapseLatch _winkLatch = new();
    private readonly EyeAdaptiveBaselineTracker _adaptiveBaseline = new();

    public EyeAdaptiveBaselineTracker AdaptiveBaseline => _adaptiveBaseline;

    public void Reset()
    {
        _leftGazeX.Reset();
        _leftGazeY.Reset();
        _rightGazeX.Reset();
        _rightGazeY.Reset();
        _leftDynamics.Reset();
        _rightDynamics.Reset();
        _winkLatch.Reset();
        _adaptiveBaseline.Reset();
    }

    public static float ResolveUnmeasuredPupilDiameter(int hostMajorVersion, float vrcft5NeutralPupilMm)
    {
        // VRCFT 6+ convention: write 0f when no real pupil diameter is measured.
        // VRCFT 5.x convention: write neutral 3.5f (configurable) so pupils stay neutral.
        return hostMajorVersion >= 6 ? 0f : Math.Clamp(vrcft5NeutralPupilMm, 1.0f, 8.0f);
    }

    public ResolvedEyesResult Resolve(
        ReadOnlySpan<float> shapes,
        EyeConfig config,
        float dtSeconds,
        int hostMajorVersion,
        float maxFaceActivity = 0f)
    {
        // Left eye: LookIn is toward nose (+X right), LookOut is away from nose (-X left).
        // Subtract differential rest offset AFTER opposing channels cancel common-mode sensor floor.
        float rawLeftX = shapes[(int)PicoShape.EyeLookInL] - shapes[(int)PicoShape.EyeLookOutL] - config.GazeRestOffsetX;
        float rawLeftY = shapes[(int)PicoShape.EyeLookUpL] - shapes[(int)PicoShape.EyeLookDownL] - config.GazeRestOffsetY;

        // Right eye: LookOut is away from nose (+X right), LookIn is toward nose (-X left).
        float rawRightX = shapes[(int)PicoShape.EyeLookOutR] - shapes[(int)PicoShape.EyeLookInR] - config.GazeRestOffsetX;
        float rawRightY = shapes[(int)PicoShape.EyeLookUpR] - shapes[(int)PicoShape.EyeLookDownR] - config.GazeRestOffsetY;

        float rawBlinkL = shapes[(int)PicoShape.EyeBlinkL];
        float rawBlinkR = shapes[(int)PicoShape.EyeBlinkR];

        // 1. Guarded adaptive baseline tracking (strictly gated on calm, centered, quiet rest)
        float rawConjX = 0.5f * (rawLeftX + rawRightX);
        float rawConjY = 0.5f * (rawLeftY + rawRightY);
        _adaptiveBaseline.Update(
            rawConjX,
            rawConjY,
            rawBlinkL,
            rawBlinkR,
            config.BlinkOpenThreshold,
            maxFaceActivity,
            dtSeconds,
            config.AdaptiveBaseline);

        float effectiveBlinkOpenThreshold = config.BlinkOpenThreshold;
        if (config.AdaptiveBaseline.Enabled)
        {
            rawLeftX -= _adaptiveBaseline.GazeDriftX;
            rawRightX -= _adaptiveBaseline.GazeDriftX;
            rawLeftY -= _adaptiveBaseline.GazeDriftY;
            rawRightY -= _adaptiveBaseline.GazeDriftY;
            effectiveBlinkOpenThreshold = Math.Clamp(
                config.BlinkOpenThreshold + _adaptiveBaseline.BlinkFloorDrift,
                0f,
                config.BlinkClosedThreshold - 0.01f);
        }

        // 2. Radial deadzone & asymmetric horizontal/vertical gaze gains
        (float lx, float ly) = ShapeStaticGaze(rawLeftX, rawLeftY, config);
        (float rx, float ry) = ShapeStaticGaze(rawRightX, rawRightY, config);

        // 3. Conjugate gaze decomposition + clamped vergence reconstruction
        if (config.Conjugate.Enabled)
        {
            ApplyConjugateAndClampedVergence(ref lx, ref ly, ref rx, ref ry, config.Conjugate);
        }

        // 4. Dual-state critically-damped dynamics (or legacy One-Euro fallback when Dynamics disabled).
        // EnableGazeFilter acts as the master temporal-filter toggle for full backward compatibility.
        if (config.EnableGazeFilter)
        {
            if (config.Dynamics.Enabled)
            {
                (lx, ly) = _leftDynamics.Update(lx, ly, dtSeconds, config.Dynamics);
                (rx, ry) = _rightDynamics.Update(rx, ry, dtSeconds, config.Dynamics);
            }
            else
            {
                lx = Math.Clamp(_leftGazeX.Filter(lx, dtSeconds, config.GazeFilterMinCutoff, config.GazeFilterBeta, config.GazeFilterDCutoff), -1f, 1f);
                ly = Math.Clamp(_leftGazeY.Filter(ly, dtSeconds, config.GazeFilterMinCutoff, config.GazeFilterBeta, config.GazeFilterDCutoff), -1f, 1f);
                rx = Math.Clamp(_rightGazeX.Filter(rx, dtSeconds, config.GazeFilterMinCutoff, config.GazeFilterBeta, config.GazeFilterDCutoff), -1f, 1f);
                ry = Math.Clamp(_rightGazeY.Filter(ry, dtSeconds, config.GazeFilterMinCutoff, config.GazeFilterBeta, config.GazeFilterDCutoff), -1f, 1f);
            }
        }

        // 5. PICO firmware quirk guard: single-eye wink collapse latch
        (float latchedBlinkL, float latchedBlinkR) = _winkLatch.Process(rawBlinkL, rawBlinkR, dtSeconds, config.WinkLatch);

        // 6. Eyelid openness remap + restrained physiological eyelid-gaze coupling
        float leftOpen = ComputeOpenness(latchedBlinkL, config, effectiveBlinkOpenThreshold);
        float rightOpen = ComputeOpenness(latchedBlinkR, config, effectiveBlinkOpenThreshold);

        if (config.EyelidGazeCoupling.Enabled)
        {
            leftOpen = ApplyEyelidGazeCoupling(leftOpen, ly, config.EyelidGazeCoupling);
            rightOpen = ApplyEyelidGazeCoupling(rightOpen, ry, config.EyelidGazeCoupling);
        }

        float pupilMm = ResolveUnmeasuredPupilDiameter(hostMajorVersion, config.Vrcft5NeutralPupilMm);

        return new ResolvedEyesResult(
            new ResolvedEyeState(lx, ly, leftOpen, pupilMm),
            new ResolvedEyeState(rx, ry, rightOpen, pupilMm));
    }

    public static void ApplyConjugateAndClampedVergence(
        ref float lx,
        ref float ly,
        ref float rx,
        ref float ry,
        EyeConjugateConfig cfg)
    {
        float avgX = 0.5f * (lx + rx);
        float avgY = 0.5f * (ly + ry);

        float maxV = MathF.Max(0f, cfg.MaxVergenceDelta);
        float wX = Math.Clamp(cfg.ConjugateWeightX, 0f, 1f);
        float wY = Math.Clamp(cfg.ConjugateWeightY, 0f, 1f);

        float halfDeltaX = Math.Clamp(0.5f * (lx - rx), -maxV, maxV) * (1f - wX);
        float halfDeltaY = Math.Clamp(0.5f * (ly - ry), -maxV, maxV) * (1f - wY);

        lx = Math.Clamp(avgX + halfDeltaX, -1f, 1f);
        rx = Math.Clamp(avgX - halfDeltaX, -1f, 1f);
        ly = Math.Clamp(avgY + halfDeltaY, -1f, 1f);
        ry = Math.Clamp(avgY - halfDeltaY, -1f, 1f);
    }

    public static float ApplyEyelidGazeCoupling(float openness, float gazeY, EyeEyelidGazeCouplingConfig cfg)
    {
        float open = Math.Clamp(openness, 0f, 1f);
        if (open <= 0f)
        {
            return 0f;
        }

        if (gazeY < 0f && cfg.DownwardDroopWeight > 0f && cfg.MaxDownwardDroop > 0f)
        {
            float droop = MathF.Min(cfg.MaxDownwardDroop, (-gazeY) * cfg.DownwardDroopWeight);
            return Math.Clamp(open * (1f - droop), 0f, 1f);
        }

        if (gazeY > 0f && cfg.UpwardLiftWeight > 0f)
        {
            float lift = gazeY * cfg.UpwardLiftWeight;
            return Math.Clamp(open + (lift * open * (1f - open)), 0f, 1f);
        }

        return open;
    }

    private static (float x, float y) ShapeStaticGaze(float rawX, float rawY, EyeConfig config)
    {
        float dzX = ApplyRadialDeadzoneComponent(rawX, rawY, config.GazeDeadzone, isX: true);
        float dzY = ApplyRadialDeadzoneComponent(rawX, rawY, config.GazeDeadzone, isX: false);

        float gainY = dzY >= 0f
            ? (config.GazeGainUp > 0f ? config.GazeGainUp : config.GazeGainY)
            : (config.GazeGainDown > 0f ? config.GazeGainDown : config.GazeGainY);

        float x = Math.Clamp(dzX * config.GazeGainX, -1f, 1f);
        float y = Math.Clamp(dzY * gainY, -1f, 1f);
        return (x, y);
    }

    private static float ApplyRadialDeadzoneComponent(float x, float y, float deadzone, bool isX)
    {
        if (deadzone <= 0f)
        {
            return isX ? x : y;
        }

        float mag = MathF.Sqrt((x * x) + (y * y));
        if (mag <= deadzone)
        {
            return 0f;
        }

        float scaledMag = Math.Clamp((mag - deadzone) / MathF.Max(1e-4f, 1f - deadzone), 0f, 1f);
        float factor = scaledMag / mag;
        return (isX ? x : y) * factor;
    }

    public static float ComputeOpenness(float blinkWeight, EyeConfig config, float? openThresholdOverride = null)
    {
        float blink = Math.Clamp(blinkWeight, 0f, 1f);
        if (blink >= config.BlinkClosedThreshold)
        {
            return 0f;
        }

        float openThreshold = Math.Clamp(openThresholdOverride ?? config.BlinkOpenThreshold, 0f, config.BlinkClosedThreshold - 0.01f);
        float normalizedBlink = blink <= openThreshold
            ? 0f
            : (blink - openThreshold) / MathF.Max(1e-4f, config.BlinkClosedThreshold - openThreshold);

        float openness = Math.Clamp(1f - normalizedBlink + config.OpennessBias, 0f, 1f);
        if (openness > 0f && MathF.Abs(config.OpennessGamma - 1f) > 1e-4f)
        {
            openness = MathF.Pow(openness, config.OpennessGamma);
        }

        return Math.Clamp(openness, 0f, 1f);
    }
}
