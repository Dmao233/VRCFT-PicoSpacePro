using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.Processing;

/// <summary>
/// Converts PICO Space Pro's near-binary / flickering TongueOut signal into a continuous,
/// jitter-free animation using an activation floor, power curve, dropout hold window, and
/// asymmetric rise/fall smoothing.
/// </summary>
public sealed class TongueShaper
{
    private float _currentOutput;
    private float _heldTarget;
    private float _holdRemainingMs;

    public void Reset()
    {
        _currentOutput = 0f;
        _heldTarget = 0f;
        _holdRemainingMs = 0f;
    }

    public float Process(float rawTongueOut, TongueConfig config, float dtSeconds)
    {
        float clampedRaw = float.IsFinite(rawTongueOut) ? Math.Clamp(rawTongueOut, 0f, 1f) : 0f;
        if (!config.Enabled)
        {
            _currentOutput = clampedRaw;
            _heldTarget = clampedRaw;
            _holdRemainingMs = 0f;
            return clampedRaw;
        }

        // 1. Activation floor + curve shaping
        float shaped = 0f;
        if (clampedRaw > config.ActivationFloor)
        {
            float normalized = (clampedRaw - config.ActivationFloor) / MathF.Max(1e-4f, 1f - config.ActivationFloor);
            shaped = Math.Clamp(MathF.Pow(normalized, config.Gamma) * config.Gain, 0f, 1f);
        }

        float dtMs = float.IsFinite(dtSeconds) && dtSeconds > 0f
            ? Math.Clamp(dtSeconds * 1000f, 0.5f, 250f)
            : 11.1f;

        // 2. Dropout hold / hysteresis window
        float target = shaped;
        if (shaped >= config.HoldReleaseThreshold)
        {
            _heldTarget = shaped;
            _holdRemainingMs = config.HoldMs;
        }
        else if (_holdRemainingMs > 0f && _heldTarget > 0f)
        {
            _holdRemainingMs = MathF.Max(0f, _holdRemainingMs - dtMs);
            target = _heldTarget;
        }
        else
        {
            _heldTarget = 0f;
        }

        // 3. Asymmetric rise / fall exponential smoothing
        float timeConstantMs = target >= _currentOutput ? config.RiseTimeMs : config.FallTimeMs;
        if (timeConstantMs <= 0.1f)
        {
            _currentOutput = target;
        }
        else
        {
            float alpha = 1f - MathF.Exp(-dtMs / timeConstantMs);
            _currentOutput += (target - _currentOutput) * alpha;
        }

        _currentOutput = Math.Clamp(_currentOutput, 0f, 1f);
        return _currentOutput;
    }
}
