using System.Numerics;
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
public sealed class EyeResolver(SessionTuning? sessionTuning = null)
{
    private readonly SessionTuning _tuning = sessionTuning ?? SessionTuning.SpacePro;
    private readonly OneEuroFilter _leftGazeX = new();
    private readonly OneEuroFilter _leftGazeY = new();
    private readonly OneEuroFilter _rightGazeX = new();
    private readonly OneEuroFilter _rightGazeY = new();
    private readonly EyeGazeDynamics _leftDynamics = new();
    private readonly EyeGazeDynamics _rightDynamics = new();
    private readonly EyeWinkCollapseLatch _winkLatch = new();
    private readonly EyeAdaptiveBaselineTracker _adaptiveBaseline = new();

    private Vector4 _lastTarget;
    private float _closedTime;
    private bool _closed;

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
        _closed = false;
        _lastTarget = default;
        _closedTime = 0;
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
        float maxFaceActivity = 0f,
        CalibrationMode mode = CalibrationMode.Legacy,
        SessionCalibration? session = null,
        float smileBonus = 0)
    {
        float rawLeftX = shapes[(int)PicoShape.EyeLookInL] - shapes[(int)PicoShape.EyeLookOutL];
        float rawLeftY = shapes[(int)PicoShape.EyeLookUpL] - shapes[(int)PicoShape.EyeLookDownL];
        float rawRightX = shapes[(int)PicoShape.EyeLookOutR] - shapes[(int)PicoShape.EyeLookInR];
        float rawRightY = shapes[(int)PicoShape.EyeLookUpR] - shapes[(int)PicoShape.EyeLookDownR];
        float rawBlinkL = shapes[(int)PicoShape.EyeBlinkL];
        float rawBlinkR = shapes[(int)PicoShape.EyeBlinkR];
        float pupilMm = ResolveUnmeasuredPupilDiameter(hostMajorVersion, config.Vrcft5NeutralPupilMm);
        if (mode == CalibrationMode.Raw)
            return new(new(rawLeftX, rawLeftY, 1 - rawBlinkL, pupilMm), new(rawRightX, rawRightY, 1 - rawBlinkR, pupilMm));

        bool auto = mode == CalibrationMode.Auto;
        Vector2 center = auto ? session!.Center : new(config.GazeRestOffsetX, config.GazeRestOffsetY);
        Vector2 floor = auto ? session!.BlinkFloor : new(config.BlinkOpenThresholdL ?? config.BlinkOpenThreshold,
            config.BlinkOpenThresholdR ?? config.BlinkOpenThreshold);

        if (mode == CalibrationMode.Legacy && config.AdaptiveBaseline.Enabled)
        {
            _adaptiveBaseline.Update(0.5f * (rawLeftX + rawRightX) - center.X, 0.5f * (rawLeftY + rawRightY) - center.Y,
                rawBlinkL, rawBlinkR, config.BlinkOpenThreshold, maxFaceActivity, dtSeconds, config.AdaptiveBaseline);
            center += new Vector2(_adaptiveBaseline.GazeDriftX, _adaptiveBaseline.GazeDriftY);
            floor += new Vector2(_adaptiveBaseline.BlinkFloorDrift);
        }

        float leftOpen, rightOpen;
        float bilateral;
        if (mode == CalibrationMode.Legacy)
        {
            var (l, r) = _winkLatch.Process(rawBlinkL, rawBlinkR, dtSeconds, config.WinkLatch);
            leftOpen = ComputeOpenness(l, config, floor.X);
            rightOpen = ComputeOpenness(r, config, floor.Y);
            bilateral = 0;
        }
        else
        {
            float closed = auto ? _tuning.BlinkClosed : config.BlinkClosedThreshold;
            float l = NormalizeBlink(rawBlinkL, floor.X + smileBonus, closed);
            float r = NormalizeBlink(rawBlinkR, floor.Y + smileBonus, closed);
            bilateral = MathF.Min(l, r);
            (l, r) = _winkLatch.Process(l, r, dtSeconds, config.WinkLatch);
            leftOpen = ShapeOpenness(l, config);
            rightOpen = ShapeOpenness(r, config);
        }

        (float lx, float ly) = ShapeStaticGaze(rawLeftX - center.X, rawLeftY - center.Y, config, auto ? _tuning : null, center.Y);
        (float rx, float ry) = ShapeStaticGaze(rawRightX - center.X, rawRightY - center.Y, config, auto ? _tuning : null, center.Y);

        // 3. Conjugate gaze decomposition + clamped vergence reconstruction
        if (config.Conjugate.Enabled)
        {
            if (config.Conjugate.FollowOpenEye) FollowOpenEye(ref lx, ref ly, ref rx, ref ry, leftOpen, rightOpen);
            ApplyConjugateAndClampedVergence(ref lx, ref ly, ref rx, ref ry, config.Conjugate);
        }

        _closed = bilateral >= (_closed ? 0.80f : 0.90f);
        if (_closed)
        {
            _closedTime += dtSeconds;
            float decay = MathF.Exp(-MathF.Max(0f, _closedTime - 0.12f) / 0.12f);
            var held = decay * _lastTarget;
            (lx, ly, rx, ry) = (held.X, held.Y, held.Z, held.W);
        }
        else
        {
            _closedTime = 0;
            _lastTarget = new(lx, ly, rx, ry);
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

        if (config.EyelidGazeCoupling.Enabled)
        {
            leftOpen = ApplyEyelidGazeCoupling(leftOpen, ly, config.EyelidGazeCoupling);
            rightOpen = ApplyEyelidGazeCoupling(rightOpen, ry, config.EyelidGazeCoupling);
        }

        return new ResolvedEyesResult(
            new ResolvedEyeState(lx, ly, leftOpen, pupilMm),
            new ResolvedEyeState(rx, ry, rightOpen, pupilMm));
    }

    /// <summary>Blends the gaze of the eye that is more closed toward the other one. Equal lids change nothing.</summary>
    public static void FollowOpenEye(ref float lx, ref float ly, ref float rx, ref float ry, float leftOpen, float rightOpen)
    {
        // The pupil is hidden below about a tenth of full opening and safely visible from about half.
        static float Visible(float open) => Math.Clamp((open - 0.10f) / 0.35f, 0f, 1f);
        float lead = Visible(rightOpen) - Visible(leftOpen);
        if (lead > 0f)
        {
            lx += (rx - lx) * lead;
            ly += (ry - ly) * lead;
        }
        else if (lead < 0f)
        {
            rx += (rx - lx) * lead;
            ry += (ry - ly) * lead;
        }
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

    private static (float x, float y) ShapeStaticGaze(float rawX, float rawY, EyeConfig config, SessionTuning? auto, float centerY)
    {
        float dzX = ApplyRadialDeadzoneComponent(rawX, rawY, config.GazeDeadzone, isX: true);
        float dzY = ApplyRadialDeadzoneComponent(rawX, rawY, config.GazeDeadzone, isX: false);

        float gainY = dzY >= 0f
            ? (config.GazeGainUp > 0f ? config.GazeGainUp : config.GazeGainY)
            : (config.GazeGainDown > 0f ? config.GazeGainDown : config.GazeGainY);

        if (auto != null)
            gainY = auto.VerticalGain(centerY, dzY >= 0);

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

        return ShapeOpenness(normalizedBlink, config);
    }

    private static float NormalizeBlink(float value, float floor, float closed) =>
        value >= closed ? 1f : Math.Clamp((value - floor) / MathF.Max(0.25f, closed - floor), 0f, 1f);

    private static float ShapeOpenness(float normalizedBlink, EyeConfig config)
    {
        if (normalizedBlink >= 1f) return 0;
        float openness = Math.Clamp(1f - normalizedBlink + config.OpennessBias, 0f, 1f);
        if (openness > 0f && MathF.Abs(config.OpennessGamma - 1f) > 1e-4f)
        {
            openness = MathF.Pow(openness, config.OpennessGamma);
        }

        return Math.Clamp(openness, 0f, 1f);
    }
}
