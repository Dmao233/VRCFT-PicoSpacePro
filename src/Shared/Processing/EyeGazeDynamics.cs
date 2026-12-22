using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.Processing;

/// <summary>
/// Dual-state critically-damped (zeta = 1.0) eye gaze dynamics engine with exact analytical
/// exponential integration. Eliminates 30 Hz staircase stepping while guaranteeing zero overshoot
/// on step responses and snappy 1-frame saccade onset.
/// </summary>
public sealed class EyeGazeDynamics
{
    private const float MinDtSeconds = 0.001f;
    private const float MaxDtSeconds = 0.100f;

    private bool _initialized;
    private float _posX;
    private float _posY;
    private float _velX;
    private float _velY;
    private float _prevTargetX;
    private float _prevTargetY;
    private float _activeFreqHz;

    public void Reset()
    {
        _initialized = false;
        _posX = 0f;
        _posY = 0f;
        _velX = 0f;
        _velY = 0f;
        _prevTargetX = 0f;
        _prevTargetY = 0f;
        _activeFreqHz = 0f;
    }

    public (float x, float y) Update(float targetX, float targetY, float dtSeconds, EyeGazeDynamicsConfig cfg)
    {
        if (!float.IsFinite(targetX) || !float.IsFinite(targetY))
        {
            return _initialized ? (_posX, _posY) : (0f, 0f);
        }

        float gapResetSec = MathF.Max(0.05f, cfg.GapResetMs / 1000f);
        if (!_initialized || !float.IsFinite(dtSeconds) || dtSeconds <= 0f || dtSeconds > gapResetSec)
        {
            _initialized = true;
            _posX = targetX;
            _posY = targetY;
            _velX = 0f;
            _velY = 0f;
            _prevTargetX = targetX;
            _prevTargetY = targetY;
            _activeFreqHz = cfg.FixationFrequencyHz;
            return (targetX, targetY);
        }

        float dt = Math.Clamp(dtSeconds, MinDtSeconds, MaxDtSeconds);

        // Detect saccade/active motion via both step displacement and instantaneous input speed
        // so 30 Hz staircase jumps and subtle intentional glances trigger fast onset immediately.
        float stepDx = targetX - _prevTargetX;
        float stepDy = targetY - _prevTargetY;
        float stepMag = MathF.Sqrt((stepDx * stepDx) + (stepDy * stepDy));
        float inputSpeed = stepMag / dt;

        float errDx = targetX - _posX;
        float errDy = targetY - _posY;
        float errMag = MathF.Sqrt((errDx * errDx) + (errDy * errDy));

        bool isSaccade = stepMag >= cfg.SaccadeStepThreshold
            || inputSpeed >= cfg.SaccadeSpeedThreshold
            || errMag >= (cfg.SaccadeStepThreshold * 1.5f);

        float fixFreq = MathF.Max(0.5f, cfg.FixationFrequencyHz);
        float sacFreq = MathF.Max(fixFreq, cfg.SaccadeFrequencyHz);

        if (isSaccade)
        {
            // Immediate 1-frame onset into saccade regime
            _activeFreqHz = sacFreq;
        }
        else
        {
            // Smoothly relax natural frequency back to calm fixation regime
            float blendTau = MathF.Max(0.005f, cfg.StateBlendTimeMs / 1000f);
            float alpha = 1f - MathF.Exp(-dt / blendTau);
            _activeFreqHz += (fixFreq - _activeFreqHz) * alpha;
        }

        float omega = 2f * MathF.PI * _activeFreqHz;

        StepCriticallyDampedAxis(ref _posX, ref _velX, targetX, omega, dt);
        StepCriticallyDampedAxis(ref _posY, ref _velY, targetY, omega, dt);

        _prevTargetX = targetX;
        _prevTargetY = targetY;

        _posX = Math.Clamp(_posX, -1f, 1f);
        _posY = Math.Clamp(_posY, -1f, 1f);
        return (_posX, _posY);
    }

    /// <summary>
    /// Exact analytical closed-form step for a critically-damped (zeta = 1.0) second-order spring:
    /// x'' + 2*w*x' + w^2*(x - target) = 0.
    /// Clamps incoming velocity toward the target to the critical no-overshoot envelope |v| <= w*|x0|
    /// so even dynamic frequency transitions strictly guarantee zero overshoot.
    /// </summary>
    internal static void StepCriticallyDampedAxis(
        ref float pos,
        ref float vel,
        float target,
        float omega,
        float dt)
    {
        float x0 = pos - target;

        // If moving toward target faster than critical envelope for current omega, clamp velocity
        // so c2 = v0 + omega * x0 never flips sign relative to x0 (mathematical zero-overshoot guarantee).
        if (x0 * vel < 0f)
        {
            float maxApproachSpeed = omega * MathF.Abs(x0);
            if (MathF.Abs(vel) > maxApproachSpeed)
            {
                vel = MathF.CopySign(maxApproachSpeed, vel);
            }
        }
        else if (MathF.Abs(x0) <= 1e-6f && MathF.Abs(vel) > 0f)
        {
            vel = 0f;
        }

        float expTerm = MathF.Exp(-omega * dt);
        float c1 = x0;
        float c2 = vel + (omega * x0);

        float nextOffset = (c1 + (c2 * dt)) * expTerm;
        float nextVel = (vel - (omega * c2 * dt)) * expTerm;

        // Guard against floating-point rounding crossing the target
        if (x0 != 0f && (nextOffset * x0) < 0f)
        {
            nextOffset = 0f;
            nextVel = 0f;
        }

        pos = target + nextOffset;
        vel = nextVel;
    }
}
