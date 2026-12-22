using VRCFaceTracking.Core.Params.Expressions;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Mapping;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class SignalPipelineTests
{
    [Fact]
    public void EyeResolver_RespectsVrcft6AndVrcft5PupilConvention_AndOpennessThresholds()
    {
        var cfg = new EyeConfig
        {
            GazeGainX = 1.0f,
            GazeGainY = 1.0f,
            GazeDeadzone = 0.0f,
            EnableGazeFilter = false,
            Conjugate = new EyeConjugateConfig { Enabled = false },
            EyelidGazeCoupling = new EyeEyelidGazeCouplingConfig { Enabled = false },
            AdaptiveBaseline = new EyeAdaptiveBaselineConfig { Enabled = false },
            WinkLatch = new EyeWinkLatchConfig { Enabled = false },
            OpennessBias = 0.05f,
            OpennessGamma = 0.90f,
            BlinkOpenThreshold = 0.05f,
            BlinkClosedThreshold = 0.80f,
            Vrcft5NeutralPupilMm = 3.5f
        };

        float[] shapes = new float[PicoShapeConstants.ShapeCount];
        shapes[(int)PicoShape.EyeLookInL] = 0.6f;   // Left eye looking right (+X)
        shapes[(int)PicoShape.EyeLookOutR] = 0.6f;  // Right eye looking right (+X)
        shapes[(int)PicoShape.EyeLookUpL] = 0.3f;
        shapes[(int)PicoShape.EyeBlinkL] = 0.04f;   // Below open threshold -> fully open
        shapes[(int)PicoShape.EyeBlinkR] = 0.85f;   // Above closed threshold -> strictly 0

        var resolver = new EyeResolver();
        ResolvedEyesResult v6 = resolver.Resolve(shapes, cfg, 1f / 90f, hostMajorVersion: 6);
        ResolvedEyesResult v5 = resolver.Resolve(shapes, cfg, 1f / 90f, hostMajorVersion: 5);

        Assert.Equal(0.6f, v6.Left.GazeX, precision: 4);
        Assert.Equal(0.6f, v6.Right.GazeX, precision: 4);
        Assert.Equal(0.3f, v6.Left.GazeY, precision: 4);
        Assert.Equal(1.0f, v6.Left.Openness, precision: 4);
        Assert.Equal(0.0f, v6.Right.Openness, precision: 4);

        // VRCFT 6 writes 0f when no pupil diameter is measured; VRCFT 5 writes neutral 3.5f
        Assert.Equal(0f, v6.Left.PupilDiameterMm);
        Assert.Equal(0f, v6.Right.PupilDiameterMm);
        Assert.Equal(3.5f, v5.Left.PupilDiameterMm);
        Assert.Equal(3.5f, v5.Right.PupilDiameterMm);
    }

    [Fact]
    public void OneEuroFilter_ReducesRestJitter_AndTracksFastStep()
    {
        var filter = new OneEuroFilter();
        float dt = 1f / 90f;

        // High-frequency small jitter around 0.10
        var raw = new List<float>();
        var filtered = new List<float>();
        for (int i = 0; i < 60; i++)
        {
            float sample = 0.10f + ((i % 2 == 0 ? 1 : -1) * 0.03f);
            raw.Add(sample);
            filtered.Add(filter.Filter(sample, dt, minCutoff: 1.5f, beta: 10f, dCutoff: 1.0f));
        }

        float rawRange = raw.Skip(10).Max() - raw.Skip(10).Min();
        float filteredRange = filtered.Skip(10).Max() - filtered.Skip(10).Min();
        Assert.True(filteredRange < rawRange * 0.45f, $"Expected jitter reduction: raw={rawRange}, filtered={filteredRange}");

        // Fast step to 1.0 should converge rapidly due to beta
        float stepOut = 0f;
        for (int i = 0; i < 8; i++)
        {
            stepOut = filter.Filter(1.0f, dt, minCutoff: 1.5f, beta: 10f, dCutoff: 1.0f);
        }

        Assert.True(stepOut > 0.85f, $"Expected crisp step tracking, got {stepOut}");
    }

    [Fact]
    public void TongueShaper_SmoothsBinaryInput_AndHoldsAcrossShortDropouts()
    {
        var cfg = new TongueConfig
        {
            Enabled = true,
            ActivationFloor = 0.05f,
            Gain = 1.0f,
            Gamma = 1.0f,
            RiseTimeMs = 40f,
            FallTimeMs = 100f,
            HoldMs = 80f,
            HoldReleaseThreshold = 0.10f
        };

        var shaper = new TongueShaper();
        float dt = 1f / 90f; // ~11.1ms per frame

        // Binary step 0 -> 1 should rise continuously rather than snapping to 1.0 on frame 1
        float first = shaper.Process(1.0f, cfg, dt);
        Assert.InRange(first, 0.1f, 0.5f);

        float steady = first;
        for (int i = 0; i < 20; i++)
        {
            steady = shaper.Process(1.0f, cfg, dt);
        }

        Assert.True(steady > 0.90f);

        // 4 frames (~44ms < 80ms HoldMs) of dropout to 0.0 should stay held high
        float duringDropout = steady;
        for (int i = 0; i < 4; i++)
        {
            duringDropout = shaper.Process(0.0f, cfg, dt);
        }

        Assert.True(duringDropout > 0.85f, $"Expected hold window to prevent flicker, got {duringDropout}");

        // Sustained 0.0 well past HoldMs should smoothly retract toward 0
        float retracted = duringDropout;
        for (int i = 0; i < 40; i++)
        {
            retracted = shaper.Process(0.0f, cfg, dt);
        }

        Assert.True(retracted < 0.10f, $"Expected tongue retraction after hold expires, got {retracted}");
    }

    [Fact]
    public void PspSignalPipeline_AppliesCurveSymmetryAndCouplingGuards()
    {
        PicoSpaceProConfig cfg = ConfigPresets.CreatePersonal();
        cfg.Symmetry.Enabled = true;
        cfg.Symmetry.BlendFactor = 0.5f;
        cfg.Symmetry.MaxDeltaForBlend = 0.35f;
        cfg.Coupling.Enabled = true;
        cfg.Coupling.FrownJawAttenuation = 0.6f;
        cfg.Coupling.SquintBlinkProtection = 0.8f;
        cfg.Channels[nameof(PicoShape.JawOpen)] = new ChannelCurveConfig
        {
            Offset = 0.10f,
            Deadzone = 0.05f,
            Gain = 1.2f,
            Gamma = 1.0f,
            Min = 0f,
            Max = 1f
        };

        var pipeline = new PspSignalPipeline(cfg);
        float[] raw = new float[PicoShapeConstants.ShapeCount];
        raw[(int)PicoShape.JawOpen] = 0.60f;
        raw[(int)PicoShape.MouthFrownL] = 0.50f;
        raw[(int)PicoShape.MouthFrownR] = 0.50f;
        raw[(int)PicoShape.EyeBlinkL] = 1.0f;
        raw[(int)PicoShape.EyeSquintL] = 0.50f;
        // Slight asymmetry (delta=0.10 < 0.35) should softly blend
        raw[(int)PicoShape.MouthSmileL] = 0.60f;
        raw[(int)PicoShape.MouthSmileR] = 0.50f;

        ProcessedTrackingResult res = pipeline.Process(raw, 1f / 90f, hostMajorVersion: 6);

        // JawOpen curve: shifted=0.50, denom=0.85, norm=(0.50-0.05)/0.85=0.5294, *1.2=0.6353
        Assert.InRange(res.ProcessedPicoShapes[(int)PicoShape.JawOpen], 0.62f, 0.65f);
        // Frown attenuated by JawOpen
        Assert.True(res.ProcessedPicoShapes[(int)PicoShape.MouthFrownL] < 0.35f);
        // Squint protected under full blink
        Assert.True(res.ProcessedPicoShapes[(int)PicoShape.EyeSquintL] <= 0.11f);
        // Smile L/R softly blended closer than 0.10 apart
        float smileDelta = MathF.Abs(res.ProcessedPicoShapes[(int)PicoShape.MouthSmileL] - res.ProcessedPicoShapes[(int)PicoShape.MouthSmileR]);
        Assert.True(smileDelta < 0.09f);
    }

    [Fact]
    public void ApplyToBuffers_RespectsStrictOwnershipBoundaries()
    {
        var leftEye = new ResolvedEyeState(0f, 0f, 0.77f, 3.5f);
        var rightEye = new ResolvedEyeState(0f, 0f, 0.66f, 3.5f);
        float[] shapes = new float[88];
        shapes[(int)UnifiedExpressions.JawOpen] = 0.44f;
        shapes[(int)UnifiedExpressions.SoftPalateClose] = 0.91f;
        shapes[(int)UnifiedExpressions.TongueUp] = 0.55f;

        var processed = new ProcessedTrackingResult
        {
            LeftEye = new ResolvedEyeState(0.2f, 0.1f, 0.9f, 0f),
            RightEye = new ResolvedEyeState(0.2f, 0.1f, 0.8f, 0f),
            HasExternalTongue = false
        };
        processed.UnifiedShapes[(int)UnifiedExpressions.JawOpen] = 0.88f;

        // Face-only ownership: Eye must remain untouched, unowned SoftPalateClose & TongueUp must remain untouched
        UnifiedTrackingWriter.ApplyToBuffers(ref leftEye, ref rightEye, shapes, processed, ownsEye: false, ownsFace: true);
        Assert.Equal(0.77f, leftEye.Openness, precision: 4);
        Assert.Equal(0.66f, rightEye.Openness, precision: 4);
        Assert.Equal(0.88f, shapes[(int)UnifiedExpressions.JawOpen], precision: 4);
        Assert.Equal(0.91f, shapes[(int)UnifiedExpressions.SoftPalateClose], precision: 4);
        Assert.Equal(0.55f, shapes[(int)UnifiedExpressions.TongueUp], precision: 4);

        // Eye-only ownership: Face shapes must remain untouched
        processed.UnifiedShapes[(int)UnifiedExpressions.JawOpen] = 0.12f;
        UnifiedTrackingWriter.ApplyToBuffers(ref leftEye, ref rightEye, shapes, processed, ownsEye: true, ownsFace: false);
        Assert.Equal(0.9f, leftEye.Openness, precision: 4);
        Assert.Equal(0f, leftEye.PupilDiameterMm, precision: 4);
        Assert.Equal(0.88f, shapes[(int)UnifiedExpressions.JawOpen], precision: 4);
    }

    [Fact]
    public void PspDefault_PreservesSmallAngleGazeFluidity_WithoutDeadzoneCliff()
    {
        PicoSpaceProConfig cfg = ConfigPresets.CreatePspDefault();
        cfg.Eye.EnableGazeFilter = false; // Isolate static transfer curve
        cfg.Eye.GazeRestOffsetX = 0f;
        cfg.Eye.GazeRestOffsetY = 0f;

        var pipeline = new PspSignalPipeline(cfg);

        // Realistic PSP common-mode floor on opposing gaze blendshapes (~0.06)
        float[] MakeGlance(float dx, float dy)
        {
            float[] raw = new float[PicoShapeConstants.ShapeCount];
            raw[(int)PicoShape.EyeLookInL] = 0.06f + (dx * 0.5f);
            raw[(int)PicoShape.EyeLookOutL] = 0.06f - (dx * 0.5f);
            raw[(int)PicoShape.EyeLookOutR] = 0.06f + (dx * 0.5f);
            raw[(int)PicoShape.EyeLookInR] = 0.06f - (dx * 0.5f);
            raw[(int)PicoShape.EyeLookUpL] = 0.06f + (dy * 0.5f);
            raw[(int)PicoShape.EyeLookDownL] = 0.06f - (dy * 0.5f);
            raw[(int)PicoShape.EyeLookUpR] = 0.06f + (dy * 0.5f);
            raw[(int)PicoShape.EyeLookDownR] = 0.06f - (dy * 0.5f);
            return raw;
        }

        // Subtle 0.02 and 0.05 upward/right glances must immediately register instead of being eaten by deadzones
        ProcessedTrackingResult tinyUp = pipeline.Process(MakeGlance(0f, 0.02f), 1f / 90f, 6);
        ProcessedTrackingResult smallUp = pipeline.Process(MakeGlance(0f, 0.05f), 1f / 90f, 6);
        ProcessedTrackingResult tinyRight = pipeline.Process(MakeGlance(0.02f, 0f), 1f / 90f, 6);

        Assert.True(tinyUp.LeftEye.GazeY > 0.03f, $"Expected subtle 0.02 vertical glance to respond, got {tinyUp.LeftEye.GazeY}");
        Assert.True(smallUp.LeftEye.GazeY > 0.10f, $"Expected 0.05 vertical glance to respond fluidly, got {smallUp.LeftEye.GazeY}");
        Assert.True(tinyRight.LeftEye.GazeX > 0.02f, $"Expected subtle 0.02 horizontal glance to respond, got {tinyRight.LeftEye.GazeX}");
        Assert.Equal(tinyUp.LeftEye.GazeY, tinyUp.RightEye.GazeY, precision: 4);

        // Differential GazeRestOffset cancels constant rest tilt without clipping negative-side motion
        cfg = ConfigPresets.CreatePersonal();
        cfg.Eye.EnableGazeFilter = false;
        cfg.Eye.GazeRestOffsetY = 0.04f;
        pipeline.ApplyConfig(cfg);
        ProcessedTrackingResult restFrame = pipeline.Process(MakeGlance(0f, 0.04f), 1f / 90f, 6);
        ProcessedTrackingResult slightLookDown = pipeline.Process(MakeGlance(0f, 0.02f), 1f / 90f, 6);
        Assert.Equal(0f, restFrame.LeftEye.GazeY, precision: 4);
        Assert.True(slightLookDown.LeftEye.GazeY < -0.02f, $"Expected downward glance below rest offset to respond, got {slightLookDown.LeftEye.GazeY}");
    }

    [Fact]
    public void PspDefault_OpennessRemainsOpenAtRest_AndTransitionsSmoothlyOnPartialBlink()
    {
        EyeConfig eyeCfg = ConfigPresets.CreatePspDefault().Eye;

        float restOpen = EyeResolver.ComputeOpenness(0.1235f, eyeCfg);
        float slightRelax = EyeResolver.ComputeOpenness(0.16f, eyeCfg);
        float halfBlink = EyeResolver.ComputeOpenness(0.45f, eyeCfg);
        float closedBlink = EyeResolver.ComputeOpenness(0.86f, eyeCfg);

        Assert.Equal(1.0f, restOpen, precision: 4);
        Assert.InRange(slightRelax, 0.90f, 0.97f);
        Assert.InRange(halfBlink, 0.45f, 0.65f);
        Assert.Equal(0.0f, closedBlink, precision: 4);
        Assert.True(restOpen > slightRelax && slightRelax > halfBlink && halfBlink > closedBlink);
    }

    [Fact]
    public void PspDefault_GazeFilterTracksFastSaccadesCrisply_WhileCalmingRestJitter()
    {
        PicoSpaceProConfig cfg = ConfigPresets.CreatePspDefault();
        var pipeline = new PspSignalPipeline(cfg);
        float dt = 1f / 90f;

        // Calm neutral rest with injected +/-0.005 high-frequency jitter
        var filteredRest = new List<float>();
        for (int i = 0; i < 60; i++)
        {
            float[] raw = new float[PicoShapeConstants.ShapeCount];
            float jitter = (i % 2 == 0 ? 1 : -1) * 0.005f;
            raw[(int)PicoShape.EyeLookInL] = 0.06f + jitter;
            raw[(int)PicoShape.EyeLookOutL] = 0.06f;
            ProcessedTrackingResult r = pipeline.Process(raw, dt, 6);
            filteredRest.Add(r.LeftEye.GazeX);
        }

        float restRange = filteredRest.Skip(10).Max() - filteredRest.Skip(10).Min();
        float rawRange = 0.010f * cfg.Eye.GazeGainX;
        Assert.True(restRange < rawRange * 0.65f, $"Expected gaze rest jitter attenuation: raw={rawRange}, filtered={restRange}");

        // Fast saccade to +0.40 should reach >=80% of steady target within 2 frames at 90Hz
        float[] saccadeRaw = new float[PicoShapeConstants.ShapeCount];
        saccadeRaw[(int)PicoShape.EyeLookInL] = 0.46f;
        saccadeRaw[(int)PicoShape.EyeLookOutL] = 0.06f;

        float after2Frames = 0f;
        for (int i = 0; i < 2; i++)
        {
            after2Frames = pipeline.Process(saccadeRaw, dt, 6).LeftEye.GazeX;
        }

        float steadyTarget = 0f;
        for (int i = 0; i < 20; i++)
        {
            steadyTarget = pipeline.Process(saccadeRaw, dt, 6).LeftEye.GazeX;
        }

        Assert.True(after2Frames >= steadyTarget * 0.80f, $"Expected saccade >=80% within 2 frames: after2={after2Frames}, target={steadyTarget}");
    }
}
