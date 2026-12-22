extern alias StudioModels;
using System.Text.Json;
using System.Text.Json.Nodes;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;
using StudioSnapshot = StudioModels::VRCFT.PicoSpacePro.Processing.SessionSnapshot;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

/// <summary>Independent eye calibration, the session snapshot, and saving a session as Personal.</summary>
public sealed class CalibrationLockTests : IDisposable
{
    private const float Dt = 1f / 90f;
    private readonly string _root = Directory.CreateTempSubdirectory("lock-test-").FullName;
    private readonly PspSignalPipeline _pipeline = new();
    private readonly ProcessedTrackingResult _result = new();
    private SessionCalibration Session => _pipeline.Session;
    private string SnapshotPath => Path.Combine(_root, HeadsetProfile.PicoSpacePro.SnapshotFileName);
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static float[] Rest(float blinkL = 0.31f, float blinkR = 0.29f, float down = 0.05f)
    {
        var s = new float[52];
        s[(int)EyeBlinkL] = blinkL;
        s[(int)EyeBlinkR] = blinkR;
        s[(int)EyeLookDownL] = s[(int)EyeLookDownR] = down;
        s[(int)MouthSmileL] = 0.12f;
        s[(int)MouthSmileR] = 0.10f;
        s[(int)MouthRollLower] = 0.49f;
        s[(int)JawOpen] = 0.15f;
        s[(int)BrowInnerUp] = 0.08f;
        return s;
    }

    private void Feed(float[] shapes, int count = 1, PspSignalPipeline? pipeline = null)
    {
        for (int i = 0; i < count; i++) (pipeline ?? _pipeline).ProcessInto(shapes, Dt, 6, null, _result);
    }

    private static PicoSpaceProConfig Auto(Action<PicoSpaceProConfig>? edit = null)
    {
        var config = ConfigPresets.CreatePspDefault();
        edit?.Invoke(config);
        return config;
    }

    // ---- AutoEye ----

    [Fact]
    public void AutoEyeDefaultsOnForEveryExistingSchemaV2File()
    {
        Assert.True(new PicoSpaceProConfig().AutoEye);
        var old = ConfigPresets.Load("""{"SchemaVersion":2,"CalibrationMode":"Auto","AutoFace":false}""");
        Assert.True(old.AutoEye);
        Assert.False(old.AutoFace);
        Assert.False(old.SessionResponse);
        Assert.False(ConfigPresets.Load("""{"SchemaVersion":2,"CalibrationMode":"Personal","AutoEye":true}""").AutoEye);
        Assert.False(ConfigPresets.Load("""{"SchemaVersion":2,"CalibrationMode":"Auto","SessionResponse":true}""").SessionResponse);
    }

    [Fact]
    public void AutoEyeOffUsesStaticValuesWhileFaceKeepsLearning()
    {
        _pipeline.ApplyConfig(Auto(c =>
        {
            c.AutoEye = false;
            c.Eye.BlinkOpenThresholdL = 0.31f;
            c.Eye.BlinkOpenThresholdR = 0.29f;
            c.Eye.GazeRestOffsetY = -0.05f;
        }));
        Feed(Rest(), 450);
        Assert.True(Session.FaceLocked);
        Assert.False(Session.BlinkLocked || Session.CenterLocked);
        Assert.Equal(0.12f, Session.BlinkFloor.X);
        Assert.Equal(1f, _result.LeftEye.Openness, 5);
        Assert.Equal(1f, _result.RightEye.Openness, 5);
        Assert.Equal(0f, _result.LeftEye.GazeY, 4);
        Assert.Equal(0f, _result.ProcessedPicoShapes[(int)MouthRollLower], 5);

        // The shared threshold applies when neither per-eye value is present.
        _pipeline.ApplyConfig(Auto(c => { c.AutoEye = false; c.Eye.BlinkOpenThreshold = 0.35f; }));
        Feed(Rest());
        Assert.Equal(1f, _result.LeftEye.Openness, 5);
    }

