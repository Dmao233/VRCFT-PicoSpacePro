using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.Processing;

/// <summary>
/// Guards against PICO firmware's single-eye wink collapse quirk: when one eye winks closed
/// while the open eye looks toward the FOV edge, the raw blink estimator can collapse both eyes
/// into a symmetric ~0.4-0.6 half-lidded fallback. This state machine latches clean asymmetric
/// winks and holds them across the collapse zone with a bounded safety timeout.
/// </summary>
public sealed class EyeWinkCollapseLatch
{
    private const float GapResetSeconds = 0.25f;

    private bool _armed;
    private float _latchedLeft;
    private float _latchedRight;
    private float _holdElapsedSeconds;

    public bool IsArmed => _armed;

    public void Reset()
    {
        _armed = false;
        _latchedLeft = 0f;
        _latchedRight = 0f;
        _holdElapsedSeconds = 0f;
    }

    public (float blinkL, float blinkR) Process(
        float rawBlinkL,
        float rawBlinkR,
        float dtSeconds,
        EyeWinkLatchConfig cfg)
    {
        float bL = float.IsFinite(rawBlinkL) ? Math.Clamp(rawBlinkL, 0f, 1f) : 0f;
        float bR = float.IsFinite(rawBlinkR) ? Math.Clamp(rawBlinkR, 0f, 1f) : 0f;

        if (!cfg.Enabled)
        {
            Reset();
            return (bL, bR);
        }

        if (!float.IsFinite(dtSeconds) || dtSeconds <= 0f || dtSeconds > GapResetSeconds)
        {
            Reset();
            return (bL, bR);
        }

        float high = cfg.TriggerHigh;
        float low = cfg.TriggerLow;

        // Clean asymmetric single-eye wink: arm / refresh latch
        bool leftWink = bL >= high && bR <= low;
        bool rightWink = bR >= high && bL <= low;
        if (leftWink || rightWink)
        {
            _armed = true;
            _latchedLeft = bL;
            _latchedRight = bR;
            _holdElapsedSeconds = 0f;
            return (bL, bR);
        }

        if (!_armed)
        {
            return (bL, bR);
        }

        // Release cleanly on genuine double blink or both eyes open
        if ((bL <= low && bR <= low) || (bL >= high && bR >= high))
        {
            Reset();
            return (bL, bR);
        }

        // Check symmetric collapse zone: both eyes mid-range and nearly equal
        bool inCollapseZone = bL >= cfg.CollapseLow && bL <= high
            && bR >= cfg.CollapseLow && bR <= high
            && MathF.Abs(bL - bR) <= cfg.SymmetryBand;

        if (inCollapseZone)
        {
            _holdElapsedSeconds += dtSeconds;
            if (_holdElapsedSeconds <= cfg.MaxHoldSeconds)
            {
                return (_latchedLeft, _latchedRight);
            }

            // Safety timeout expired: release so eyes can never stay stuck
            Reset();
            return (bL, bR);
        }

        // Outside collapse zone (e.g., clean asymmetric tracking resumed): release latch
        Reset();
        return (bL, bR);
    }
}
