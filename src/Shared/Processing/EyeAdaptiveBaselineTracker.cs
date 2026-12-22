using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.Processing;

/// <summary>
/// Strictly gated slow adaptive baseline tracker that compensates small headset-shift residual
/// drift on neutral gaze (X, Y) and blink rest floor without ever absorbing intentional glances
/// or facial expressions.
/// </summary>
public sealed class EyeAdaptiveBaselineTracker
{
    private const float GapResetSeconds = 0.25f;

    private bool _hasPrevSample;
    private float _prevGazeX;
    private float _prevGazeY;
    private float _settleElapsedSeconds;

    private float _gazeDriftX;
    private float _gazeDriftY;
    private float _blinkFloorDrift;

    public float GazeDriftX => _gazeDriftX;
    public float GazeDriftY => _gazeDriftY;
    public float BlinkFloorDrift => _blinkFloorDrift;

    public void Reset()
    {
        _hasPrevSample = false;
        _prevGazeX = 0f;
        _prevGazeY = 0f;
        _settleElapsedSeconds = 0f;
        _gazeDriftX = 0f;
        _gazeDriftY = 0f;
        _blinkFloorDrift = 0f;
    }

    public void Update(
        float rawConjugateGazeX,
        float rawConjugateGazeY,
        float rawBlinkL,
        float rawBlinkR,
        float configuredBlinkOpenThreshold,
        float maxFaceActivity,
        float dtSeconds,
        EyeAdaptiveBaselineConfig cfg)
    {
        if (!cfg.Enabled)
        {
            _settleElapsedSeconds = 0f;
            return;
        }

        if (!float.IsFinite(rawConjugateGazeX) || !float.IsFinite(rawConjugateGazeY)
            || !float.IsFinite(dtSeconds) || dtSeconds <= 0f || dtSeconds > GapResetSeconds)
        {
            _hasPrevSample = false;
            _settleElapsedSeconds = 0f;
            return;
        }

        float gazeSpeed = 0f;
        if (_hasPrevSample)
        {
            float dx = rawConjugateGazeX - _prevGazeX;
            float dy = rawConjugateGazeY - _prevGazeY;
            gazeSpeed = MathF.Sqrt((dx * dx) + (dy * dy)) / dtSeconds;
        }

        _prevGazeX = rawConjugateGazeX;
        _prevGazeY = rawConjugateGazeY;
        _hasPrevSample = true;

        // Gate 1: Steady fixation near neutral center
        bool nearCenter = MathF.Abs(rawConjugateGazeX) < cfg.CenterRadius
            && MathF.Abs(rawConjugateGazeY) < cfg.CenterRadius;
        bool steadyGaze = gazeSpeed <= cfg.MaxGazeSpeed;

        // Gate 2: Both eyes calmly open (no blink, wink, or hard squint)
        bool calmlyOpen = rawBlinkL <= cfg.MaxBlinkForRest && rawBlinkR <= cfg.MaxBlinkForRest;

        // Gate 3: Upper/lower face activity is quiet (never absorb intentional expressions)
        bool quietFace = maxFaceActivity <= cfg.MaxFaceActivity;

        if (!(nearCenter && steadyGaze && calmlyOpen && quietFace))
        {
            _settleElapsedSeconds = 0f;
            return;
        }

        _settleElapsedSeconds += dtSeconds;
        if (_settleElapsedSeconds < cfg.SettleSeconds)
        {
            return;
        }

        float tau = MathF.Max(1.0f, cfg.TimeConstantSeconds);
        float alpha = 1f - MathF.Exp(-dtSeconds / tau);

        float maxGaze = MathF.Max(0f, cfg.MaxGazeDriftCorrection);
        _gazeDriftX = Math.Clamp(_gazeDriftX + ((rawConjugateGazeX - _gazeDriftX) * alpha), -maxGaze, maxGaze);
        _gazeDriftY = Math.Clamp(_gazeDriftY + ((rawConjugateGazeY - _gazeDriftY) * alpha), -maxGaze, maxGaze);

        float maxBlink = MathF.Max(0f, cfg.MaxBlinkFloorCorrection);
        if (maxBlink > 0f)
        {
            float meanBlink = 0.5f * (rawBlinkL + rawBlinkR);
            float residualBlink = meanBlink - configuredBlinkOpenThreshold;
            _blinkFloorDrift = Math.Clamp(_blinkFloorDrift + ((residualBlink - _blinkFloorDrift) * alpha), -maxBlink, maxBlink);
        }
    }
}
