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
/// from PICO blendshapes with independent One-Euro smoothing for gaze coordinates.
/// </summary>
public sealed class EyeResolver
{
    private readonly OneEuroFilter _leftGazeX = new();
    private readonly OneEuroFilter _leftGazeY = new();
    private readonly OneEuroFilter _rightGazeX = new();
    private readonly OneEuroFilter _rightGazeY = new();

    public void Reset()
    {
        _leftGazeX.Reset();
        _leftGazeY.Reset();
        _rightGazeX.Reset();
        _rightGazeY.Reset();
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
        int hostMajorVersion)
    {
        // Left eye: LookIn is toward nose (+X right), LookOut is away from nose (-X left).
        // Subtract differential rest offset AFTER opposing channels cancel common-mode sensor floor.
        float rawLeftX = shapes[(int)PicoShape.EyeLookInL] - shapes[(int)PicoShape.EyeLookOutL] - config.GazeRestOffsetX;
        float rawLeftY = shapes[(int)PicoShape.EyeLookUpL] - shapes[(int)PicoShape.EyeLookDownL] - config.GazeRestOffsetY;

        // Right eye: LookOut is away from nose (+X right), LookIn is toward nose (-X left).
        float rawRightX = shapes[(int)PicoShape.EyeLookOutR] - shapes[(int)PicoShape.EyeLookInR] - config.GazeRestOffsetX;
        float rawRightY = shapes[(int)PicoShape.EyeLookUpR] - shapes[(int)PicoShape.EyeLookDownR] - config.GazeRestOffsetY;

        (float lx, float ly) = ShapeGaze(rawLeftX, rawLeftY, config, _leftGazeX, _leftGazeY, dtSeconds);
        (float rx, float ry) = ShapeGaze(rawRightX, rawRightY, config, _rightGazeX, _rightGazeY, dtSeconds);

        float leftOpen = ComputeOpenness(shapes[(int)PicoShape.EyeBlinkL], config);
        float rightOpen = ComputeOpenness(shapes[(int)PicoShape.EyeBlinkR], config);

        float pupilMm = ResolveUnmeasuredPupilDiameter(hostMajorVersion, config.Vrcft5NeutralPupilMm);

        return new ResolvedEyesResult(
            new ResolvedEyeState(lx, ly, leftOpen, pupilMm),
            new ResolvedEyeState(rx, ry, rightOpen, pupilMm));
    }

    private static (float x, float y) ShapeGaze(
        float rawX,
        float rawY,
        EyeConfig config,
        OneEuroFilter filterX,
        OneEuroFilter filterY,
        float dtSeconds)
    {
        float dzX = ApplyRadialDeadzoneComponent(rawX, rawY, config.GazeDeadzone, isX: true);
        float dzY = ApplyRadialDeadzoneComponent(rawX, rawY, config.GazeDeadzone, isX: false);

        float gainY = dzY >= 0f
            ? (config.GazeGainUp > 0f ? config.GazeGainUp : config.GazeGainY)
            : (config.GazeGainDown > 0f ? config.GazeGainDown : config.GazeGainY);

        float x = Math.Clamp(dzX * config.GazeGainX, -1f, 1f);
        float y = Math.Clamp(dzY * gainY, -1f, 1f);

        if (config.EnableGazeFilter)
        {
            x = Math.Clamp(filterX.Filter(x, dtSeconds, config.GazeFilterMinCutoff, config.GazeFilterBeta, config.GazeFilterDCutoff), -1f, 1f);
            y = Math.Clamp(filterY.Filter(y, dtSeconds, config.GazeFilterMinCutoff, config.GazeFilterBeta, config.GazeFilterDCutoff), -1f, 1f);
        }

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

    public static float ComputeOpenness(float blinkWeight, EyeConfig config)
    {
        float blink = Math.Clamp(blinkWeight, 0f, 1f);
        if (blink >= config.BlinkClosedThreshold)
        {
            return 0f;
        }

        float openThreshold = Math.Clamp(config.BlinkOpenThreshold, 0f, config.BlinkClosedThreshold - 0.01f);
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