    [Fact]
    public void AutoEyeOffMatchesPersonalEyesIncludingSmileGuardAndWinkLatch()
    {
        void Eyes(PicoSpaceProConfig c)
        {
            c.Eye.BlinkOpenThresholdL = c.Eye.BlinkOpenThresholdR = 0.3f;
            c.Eye.GazeRestOffsetY = -0.05f;
        }
        _pipeline.ApplyConfig(Auto(c => { c.AutoEye = c.AutoFace = false; Eyes(c); }));
        var personalConfig = ConfigPresets.CreatePersonal();
        Eyes(personalConfig);
        var personal = new PspSignalPipeline(personalConfig);
        for (int i = 0; i < 360; i++)
        {
            var s = Rest(0.3f, 0.3f, 0.05f + 0.25f * MathF.Max(0, MathF.Sin(i * 0.05f)));
            if (i is > 90 and < 150) s[(int)MouthSmileL] = s[(int)MouthSmileR] = 0.9f;
            if (i is > 200 and < 215) s[(int)EyeBlinkL] = 0.97f;
            Feed(s);
            var (left, right) = (_result.LeftEye, _result.RightEye);
            Feed(s, pipeline: personal);
            Assert.Equal(_result.LeftEye, left);
            Assert.Equal(_result.RightEye, right);
        }
    }

    [Fact]
    public void TogglingAutoEyeLiveKeepsTheFaceLock()
    {
        Feed(Rest(), 450);
        Assert.True(Session.FaceLocked && Session.BlinkLocked && Session.CenterLocked);
        float roll = Session.RestFloor(MouthRollLower);
        _pipeline.ApplyConfig(Auto(c => c.AutoEye = false));
        Assert.True(Session.FaceLocked);
        Assert.Equal(roll, Session.RestFloor(MouthRollLower));
        Assert.False(Session.BlinkLocked || Session.CenterLocked);
        Assert.Equal(default, Session.Center);
        Feed(Rest(), 300);
        Assert.False(Session.BlinkLocked);
        _pipeline.ApplyConfig(Auto());
        Assert.True(Session.FaceLocked);
        Feed(Rest(), 300);
        Assert.True(Session.BlinkLocked && Session.CenterLocked);
        Assert.Equal(roll, Session.RestFloor(MouthRollLower));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void TrackingAndSnapshotChecksStayAllocationFree(bool autoEye, bool autoFace)
    {
        _pipeline.ApplyConfig(Auto(c => { c.AutoEye = autoEye; c.AutoFace = autoFace; }));
        var writer = new SessionSnapshotWriter(_root);
        var s = Rest();
        Feed(s, 450);
        writer.Observe(Session, CalibrationMode.Auto, 0);
        Assert.Equal(1, writer.Writes);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 900; i++)
        {
            _pipeline.ProcessInto(s, Dt, 6, null, _result);
            writer.Observe(Session, CalibrationMode.Auto, i * 11);
        }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        Assert.Equal(1, writer.Writes);
    }

    // ---- Session snapshot ----

