namespace VRCFT.PicoSpacePro.Processing;

/// <summary>
/// Adaptive One-Euro low-pass filter (Casiez et al., CHI 2012) for suppressing rest jitter
/// while preserving crisp response on fast saccades, blinks, and expression transitions.
/// </summary>
public sealed class OneEuroFilter
{
    private const float ResetGapSeconds = 0.5f;
    private const float MinDtSeconds = 1e-4f;
    private const float MaxDtSeconds = 0.25f;

    private bool _initialized;
    private float _prevRaw;
    private float _prevFiltered;
    private float _prevDerivative;

    public void Reset()
    {
        _initialized = false;
        _prevRaw = 0f;
        _prevFiltered = 0f;
        _prevDerivative = 0f;
    }

    public float Filter(float value, float dtSeconds, float minCutoff, float beta, float dCutoff)
    {
        if (!float.IsFinite(value))
        {
            return _initialized ? _prevFiltered : 0f;
        }

        if (!_initialized || !float.IsFinite(dtSeconds) || dtSeconds <= 0f || dtSeconds > ResetGapSeconds)
        {
            _initialized = true;
            _prevRaw = value;
            _prevFiltered = value;
            _prevDerivative = 0f;
            return value;
        }

        float dt = Math.Clamp(dtSeconds, MinDtSeconds, MaxDtSeconds);

        float rawDerivative = (value - _prevRaw) / dt;
        float alphaD = ComputeAlpha(dCutoff, dt);
        float filteredDerivative = Lerp(_prevDerivative, rawDerivative, alphaD);

        float cutoff = MathF.Max(0.01f, minCutoff + (beta * MathF.Abs(filteredDerivative)));
        float alpha = ComputeAlpha(cutoff, dt);
        float filtered = Lerp(_prevFiltered, value, alpha);

        _prevRaw = value;
        _prevDerivative = filteredDerivative;
        _prevFiltered = filtered;
        return filtered;
    }

    private static float ComputeAlpha(float cutoffHz, float dt)
    {
        float safeCutoff = MathF.Max(0.01f, cutoffHz);
        float tau = 1.0f / (2.0f * MathF.PI * safeCutoff);
        return 1.0f / (1.0f + (tau / dt));
    }

    private static float Lerp(float a, float b, float t) => a + ((b - a) * t);
}
