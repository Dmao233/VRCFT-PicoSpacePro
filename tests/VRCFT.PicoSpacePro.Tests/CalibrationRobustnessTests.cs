extern alias StudioModels;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;
using StudioProfile = StudioModels::VRCFT.PicoSpacePro.Configuration.HeadsetProfile;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

/// <summary>Guided calibration and the live hint when the user smiles, looks away, or rests the jaw high.</summary>
public sealed class CalibrationRobustnessTests : IDisposable
{
    private const int Hz = 90;
    private readonly string _root = Directory.CreateTempSubdirectory("psp-robust-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static float[] Face(params (PicoShape Shape, float Value)[] changes)
    {
        var s = new float[PicoShapeConstants.ShapeCount];
        s[(int)EyeBlinkL] = s[(int)EyeBlinkR] = 0.12f;
        s[(int)JawOpen] = 0.10f;
        s[(int)MouthSmileL] = s[(int)MouthSmileR] = 0.05f;
        foreach (var (shape, value) in changes) s[(int)shape] = value;
        return s;
    }

    private static float[] Gaze(float x, float y, float blink = 0.12f) => Face(
        (EyeLookInL, MathF.Max(0, x)), (EyeLookOutR, MathF.Max(0, x)), (EyeLookOutL, MathF.Max(0, -x)), (EyeLookInR, MathF.Max(0, -x)),
        (EyeLookUpL, MathF.Max(0, y)), (EyeLookUpR, MathF.Max(0, y)), (EyeLookDownL, MathF.Max(0, -y)), (EyeLookDownR, MathF.Max(0, -y)),
        (EyeBlinkL, blink), (EyeBlinkR, blink));

    private static CalibrationPacketRecord Packet(double seconds, float[] shapes) =>
        new(seconds, 29765, 912, "peer:0", "StreamingHeader16", "", null, "",
            new(1_000_000_000 + (long)(seconds * 1e9), shapes, new float[20], new float[10], 0, new float[10], 0));

    // ---- Personal fit ----

    /// <summary>A full session. <paramref name="neutral"/> maps the time within the neutral stage to a face.</summary>
    private static Dictionary<string, IReadOnlyList<CalibrationPacketRecord>> Session(Func<double, float[]> neutral, Func<double, float[]>? gaze = null)
    {
        gaze ??= t => t < 1.5 ? Gaze(0, 0.3f) : t < 3 ? Gaze(0, -0.45f) : t < 4.5 ? Gaze(-0.4f, 0) : Gaze(0.4f, 0);
        double clock = 0;
        return CalibrationConstants.CanonicalStages.ToDictionary(stage => stage.Key, stage =>
            (IReadOnlyList<CalibrationPacketRecord>)Enumerable.Range(0, (int)(stage.HoldDurationSec * Hz)).Select(i =>
            {
                double t = i / (double)Hz;
                return Packet(clock += 1.0 / Hz, stage.Key switch
                {
                    "neutral" => neutral(t),
                    "eye_gaze" => gaze(t),
                    "blink_squint" => Face((EyeBlinkL, 0.95f), (EyeBlinkR, 0.95f)),
                    "jaw_open" => Face((JawOpen, 0.80f)),
                    "smile" => Face((MouthSmileL, 0.55f), (MouthSmileR, 0.55f)),
                    _ => Face()
                });
            }).ToArray());
    }

    private PicoSpaceProConfig Fit(Func<double, float[]> neutral)
    {
        string root = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString("N"))).FullName;
        var config = new LiveConfigService(root);
        var service = new PersonalCalibrationService(config);
        service.Apply(service.Preview(Session(neutral)));
        return ConfigPresets.Load(File.ReadAllText(config.ConfigPath));
    }

    private static float Output(PicoSpaceProConfig config, PicoShape shape, float value)
    {
        var pipeline = new PspSignalPipeline(config);
        var output = new ProcessedTrackingResult();
        for (int i = 0; i < 120; i++) pipeline.ProcessInto(Face((shape, value)), 1f / Hz, 6, null, output);
        return output.ProcessedPicoShapes[(int)shape];
    }

    [Theory]
    [InlineData(MouthSmileL, 0.55f, 0.25f)]
    [InlineData(JawOpen, 0.80f, 0.40f)]
    public void AnExpressionInTheFirstSecondOfNeutralKeepsHalfExpressionsAlive(PicoShape shape, float early, float half)
    {
        var clean = Fit(_ => Face());
        var disturbed = Fit(t => t < 1 ? Face((shape, early)) : Face());
        Assert.Equal(clean.Channels[shape.ToString()].Offset, disturbed.Channels[shape.ToString()].Offset);
        Assert.Equal(clean.Channels[shape.ToString()].Deadzone, disturbed.Channels[shape.ToString()].Deadzone);
        float expected = Output(clean, shape, half);
        Assert.InRange(expected, 0.2f, 0.9f);
        Assert.Equal(expected, Output(disturbed, shape, half), 0.03f);
        Assert.Equal(0f, Output(disturbed, shape, Face()[(int)shape]), 0.001f);
    }

    [Fact]
    public void AGlanceDuringNeutralDoesNotChangeTheVerticalGains()
    {
        var clean = Fit(_ => Gaze(0, 0)).Eye;
        var glance = Fit(t => t < 0.6 ? Gaze(0, 0.3f) : t < 1.2 ? Gaze(0, -0.45f) : Gaze(0, 0)).Eye;
        Assert.Equal((clean.GazeGainUp, clean.GazeGainDown, clean.GazeRestOffsetX, clean.GazeRestOffsetY),
            (glance.GazeGainUp, glance.GazeGainDown, glance.GazeRestOffsetX, glance.GazeRestOffsetY));
    }

    [Fact]
    public void PreviewReportsWhatTheRecordingLacks()
    {
        CalibrationPreview Preview(StudioProfile headset, float jaw, Func<double, float[]>? gaze = null) =>
            new PersonalCalibrationService(new LiveConfigService(_root, headset)).Preview(Session(_ => Face((JawOpen, jaw)), gaze));

        var good = Preview(StudioProfile.PicoSpacePro, 0.10f);
        Assert.False(good.HighRestJaw);
        Assert.Equal((0.10f, 0.28f), (good.NeutralJaw, good.RestJawLimit));
        Assert.Empty(good.MissingGazeDirections);
        Assert.Equal(0, good.CappedGainCount);

        // Up, down and left only, with hardly any room for the last direction.
        var hurried = Preview(StudioProfile.PicoSpacePro, 0.30f,
            t => t < 2 ? Gaze(0.1f, 0.15f) : t < 4 ? Gaze(0, -0.45f) : Gaze(-0.4f, 0));
        Assert.Equal(["right"], hurried.MissingGazeDirections);
        Assert.True(hurried.HighRestJaw);
        Assert.False(Preview(StudioProfile.Pico4Pro, 0.30f).HighRestJaw); // its camera reads the jaw higher
        Assert.Equal(["up", "down", "left", "right"], Preview(StudioProfile.PicoSpacePro, 0.10f, _ => Gaze(0, 0)).MissingGazeDirections);
    }

    [Fact]
    public void PreviewCountsChannelsAtTheLargestGain()
    {
        var stages = Session(_ => Face());
        stages["smile"] = stages["smile"].Select(p => p with { Body = p.Body with { Shapes = Face((MouthSmileL, 0.25f), (MouthSmileR, 0.55f)) } }).ToArray();
        Assert.Equal(1, new PersonalCalibrationService(new LiveConfigService(_root)).Preview(stages).CappedGainCount);
    }

    // ---- Guided stages ----

    private sealed class Capture
    {
        public readonly CalibrationEngine Engine;
        public double Now = 10;
        public CalibrationTickState Tick;
        public Capture(CalibrationEngine? engine = null)
        {
            Engine = engine ?? new();
            Engine.StartCapture(Now);
            Tick = Engine.Tick(Now);
        }

        /// <summary>Runs until the stage ends or the capture pauses. Returns the seconds of preparation and recording.</summary>
        public (double Prep, double Hold) Stage(Func<double, float[]> face, Action<double, CalibrationTickState>? see = null)
        {
            int prep = 0, hold = 0;
            while (Tick.Mode == CaptureMode.Prep) { Step(face(0)); prep++; }
            while (Tick.Mode == CaptureMode.Recording)
            {
                see?.Invoke(hold / (double)Hz, Tick);
                Step(face(hold / (double)Hz));
                hold++;
            }
            return (prep / (double)Hz, hold / (double)Hz);
        }

        public void Step(float[] face)
        {
            Now += 1.0 / Hz;
            Engine.IngestLivePacket(Packet(Now, face));
            Tick = Engine.Tick(Now);
        }

        public float NeutralGazeX() => PicoShapeConstants.Gaze(Engine.GetStageRecordsSnapshot()["neutral"][0].Body.Shapes).X;
    }

    [Fact]
    public void NeutralGetsTimeToSettleAndEyeGazeCuesEachDirection()
    {
        var capture = new Capture();
        foreach (var stage in CalibrationConstants.CanonicalStages)
        {
            Assert.Equal(stage, capture.Tick.CurrentStage);
            var cues = new List<int>();
            var (prep, hold) = capture.Stage(_ => Face(), (t, tick) =>
            {
                cues.Add(tick.SubCueIndex);
                if (stage.Key == "eye_gaze" && t % 1.5 is > 0.05 and < 1.45) Assert.Equal((int)(t / 1.5), tick.SubCueIndex);
            });
            Assert.Equal(stage.Key == "neutral" ? 3.0 : 1.5, prep, 0.03);
            Assert.Equal(stage.Key == "eye_gaze" ? 6.0 : 3.5, hold, 0.03);
            Assert.Equal(stage.Key == "eye_gaze" ? [0, 1, 2, 3] : [-1], cues.Distinct());
        }
        Assert.Equal(CaptureMode.Completed, capture.Tick.Mode);
        Assert.True(capture.Tick.JustCompleted);
        Assert.False(capture.Engine.Tick(capture.Now).JustCompleted);

        // Explicit durations still apply to every stage.
        var fixedTimes = new Capture(new CalibrationEngine(prepDurationSec: 0.5, holdDurationSec: 1));
        Assert.Equal(0.5, fixedTimes.Stage(_ => Face()).Prep, 0.03);
    }

    [Fact]
    public void LookingAwayOnceRecordsNeutralAgain()
    {
        var capture = new Capture();
        capture.Stage(t => t < 2 ? Gaze(-0.10f, 0.08f) : Gaze(0, 0));
        Assert.Equal((CaptureMode.Prep, 0, 1, "off_center"),
            (capture.Tick.Mode, capture.Tick.StageIndex, capture.Tick.NeutralRetryCount, capture.Tick.NeutralWarning));
        Assert.Equal((-0.10f, 0.08f), (capture.Tick.NeutralGazeX, capture.Tick.NeutralGazeY));
        Assert.Equal(0, capture.Tick.TotalCapturedFrames);
        Assert.Equal(3.0, capture.Tick.RemainingSeconds, 0.03);

        capture.Stage(_ => Gaze(0.02f, 0));
        Assert.Equal((CaptureMode.Prep, 1, 1, null),
            (capture.Tick.Mode, capture.Tick.StageIndex, capture.Tick.NeutralRetryCount, capture.Tick.NeutralWarning));
        Assert.Equal(0.02f, capture.NeutralGazeX(), 4);
        capture.Engine.StartCapture(capture.Now);
        Assert.Equal(0, capture.Engine.Tick(capture.Now).NeutralRetryCount);
    }

    [Fact]
    public void ARealOffCenterGazeIsConfirmedInsteadOfBlocked()
    {
        var capture = new Capture();
        float[] rest = Gaze(0, -0.191f);
        capture.Stage(_ => rest);
        capture.Stage(_ => rest);
        Assert.Equal((CaptureMode.ConfirmNeutral, 0, "off_center"), (capture.Tick.Mode, capture.Tick.StageIndex, capture.Tick.NeutralWarning));
        Assert.Equal(-0.191f, capture.Tick.NeutralGazeY, 4);

        // It waits for an answer, and packets that arrive meanwhile are not recorded.
        int frames = capture.Tick.TotalCapturedFrames;
        for (int i = 0; i < 20 * Hz; i++) capture.Step(rest);
        Assert.Equal((CaptureMode.ConfirmNeutral, frames), (capture.Tick.Mode, capture.Tick.TotalCapturedFrames));

        // Recording again drops the take. The same gaze asks again, it never loops on its own.
        capture.Engine.RedoCurrentStage(capture.Now);
        capture.Tick = capture.Engine.Tick(capture.Now);
        Assert.Equal((CaptureMode.Prep, 0, 0, 2), (capture.Tick.Mode, capture.Tick.StageIndex, capture.Tick.TotalCapturedFrames, capture.Tick.NeutralRetryCount));
        capture.Stage(_ => rest);
        Assert.Equal(CaptureMode.ConfirmNeutral, capture.Tick.Mode);

        capture.Engine.ConfirmNeutral(capture.Now);
        capture.Tick = capture.Engine.Tick(capture.Now);
        Assert.Equal((CaptureMode.Prep, 1, null), (capture.Tick.Mode, capture.Tick.StageIndex, capture.Tick.NeutralWarning));
        while (capture.Tick.Mode != CaptureMode.Completed) capture.Stage(_ => Face());
        Assert.Equal(frames, capture.Engine.GetStageRecordsSnapshot()["neutral"].Count);
    }

    [Fact]
    public void ConfirmingTheOnlyStageReportsCompletionOnce()
    {
        var capture = new Capture(new CalibrationEngine([CalibrationConstants.CanonicalStages[0]]));
        capture.Engine.ConfirmNeutral(capture.Now);
        Assert.Equal(CaptureMode.Prep, capture.Engine.Mode); // nothing to confirm yet
        capture.Stage(_ => Gaze(0.2f, 0));
        capture.Stage(_ => Gaze(0.2f, 0));
        Assert.False(capture.Tick.JustCompleted);
        capture.Engine.ConfirmNeutral(capture.Now);
        Assert.True(capture.Engine.Tick(capture.Now).JustCompleted);
        Assert.False(capture.Engine.Tick(capture.Now).JustCompleted);
    }

    [Fact]
    public void AWanderingGazeIsUnsteadyButABlinkIsNot()
    {
        var wander = new Capture();
        wander.Stage(t => Gaze(t < 1 ? -0.15f : t < 2.5 ? 0 : 0.15f, 0));
        Assert.Equal((0, "unsteady"), (wander.Tick.StageIndex, wander.Tick.NeutralWarning));

        // Three blinks of 0.2 seconds, each with the false look down of a hidden pupil.
        var blink = new Capture();
        blink.Stage(t => t % 1.1 < 0.2 ? Gaze(0, -0.6f, blink: 0.9f) : Gaze(0, 0));
        Assert.Equal((1, 0, null), (blink.Tick.StageIndex, blink.Tick.NeutralRetryCount, blink.Tick.NeutralWarning));
    }

    // ---- Live hint ----

    private static LiveSessionTracker Track(StudioProfile headset, double seconds, Func<double, float[]> face, LiveSessionTracker? tracker = null, double start = 0)
    {
        tracker ??= new LiveSessionTracker(headset);
        for (int i = 0; i < seconds * Hz; i++) tracker.Add(Packet(start + i / (double)Hz, face(i / (double)Hz)));
        return tracker;
    }

    [Fact]
    public void AutoLearnsAJawAtRestAQuarterOpen()
    {
        // Measured on a real Space Pro user, whom the previous limit of 0.24 never let in.
        var tracker = Track(StudioProfile.PicoSpacePro, 2, t => Face((JawOpen, 0.2525f + 0.007f * MathF.Sin((float)t * 9))));
        Assert.True(tracker.Snapshot!.FaceLocked);
        Assert.False(tracker.HighRestJawBlockingAuto);
        Assert.Equal(0.2525f, tracker.ObservedRestJaw!.Value, 0.005f);
    }

    [Fact]
    public void AJawAboveTheLimitIsNamedAsTheReason()
    {
        var tracker = Track(StudioProfile.PicoSpacePro, 1, _ => Face((JawOpen, 0.31f)));
        Assert.Null(tracker.ObservedRestJaw);
        Assert.False(tracker.HighRestJawBlockingAuto);
        Track(StudioProfile.PicoSpacePro, 2, _ => Face((JawOpen, 0.31f)), tracker, start: 1);
        Assert.True(tracker.HighRestJawBlockingAuto);
        Assert.False(tracker.Snapshot!.FaceLocked);
        Assert.Equal((0.31f, 0.28f), (tracker.ObservedRestJaw, tracker.RestJawLimit));

        // Once the jaw rests lower, Auto learns it and the hint goes away.
        Track(StudioProfile.PicoSpacePro, 3, _ => Face((JawOpen, 0.15f)), tracker, start: 3);
        Assert.True(tracker.Snapshot!.FaceLocked);
        Assert.False(tracker.HighRestJawBlockingAuto);
        Assert.Equal(0.15f, tracker.ObservedRestJaw);
        tracker.Reset();
        Assert.Null(tracker.ObservedRestJaw);

        Assert.False(Track(StudioProfile.Pico4Pro, 3, _ => Face((JawOpen, 0.31f))).HighRestJawBlockingAuto);
    }

    [Fact]
    public void SpeechAndExpressionsAreNotMistakenForAHighRestingJaw()
    {
        var speech = Track(StudioProfile.PicoSpacePro, 10, t => Face((JawOpen, 0.33f + 0.12f * MathF.Sin((float)t * 25))));
        var smile = Track(StudioProfile.PicoSpacePro, 10, _ => Face((JawOpen, 0.31f), (MouthSmileL, 0.6f), (MouthSmileR, 0.6f)));
        foreach (var tracker in new[] { speech, smile })
        {
            Assert.Null(tracker.ObservedRestJaw);
            Assert.False(tracker.HighRestJawBlockingAuto);
        }
    }
}