    [Fact]
    public void SnapshotIsWrittenOnLockChangesAndAfterARecenterOnly()
    {
        var writer = new SessionSnapshotWriter(_root);
        long now = 0;
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                Feed(Rest());
                writer.Observe(Session, _pipeline.Config.CalibrationMode, now += 11);
            }
        }
        Run(1);
        Assert.False(SessionSnapshot.TryRead(SnapshotPath)!.AnyLocked);
        Run(450);
        var first = SessionSnapshot.TryRead(SnapshotPath)!;
        Assert.True(first.EyeLocked && first.FaceLocked);
        Assert.InRange(writer.Writes, 2, 4);
        Assert.Equal(0.318f, first.BlinkFloorL, 4);
        Assert.Equal(0.298f, first.BlinkFloorR, 4);
        Assert.Equal(-0.05f, first.CenterY, 4);
        Assert.Equal(0.49f, first.FaceRestFloors[nameof(MouthRollLower)], 4);
        int writes = writer.Writes;
        Run(900);
        Assert.Equal(writes, writer.Writes);

        _pipeline.ApplyConfig(Auto(c => c.RecenterNonce = 1));
        Run(1);
        Assert.False(SessionSnapshot.TryRead(SnapshotPath)!.AnyLocked);
        Run(450);
        Assert.True(SessionSnapshot.TryRead(SnapshotPath)!.EyeLocked);
        _pipeline.ApplyConfig(ConfigPresets.CreatePersonal());
        Run(1);
        var personal = SessionSnapshot.TryRead(SnapshotPath)!;
        Assert.Equal(CalibrationMode.Personal, personal.CalibrationMode);
        Assert.False(personal.AnyLocked);
        writer.Clear();
        Assert.Null(SessionSnapshot.TryRead(SnapshotPath));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Fact]
    public void SlowBlinkDriftIsSavedAtMostEveryTwoSeconds()
    {
        var writer = new SessionSnapshotWriter(_root);
        Feed(Rest(), 450);
        long now = 0;
        writer.Observe(Session, CalibrationMode.Auto, now);
        long last = 0;
        for (int i = 0; i < 900; i++)
        {
            Feed(Rest(0.29f, 0.27f));
            if (!writer.Observe(Session, CalibrationMode.Auto, now += 11)) continue;
            Assert.True(now - last >= 2000);
            last = now;
        }
        Assert.InRange(writer.Writes, 2, 5);
        Assert.InRange(SessionSnapshot.TryRead(SnapshotPath)!.BlinkFloorL, 0.297f, 0.302f);
    }

    [Fact]
    public void BlockedSnapshotFileNeverStopsTrackingAndIsRetriedLater()
    {
        Directory.CreateDirectory(SnapshotPath); // A folder in the way makes every write fail.
        var writer = new SessionSnapshotWriter(_root);
        Feed(Rest(), 450);
        Assert.False(writer.Observe(Session, CalibrationMode.Auto, 0));
        Directory.Delete(SnapshotPath);
        Assert.False(writer.Observe(Session, CalibrationMode.Auto, 1999));
        Assert.True(writer.Observe(Session, CalibrationMode.Auto, 2000));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Fact]
    public void SnapshotHoldsOnlyNumbersFlagsAndFaceCurveNames()
    {
        Feed(Rest(), 450);
        SessionSnapshot.Capture(Session, CalibrationMode.Auto, DateTime.UtcNow).Write(SnapshotPath);
        string text = File.ReadAllText(SnapshotPath);
        Assert.DoesNotContain(Path.GetFileName(_root), text);
        Assert.DoesNotContain("\\\\", text);
        Assert.DoesNotContain("/", text);
        var json = JsonNode.Parse(text)!.AsObject();
        // Besides the timestamp and the mode name, every value is a number or a flag.
        Assert.Equal(["CapturedUtc", "CalibrationMode"], json.Where(p => p.Value!.GetValueKind() == JsonValueKind.String).Select(p => p.Key));
        Assert.Equal(["SchemaVersion", "CapturedUtc", "CalibrationMode", "BlinkLocked", "CenterLocked", "FaceLocked", "BlinkFloorL",
            "BlinkFloorR", "CenterX", "CenterY", "FaceRestFloors", "FaceNoiseBands"], json.Select(p => p.Key));
        var curves = Enum.GetValues<PicoShape>().Where(PicoShapeConstants.IsFaceCurve).Select(s => s.ToString()).ToArray();
        Assert.Equal(curves, json["FaceRestFloors"]!.AsObject().Select(p => p.Key));
        Assert.Equal(curves, json["FaceNoiseBands"]!.AsObject().Select(p => p.Key));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"SchemaVersion":9}""")]
    [InlineData("""{"SchemaVersion":1,"BlinkFloorL":7}""")]
    [InlineData("""{"SchemaVersion":1,"FaceRestFloors":{"EyeBlinkL":0.1}}""")]
    [InlineData("""{"SchemaVersion":1,"FaceRestFloors":{"7":0.1}}""")]
    [InlineData("""{"SchemaVersion":1,"FaceRestFloors":null}""")]
    [InlineData("""{"SchemaVersion":1,"FaceLocked":true}""")]
    public void DamagedSnapshotsAreIgnored(string json)
    {
        File.WriteAllText(SnapshotPath, json);
        Assert.Null(SessionSnapshot.TryRead(SnapshotPath));
        Assert.Null(StudioSnapshot.TryRead(SnapshotPath));
    }

    // ---- Save and lock ----

    private CalibrationLockService Service(out LiveConfigService config)
    {
        config = new LiveConfigService(_root);
        return new CalibrationLockService(config, _root);
    }

    private SnapshotChoice FromModule(CalibrationLockService service) => service.Choose(null, false, true, DateTime.UtcNow);

    [Fact]
    public void LockWritesExactPersonalCurvesWithBackupAndKeepsUserSettings()
    {
        var service = Service(out var config);
        const string before = """
            {"SchemaVersion":2,"CalibrationMode":"Auto","RecenterNonce":3,"note":42,"PersonalProfile":{"Eye":{}},
             "SmileBlinkSlope":0.4,"Tongue":{"Gain":1.7},"Channels":{"JawOpen":{"BypassFilter":true}},
             "Eye":{"Dynamics":{"FixationFrequencyHz":4},"Conjugate":{"ConjugateWeightX":0.3},"WinkLatch":{"MaxHoldSeconds":9}}}
            """;
        File.WriteAllText(config.ConfigPath, before);
        Feed(Rest(), 450);
        new SessionSnapshotWriter(_root).Observe(Session, CalibrationMode.Auto, 0);
        var snapshot = SessionSnapshot.TryRead(SnapshotPath)!;

        Assert.Equal(new LockResult(true, true, "vrcft"), service.Lock(FromModule(service)));

        var saved = ConfigPresets.Load(File.ReadAllText(config.ConfigPath), out var warnings);
        Assert.Empty(warnings);
        Assert.Equal(2, saved.SchemaVersion);
        Assert.Equal(CalibrationMode.Personal, saved.CalibrationMode);
        Assert.False(saved.AutoEye || saved.AutoFace || saved.Eye.AdaptiveBaseline.Enabled);
        Assert.Equal(snapshot.BlinkFloorL, saved.Eye.BlinkOpenThresholdL);
        Assert.Equal(snapshot.BlinkFloorR, saved.Eye.BlinkOpenThresholdR);
        Assert.Equal(snapshot.CenterX, saved.Eye.GazeRestOffsetX);
        Assert.Equal(snapshot.CenterY, saved.Eye.GazeRestOffsetY);
        Assert.Equal(snapshot.FaceRestFloors.Count, saved.Channels.Count);
        foreach (var (shape, curve) in saved.Channels)
        {
            Assert.Equal((snapshot.FaceRestFloors[shape], snapshot.FaceNoiseBands[shape], 1f, 1f, 0f, 1f),
                (curve.Offset, curve.Deadzone, curve.Gain, curve.Gamma, curve.Min, curve.Max));
        }
        Assert.True(saved.Channels["JawOpen"].BypassFilter);
        Assert.Equal((4f, 0.3f, 9f, 1.7f, 0.4f, 3), (saved.Eye.Dynamics.FixationFrequencyHz, saved.Eye.Conjugate.ConjugateWeightX,
            saved.Eye.WinkLatch.MaxHoldSeconds, saved.Tongue.Gain, saved.SmileBlinkSlope, saved.RecenterNonce));
        Assert.Equal(42, config.Read()["note"]!.GetValue<int>());

        Assert.Equal(before, File.ReadAllText(Assert.Single(Directory.GetFiles(_root, "*.bak"))));
        Assert.Throws<InvalidOperationException>(() => service.Lock(FromModule(service)));
        config.Restore();
        Assert.Equal("Auto", config.Effective()["CalibrationMode"]!.GetValue<string>());
        Assert.True(config.Effective()["AutoEye"]!.GetValue<bool>());
    }

    [Theory]
    [InlineData(0.05f)]
    [InlineData(-0.04f)]
    public void LockedProfileLooksTheSameAsTheAutoSessionItCameFrom(float down)
    {
        var rest = Rest(down: MathF.Max(0, down));
        rest[(int)EyeLookUpL] = rest[(int)EyeLookUpR] = MathF.Max(0, -down);
        Feed(rest, 700);
        Assert.True(Session.FaceLocked && Session.CenterLocked);
        SessionSnapshot.Capture(Session, CalibrationMode.Auto, DateTime.UtcNow).Write(SnapshotPath);
        var service = Service(out var config);
        service.Lock(FromModule(service));
        var personal = new PspSignalPipeline(ConfigPresets.Load(File.ReadAllText(config.ConfigPath)));
        Feed(rest, 60, personal);

        var probe = (float[])rest.Clone();
        for (int i = 0; i < 270; i++)
        {
            float wave = 0.5f - 0.5f * MathF.Cos(i * 0.07f);
            probe[(int)MouthSmileL] = 0.12f + 0.6f * wave;
            probe[(int)MouthSmileR] = 0.10f + 0.6f * wave;
            probe[(int)JawOpen] = 0.15f + 0.5f * wave;
            probe[(int)BrowInnerUp] = 0.08f + 0.4f * wave;
            probe[(int)EyeSquintL] = 0.3f * wave;
            probe[(int)EyeLookUpL] = probe[(int)EyeLookUpR] = i < 135 ? 0.25f * wave : 0;
            probe[(int)EyeLookDownL] = probe[(int)EyeLookDownR] = i < 135 ? 0 : 0.35f * wave;
            probe[(int)EyeBlinkL] = 0.31f + 0.6f * wave;
            Feed(probe);
            var expected = (float[])_result.ProcessedPicoShapes.Clone();
            var (left, right) = (_result.LeftEye, _result.RightEye);
            Feed(probe, pipeline: personal);
            for (int c = 0; c < expected.Length; c++) Assert.Equal(expected[c], _result.ProcessedPicoShapes[c], 0.002f);
            Assert.Equal(left.GazeY, _result.LeftEye.GazeY, 0.002f);
            Assert.Equal(left.Openness, _result.LeftEye.Openness, 0.002f);
            Assert.Equal(right.Openness, _result.RightEye.Openness, 0.002f);
        }
    }

    [Fact]
    public void UnreadyOrMissingSnapshotNeverTouchesTheConfig()
    {
        var service = Service(out var config);
        config.EnsureCreated();
        string before = File.ReadAllText(config.ConfigPath);
        void Rejected(string reason) =>
            Assert.Equal(reason, Assert.Throws<InvalidOperationException>(() => service.Lock(FromModule(service))).Message);
        Rejected("unlocked");
        Feed(Rest(), 40);
        SessionSnapshot.Capture(Session, CalibrationMode.Auto, DateTime.UtcNow).Write(SnapshotPath);
        Assert.False(FromModule(service).Status.FaceLocked);
        Rejected("unlocked");
        Assert.Equal(before, File.ReadAllText(config.ConfigPath));
        Assert.False(config.CanRestore);

        Feed(Rest(), 450);
        SessionSnapshot.Capture(Session, CalibrationMode.Auto, DateTime.UtcNow).Write(SnapshotPath);
        config.SelectPreset("Raw");
        Rejected("mode");
    }

    [Fact]
    public void ASwitchedOffPartKeepsItsStaticValues()
    {
        var service = Service(out var config);
        File.WriteAllText(config.ConfigPath,
            """{"SchemaVersion":2,"CalibrationMode":"Auto","AutoEye":false,"Eye":{"BlinkOpenThresholdL":0.22,"GazeRestOffsetY":0.04,"GazeGainUp":2.2}}""");
        Feed(Rest(), 450);
        SessionSnapshot.Capture(Session, CalibrationMode.Auto, DateTime.UtcNow).Write(SnapshotPath);
        Assert.Equal(new LockResult(false, true, "vrcft"), service.Lock(FromModule(service)));
        var saved = ConfigPresets.Load(File.ReadAllText(config.ConfigPath));
        Assert.Equal((0.22f, 0.04f, 2.2f), (saved.Eye.BlinkOpenThresholdL, saved.Eye.GazeRestOffsetY, saved.Eye.GazeGainUp));
        Assert.True(saved.SessionResponse);

        config.Restore();
        config.Tune("AutoEye", JsonSerializer.SerializeToElement(true));
        config.Tune("AutoFace", JsonSerializer.SerializeToElement(false));
        Assert.Equal(0f, config.Effective()["Eye"]!["GazeRestOffsetY"]!.GetValue<float>());
        Assert.Equal(new LockResult(true, false, "vrcft"), service.Lock(FromModule(service)));
        saved = ConfigPresets.Load(File.ReadAllText(config.ConfigPath));
        Assert.Empty(saved.Channels);
        Assert.False(saved.SessionResponse);
    }

    [Fact]
    public void LockedProfileSurvivesAutoAndRaw()
    {
        var service = Service(out var config);
        Feed(Rest(), 450);
        SessionSnapshot.Capture(Session, CalibrationMode.Auto, DateTime.UtcNow).Write(SnapshotPath);
        service.Lock(FromModule(service));
        var locked = config.Effective();
        config.SelectPreset("Auto");
        Assert.True(config.Effective()["AutoEye"]!.GetValue<bool>());
        Assert.False(config.Effective()["SessionResponse"]!.GetValue<bool>());
        config.SelectPreset("Raw");
        config.SelectPreset("Personal");
        Assert.True(JsonNode.DeepEquals(locked, config.Effective()));
    }

    private static CalibrationPacketRecord Packet(long timestamp, double received, float[] shapes) =>
        new(received, 29765, 912, "peer:0", "StreamingHeader16", "", null, "",
            new(timestamp, shapes, new float[20], new float[10], 0, new float[10], 0));

    [Fact]
    public void StudioLearnsTheSameFitFromLiveUdpAsTheModule()
    {
        var tracker = new LiveSessionTracker();
        Assert.Null(tracker.Snapshot);
        long timestamp = 5_000_000_000;
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                timestamp += 11_111_111;
                tracker.Add(Packet(timestamp, timestamp * 1e-9, Rest()));
                tracker.Add(Packet(timestamp, timestamp * 1e-9, Rest(0.9f, 0.9f))); // duplicate
            }
        }
        Run(20);
        Assert.False(tracker.Snapshot!.AnyLocked);
        Run(430);
        Feed(Rest(), 450);
        var module = SessionSnapshot.Capture(Session, CalibrationMode.Auto, DateTime.UtcNow);
        var studio = tracker.Snapshot!;
        Assert.True(studio.EyeLocked && studio.FaceLocked);
        Assert.Equal(module.BlinkFloorL, studio.BlinkFloorL, 4);
        Assert.Equal(module.CenterY, studio.CenterY, 4);
        Assert.Equal(module.FaceRestFloors, studio.FaceRestFloors);

        var service = Service(out var config);
        Assert.Equal("studio", service.Lock(service.Choose(studio, true, false, DateTime.UtcNow)).Source);
        Assert.Equal(CalibrationMode.Personal, ConfigPresets.Load(File.ReadAllText(config.ConfigPath)).CalibrationMode);

        timestamp += 1_000_000_000; // A short gap keeps the locks. A disconnect starts over.
        Run(1);
        Assert.True(tracker.Snapshot!.EyeLocked);
        timestamp += 6_000_000_000;
        Run(1);
        Assert.False(tracker.Snapshot!.AnyLocked);
        tracker.Reset();
        Assert.Null(tracker.Snapshot);
    }

    [Fact]
    public void TheRunningSourceIsPreferredAndOldFitsAreMarked()
    {
        var service = Service(out _);
        var now = DateTime.UtcNow;
        Assert.Equal(new SnapshotStatus(false, null, null, false, false, false, false), service.Choose(null, false, false, now).Status);

        Feed(Rest(), 450);
        SessionSnapshot.Capture(Session, CalibrationMode.Auto, now).Write(SnapshotPath);
        var learned = StudioSnapshot.TryRead(SnapshotPath)!;
        StudioSnapshot At(DateTime time, bool locked = true) => new()
        {
            CapturedUtc = time, BlinkLocked = locked, CenterLocked = locked, FaceLocked = locked,
            FaceRestFloors = learned.FaceRestFloors, FaceNoiseBands = learned.FaceNoiseBands
        };
        void Expect(string? source, bool stale, SnapshotChoice choice) => Assert.Equal((source, stale), (choice.Source, choice.Stale));

        Expect("vrcft", false, service.Choose(At(now), true, true, now));
        Expect("studio", false, service.Choose(At(now, locked: false), true, false, now));
        Expect("vrcft", true, service.Choose(null, false, false, now));
        Expect("vrcft", true, service.Choose(At(now, locked: false), false, false, now));
        Expect("vrcft", true, service.Choose(At(now.AddMinutes(-5)), false, false, now));
        Expect("studio", true, service.Choose(At(now.AddMinutes(5)), false, false, now));
        Expect(null, false, service.Choose(null, false, false, now.AddHours(25)));
        File.Delete(SnapshotPath);
        Assert.False(service.Choose(At(now), true, true, now).Status.Available);
    }

    [Fact]
    public async Task LockReachesTheRunningModuleAsStaticPersonal()
    {
        var service = Service(out var config);
        config.EnsureCreated();
        Feed(Rest(), 450);
        SessionSnapshot.Capture(Session, CalibrationMode.Auto, DateTime.UtcNow).Write(SnapshotPath);
        using var live = new LiveConfigManager(config.ConfigPath, debounceMs: 200);
        live.LoadOrInitialize();
        var reloaded = new TaskCompletionSource<PicoSpaceProConfig>(TaskCreationOptions.RunContinuationsAsynchronously);
        live.ConfigReloaded += c => reloaded.TrySetResult(c);
        live.StartWatching();
        service.Lock(FromModule(service));
        _pipeline.ApplyConfig(await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(5)));
        Feed(Rest(), 450);
        Assert.False(Session.BlinkLocked || Session.CenterLocked || Session.FaceLocked);
        Assert.Equal(1f, _result.LeftEye.Openness, 4);
        Assert.Equal(0f, _result.LeftEye.GazeY, 3);
        Assert.Equal(0f, _result.ProcessedPicoShapes[(int)MouthRollLower], 4);
    }
}
