using System.Text.Json;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class FlagshipEyeEngineTests
{
    [Fact]
    public void EyeGazeDynamics_StepResponse_HasZeroOvershoot_FastSaccade_AndSmooth30HzDeblocking()
    {
        var dynamics = new EyeGazeDynamics();
        EyeGazeDynamicsConfig cfg = ConfigPresets.CreatePspDefault().Eye.Dynamics;
        float dt = 1f / 90f;

        // Initialize at origin
        (float x0, float y0) = dynamics.Update(0f, 0f, dt, cfg);
        Assert.Equal(0f, x0);
        Assert.Equal(0f, y0);

        // Step to +0.80: verify strictly 0% overshoot across 40 frames and >=80% convergence by frame 2 (~22ms)
        const float target = 0.80f;
        float maxSeen = 0f;
        float after2Frames = 0f;
        for (int i = 1; i <= 40; i++)
        {
            (float x, _) = dynamics.Update(target, 0f, dt, cfg);
            Assert.True(x <= target + 1e-5f, $"Detected overshoot on frame {i}: {x} > {target}");
            if (x > maxSeen) maxSeen = x;
            if (i == 2) after2Frames = x;
        }

        Assert.True(after2Frames >= target * 0.78f, $"Expected crisp saccade onset by 2 frames (~22ms), got {after2Frames}/{target}");
        Assert.InRange(maxSeen, target - 0.005f, target + 1e-5f);

        // Negative step to -0.60: verify strictly 0% overshoot in negative direction
        const float negTarget = -0.60f;
        for (int i = 1; i <= 40; i++)
        {
            (float x, _) = dynamics.Update(negTarget, 0f, dt, cfg);
            Assert.True(x >= negTarget - 1e-5f, $"Detected negative overshoot on frame {i}: {x} < {negTarget}");
        }

        // 30 Hz stepped input at 90 Hz packet rate (each value held for 3 frames) must produce smooth intermediate frames
        dynamics.Reset();
        dynamics.Update(0f, 0f, dt, cfg);
        float[] steps30Hz = [0.15f, 0.15f, 0.15f, 0.30f, 0.30f, 0.30f, 0.45f, 0.45f, 0.45f];
        float prev = 0f;
        int movingIntermediateFrames = 0;
        for (int i = 0; i < steps30Hz.Length; i++)
        {
            (float x, _) = dynamics.Update(steps30Hz[i], 0f, dt, cfg);
            if (i % 3 != 0 && MathF.Abs(x - prev) > 0.005f)
            {
                movingIntermediateFrames++;
            }

            prev = x;
        }

        Assert.True(movingIntermediateFrames >= 4, $"Expected smooth intermediate frames on 30 Hz stepped input, got {movingIntermediateFrames}");

        // Packet gap > GapResetMs (150ms) snaps cleanly to new sample with zero velocity
        (float snappedX, float snappedY) = dynamics.Update(-0.25f, 0.10f, dtSeconds: 0.20f, cfg);
        Assert.Equal(-0.25f, snappedX, precision: 5);
        Assert.Equal(0.10f, snappedY, precision: 5);
        (float nextX, float nextY) = dynamics.Update(-0.25f, 0.10f, dt, cfg);
        Assert.Equal(-0.25f, nextX, precision: 5);
        Assert.Equal(0.10f, nextY, precision: 5);
    }

    [Fact]
    public void ConjugateAndClampedVergence_AveragesVerticalNoise_PreservesNormalVergence_AndClampsCrossEye()
    {
        EyeConjugateConfig cfg = ConfigPresets.CreatePspDefault().Eye.Conjugate;

        // 1. Vertical anti-phase noise (+0.10 on L, -0.10 on R around 0.20) is strongly attenuated
        float lx = 0.20f, ly = 0.30f, rx = 0.20f, ry = 0.10f;
        EyeResolver.ApplyConjugateAndClampedVergence(ref lx, ref ly, ref rx, ref ry, cfg);
        Assert.True(MathF.Abs(ly - ry) < 0.045f, $"Expected vertical noise attenuation, got |{ly} - {ry}|");
        Assert.Equal(0.20f, 0.5f * (ly + ry), precision: 4);

        // 2. Moderate convergence within MaxVergenceDelta (0.15) is preserved naturally
        lx = 0.10f; ly = 0f; rx = -0.10f; ry = 0f; // halfDelta = 0.10 <= 0.15
        EyeResolver.ApplyConjugateAndClampedVergence(ref lx, ref ly, ref rx, ref ry, cfg);
        Assert.True(lx > 0f && rx < 0f, $"Expected preserved vergence direction: L={lx}, R={rx}");
        Assert.Equal(0.045f, lx, precision: 4); // 0.10 * (1 - 0.55) = 0.045
        Assert.Equal(-0.045f, rx, precision: 4);

        // 3. Extreme cross-eyed/wall-eyed drift (halfDelta = 0.60 > 0.15) is clamped by MaxVergenceDelta
        lx = 0.60f; ly = 0f; rx = -0.60f; ry = 0f;
        EyeResolver.ApplyConjugateAndClampedVergence(ref lx, ref ly, ref rx, ref ry, cfg);
        float maxExpectedHalf = cfg.MaxVergenceDelta * (1f - cfg.ConjugateWeightX);
        Assert.True(MathF.Abs(lx - rx) <= (2f * maxExpectedHalf) + 1e-4f,
            $"Expected clamped vergence <= {2f * maxExpectedHalf}, got {MathF.Abs(lx - rx)}");
    }

    [Fact]
    public void EyelidGazeCoupling_AppliesRestrainedDownwardDroop_PreservesBlinks_AndSupportsZeroWeight()
    {
        EyeEyelidGazeCouplingConfig cfg = ConfigPresets.CreatePspDefault().Eye.EyelidGazeCoupling;

        Assert.Equal(0f, cfg.DownwardDroopWeight);
        cfg.DownwardDroopWeight = 0.12f;
        // Looking down at -0.80 gently lowers open eyelid without forcing closure
        float openDown = EyeResolver.ApplyEyelidGazeCoupling(1.0f, gazeY: -0.80f, cfg);
        Assert.InRange(openDown, 0.85f, 0.94f);

        // Full blink (openness == 0) remains strictly 0 regardless of gaze
        Assert.Equal(0f, EyeResolver.ApplyEyelidGazeCoupling(0f, gazeY: 0.90f, cfg));
        Assert.Equal(0f, EyeResolver.ApplyEyelidGazeCoupling(0f, gazeY: -0.90f, cfg));

        // Setting weights to 0 disables coupling cleanly
        var zeroCfg = new EyeEyelidGazeCouplingConfig
        {
            Enabled = true,
            DownwardDroopWeight = 0f,
            UpwardLiftWeight = 0f,
            MaxDownwardDroop = 0.18f
        };
        Assert.Equal(1.0f, EyeResolver.ApplyEyelidGazeCoupling(1.0f, gazeY: -0.90f, zeroCfg), precision: 5);
        Assert.Equal(0.60f, EyeResolver.ApplyEyelidGazeCoupling(0.60f, gazeY: 0.90f, zeroCfg), precision: 5);
    }

    [Fact]
    public void AdaptiveBaseline_ConvergesSlowlyAtCalmRest_RejectsIntentionalExpressions_AndRespectsGuardrails()
    {
        var tracker = new EyeAdaptiveBaselineTracker();
        EyeAdaptiveBaselineConfig cfg = ConfigPresets.CreatePspDefault().Eye.AdaptiveBaseline;
        float dt = 1f / 90f;

        // 1. Intentional off-center gaze (0.35 > CenterRadius 0.12) must NEVER drift baseline
        for (int i = 0; i < 450; i++) // 5 seconds
        {
            tracker.Update(0.35f, -0.25f, 0.10f, 0.10f, 0.125f, maxFaceActivity: 0f, dt, cfg);
        }

        Assert.Equal(0f, tracker.GazeDriftX, precision: 5);
        Assert.Equal(0f, tracker.GazeDriftY, precision: 5);

        // 2. Active smiling/expression (maxFaceActivity = 0.45 > 0.18) near center must NEVER drift baseline
        for (int i = 0; i < 450; i++)
        {
            tracker.Update(0.04f, -0.03f, 0.10f, 0.10f, 0.125f, maxFaceActivity: 0.45f, dt, cfg);
        }

        Assert.Equal(0f, tracker.GazeDriftX, precision: 5);
        Assert.Equal(0f, tracker.GazeDriftY, precision: 5);

        // 3. Calm centered rest with +0.04 X / -0.03 Y headset-shift offset converges slowly after settle window
        for (int i = 0; i < 90 * 25; i++) // 25 seconds calm rest
        {
            tracker.Update(0.04f, -0.03f, 0.145f, 0.145f, 0.125f, maxFaceActivity: 0.02f, dt, cfg);
        }

        Assert.InRange(tracker.GazeDriftX, 0.020f, 0.041f);
        Assert.InRange(tracker.GazeDriftY, -0.031f, -0.015f);
        Assert.InRange(tracker.BlinkFloorDrift, 0.008f, 0.021f);

        // 4. Hard guardrail clamp: even a persistent 0.10 offset within CenterRadius (0.12) never exceeds MaxGazeDriftCorrection (0.06)
        for (int i = 0; i < 90 * 120; i++)
        {
            tracker.Update(0.10f, -0.10f, 0.25f, 0.25f, 0.125f, maxFaceActivity: 0f, dt, cfg);
        }

        Assert.True(MathF.Abs(tracker.GazeDriftX) <= cfg.MaxGazeDriftCorrection + 1e-5f);
        Assert.True(MathF.Abs(tracker.GazeDriftY) <= cfg.MaxGazeDriftCorrection + 1e-5f);
        Assert.True(MathF.Abs(tracker.BlinkFloorDrift) <= cfg.MaxBlinkFloorCorrection + 1e-5f);
    }

    [Fact]
    public void WinkCollapseLatch_ArmsOnCleanWink_HoldsCollapseZone_ReleasesOnDoubleBlinkOrOpen_AndTimesOut()
    {
        var latch = new EyeWinkCollapseLatch();
        EyeWinkLatchConfig cfg = ConfigPresets.CreatePspDefault().Eye.WinkLatch;
        float dt = 1f / 90f;

        // 1. Clean left wink arms latch
        (float bL, float bR) = latch.Process(0.82f, 0.10f, dt, cfg);
        Assert.True(latch.IsArmed);
        Assert.Equal(0.82f, bL, precision: 4);
        Assert.Equal(0.10f, bR, precision: 4);

        // 2. Firmware symmetric collapse zone (0.48, 0.50) emits latched clean wink
        (bL, bR) = latch.Process(0.48f, 0.50f, dt, cfg);
        Assert.True(latch.IsArmed);
        Assert.Equal(0.82f, bL, precision: 4);
        Assert.Equal(0.10f, bR, precision: 4);

        // 3. Genuine double blink releases cleanly
        (bL, bR) = latch.Process(0.86f, 0.88f, dt, cfg);
        Assert.False(latch.IsArmed);
        Assert.Equal(0.86f, bL, precision: 4);
        Assert.Equal(0.88f, bR, precision: 4);

        // 4. Re-arm on right wink, then both eyes open releases cleanly
        latch.Process(0.12f, 0.80f, dt, cfg);
        Assert.True(latch.IsArmed);
        (bL, bR) = latch.Process(0.12f, 0.15f, dt, cfg);
        Assert.False(latch.IsArmed);
        Assert.Equal(0.12f, bL, precision: 4);
        Assert.Equal(0.15f, bR, precision: 4);

        // 5. Safety timeout: stuck in collapse zone past MaxHoldSeconds releases cleanly
        latch.Process(0.80f, 0.10f, dt, cfg);
        Assert.True(latch.IsArmed);
        int framesForTimeout = (int)MathF.Ceiling((cfg.MaxHoldSeconds + 0.1f) / dt);
        for (int i = 0; i < framesForTimeout; i++)
        {
            (bL, bR) = latch.Process(0.49f, 0.51f, dt, cfg);
        }

        Assert.False(latch.IsArmed);
        Assert.Equal(0.49f, bL, precision: 4);
        Assert.Equal(0.51f, bR, precision: 4);
    }

    [Fact]
    public void MouthLeftRightDifferential_EliminatesOpposingBleed_WhilePreservingDominantShift()
    {
        PicoSpaceProConfig cfg = ConfigPresets.CreatePersonal();
        cfg.Coupling.Enabled = true;
        cfg.Coupling.MouthLeftRightDifferential = true;
        cfg.Coupling.MouthLeftRightDifferentialStrength = 1.0f;

        var pipeline = new PspSignalPipeline(cfg);
        float[] raw = new float[PicoShapeConstants.ShapeCount];
        raw[(int)PicoShape.MouthLeft] = 0.72f;
        raw[(int)PicoShape.MouthRight] = 0.25f;

        ProcessedTrackingResult res = pipeline.Process(raw, 1f / 90f, hostMajorVersion: 6);
        Assert.Equal(0.47f, res.ProcessedPicoShapes[(int)PicoShape.MouthLeft], precision: 4);
        Assert.Equal(0.0f, res.ProcessedPicoShapes[(int)PicoShape.MouthRight], precision: 4);
    }

    [Fact]
    public void LegacyV102ConfigJson_DeserializesCleanly_WithSafeV110Defaults()
    {
        const string legacyV102Json = """
        {
          "Preset": "PspDefault",
          "Eye": {
            "GazeGainX": 1.4,
            "GazeGainY": 2.0,
            "GazeDeadzone": 0.003,
            "EnableGazeFilter": true,
            "BlinkOpenThreshold": 0.125,
            "BlinkClosedThreshold": 0.85
          },
          "Coupling": {
            "Enabled": true,
            "FrownJawAttenuation": 0.45
          }
        }
        """;

        PicoSpaceProConfig? cfg = JsonSerializer.Deserialize<PicoSpaceProConfig>(
            legacyV102Json,
            PicoSpaceProConfig.SerializerOptions);

        Assert.NotNull(cfg);
        List<string> warnings = cfg!.ValidateAndSanitize();
        Assert.Empty(warnings);

        Assert.Equal(1.4f, cfg.Eye.GazeGainX, precision: 4);
        Assert.NotNull(cfg.Eye.Dynamics);
        Assert.True(cfg.Eye.Dynamics.Enabled);
        Assert.NotNull(cfg.Eye.Conjugate);
        Assert.True(cfg.Eye.Conjugate.Enabled);
        Assert.NotNull(cfg.Eye.EyelidGazeCoupling);
        Assert.True(cfg.Eye.EyelidGazeCoupling.Enabled);
        Assert.NotNull(cfg.Eye.AdaptiveBaseline);
        Assert.True(cfg.Eye.AdaptiveBaseline.Enabled);
        Assert.NotNull(cfg.Eye.WinkLatch);
        Assert.True(cfg.Eye.WinkLatch.Enabled);
        Assert.True(cfg.Coupling.MouthLeftRightDifferential);

        var pipeline = new PspSignalPipeline(cfg);
        ProcessedTrackingResult res = pipeline.Process(new float[PicoShapeConstants.ShapeCount], 1f / 90f, 6);
        Assert.Equal(0f, res.LeftEye.PupilDiameterMm);
        Assert.Equal(1.0f, res.LeftEye.Openness, precision: 4);
    }
}
