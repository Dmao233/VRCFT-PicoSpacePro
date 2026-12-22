using System.Text.Json;
using System.Text.Json.Nodes;
using PspReplayCalibrator;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class UniversalConfigTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("psp-config-").FullName;
    public void Dispose() => Directory.Delete(_root, true);

    [Fact]
    public void FirstRunAndSparseAutoNeverCopyFittedChannels()
    {
        var studio = new LiveConfigService(_root);
        using var live = new LiveConfigManager(studio.ConfigPath);
        Assert.True(live.LoadOrInitialize(createDefaultIfMissing: true));
        Assert.True(studio.Read().Count <= 3);
        Assert.Empty(live.Current.Channels);
        Assert.Equal("Auto", studio.Effective()["CalibrationMode"]!.GetValue<string>());
        var cfg = ConfigPresets.Load("""{"schemaversion":2,"eye":{"Dynamics":{"Enabled":false}}}""");
        Assert.True(cfg.AutoFace && cfg.SmileBlinkCompensation);
        Assert.Equal(0f, cfg.Eye.EyelidGazeCoupling.DownwardDroopWeight);
        Assert.False(cfg.Eye.Dynamics.Enabled);
        Assert.Equal(2.5f, cfg.Eye.GazeGainUp);
        Assert.Equal(55f, cfg.Tongue.RiseTimeMs);
        Assert.Empty(cfg.Channels);
    }

    [Theory]
    [InlineData("""{"Eye":{"GazeRestOffsetX":0.01}}""")]
    [InlineData("""{"Eye":{"GazeRestOffsetY":-0.04}}""")]
    [InlineData("""{"Channels":{"JawOpen":{"Offset":0.1}}}""")]
    [InlineData("""{"Channels":{"MouthSmileL":{"Gain":1.4}}}""")]
    [InlineData("""{"Channels":{"EyeWideL":{"Deadzone":0.01}}}""")]
    public void ConflictsAreRejectedWithoutPublishingOrOverwriting(string json)
    {
        var node = JsonNode.Parse(json)!.AsObject();
        node["SchemaVersion"] = 2;
        node["CalibrationMode"] = "Auto";
        string invalid = node.ToJsonString();
        Assert.Throws<JsonException>(() => ConfigPresets.Load(invalid));
        var studio = new LiveConfigService(_root);
        using var live = new LiveConfigManager(studio.ConfigPath);
        var good = live.Current;
        File.WriteAllText(studio.ConfigPath, invalid);
        Assert.False(live.TryReloadNow());
        Assert.Same(good, live.Current);
        Assert.Throws<JsonException>(studio.Recenter);
        Assert.Equal(invalid, File.ReadAllText(studio.ConfigPath));
    }

    [Fact]
    public void SemanticMigrationPreservesRoutingAndDoesNotRewriteOriginal()
    {
        var template = JsonSerializer.SerializeToNode(ConfigPresets.CreateLegacy(), PicoSpaceProConfig.SerializerOptions)!.AsObject();
        foreach (string field in new[] { "CalibrationMode", "SmileBlinkCompensation", "AutoFace" }) template.Remove(field);
        template["SchemaVersion"] = 1;
        template["Transport"]!["BodyOnlyPort"] = 31000;
        var channels = template["Channels"]!.AsObject();
        Assert.Equal(40, channels.Count);
        var jaw = channels["JawOpen"]!.DeepClone();
        channels.Remove("JawOpen");
        jaw.AsObject().Remove("Max");
        channels["jawopen"] = jaw;
        var studio = new LiveConfigService(_root);
        using var live = new LiveConfigManager(studio.ConfigPath);
        void Check(CalibrationMode mode)
        {
            var json = template.ToJsonString();
            File.WriteAllText(studio.ConfigPath, json);
            Assert.True(live.TryReloadNow());
            Assert.Equal(2, live.Current.SchemaVersion);
            Assert.Equal(mode, live.Current.CalibrationMode);
            Assert.Equal(mode.ToString(), studio.Effective()["CalibrationMode"]!.GetValue<string>());
            Assert.Equal(31000, live.Current.Transport.BodyOnlyPort);
            Assert.Equal(json, File.ReadAllText(studio.ConfigPath));
        }
        Check(CalibrationMode.Auto);
        Assert.Empty(live.Current.Channels);
        Assert.Equal(0f, live.Current.Eye.EyelidGazeCoupling.DownwardDroopWeight);
        Assert.True(live.Current.SmileBlinkCompensation);
        jaw["Offset"] = 0.29f;
        Check(CalibrationMode.Legacy);
        Assert.Equal(0.29f, live.Current.Channels["JawOpen"].Offset);
        jaw["Offset"] = 0.12f;
        template["Eye"]!["GazeGainX"] = 1.8f;
        Check(CalibrationMode.Legacy);
        Assert.Equal(1.8f, live.Current.Eye.GazeGainX);
        template.Remove("SchemaVersion");
        template["Preset"] = "PspCalibrated";
        Check(CalibrationMode.Personal);
        Assert.False(live.Current.Eye.AdaptiveBaseline.Enabled);
    }

    [Fact]
    public void SparseV1EditsRetainClassDefaultsWithoutInjectingShippedCurves()
    {
        var edited = ConfigPresets.Load("""{"Preset":"PspDefault","Eye":{"GazeGainX":1.4}}""");
        Assert.Equal(CalibrationMode.Legacy, edited.CalibrationMode);
        Assert.Equal(1.4f, edited.Eye.GazeGainX);
        Assert.Equal(0.12f, edited.Eye.EyelidGazeCoupling.DownwardDroopWeight);
        Assert.Empty(edited.Channels);
        var raw = ConfigPresets.Load("""{"Preset":"RawNeutral","Tongue":{"Enabled":true}}""");
        Assert.Equal(CalibrationMode.Legacy, raw.CalibrationMode);
        Assert.True(raw.Tongue.Enabled);
        Assert.False(raw.Filter.Enabled);
        Assert.Empty(raw.Channels);
    }

    [Fact]
    public void RawBypassesEvenExplicitCurvesAndFilters()
    {
        var cfg = ConfigPresets.Load("""
            {"SchemaVersion":2,"CalibrationMode":"Raw","AutoFace":true,
             "Eye":{"GazeRestOffsetY":0.16,"GazeGainX":2,"BlinkOpenThreshold":0.31},
             "Filter":{"Enabled":true},"Coupling":{"Enabled":true},"Tongue":{"Enabled":true},
             "Channels":{"JawOpen":{"Offset":0.2,"Gain":2}}}
            """);
        var pipeline = new PspSignalPipeline(cfg);
        var s = new float[52];
        s[(int)EyeBlinkL] = 0.35f;
        s[(int)EyeLookInL] = 0.24f;
        s[(int)EyeLookDownL] = 0.23f;
        s[(int)TongueOut] = 0.51f;
        s[(int)MouthLeft] = s[(int)MouthRight] = 0.22f;
        var output = new ProcessedTrackingResult();
        for (int i = 0; i < 300; ++i)
        {
            s[(int)JawOpen] = i % 2 == 0 ? 0.1f : 0.6f;
            pipeline.ProcessInto(s, 1f / 90f, 5, null, output);
            Assert.Equal(s, output.ProcessedPicoShapes);
        }
        Assert.Equal(0.65f, output.LeftEye.Openness);
        Assert.Equal(0.24f, output.LeftEye.GazeX);
        Assert.Equal(-0.23f, output.LeftEye.GazeY);
        Assert.Equal(3.5f, output.LeftEye.PupilDiameterMm);
        Assert.False(pipeline.Session.CenterLocked || pipeline.Session.FaceLocked);
    }

    [Fact]
    public void PersonalUsesIndependentThresholdsAndDifferentialCenterExactlyOnce()
    {
        var cfg = ConfigPresets.Load("""
            {"SchemaVersion":2,"CalibrationMode":"Personal","AutoFace":true,
             "Eye":{"BlinkOpenThresholdL":0.4,"BlinkOpenThresholdR":0.3,"GazeRestOffsetY":-0.19,
                    "AdaptiveBaseline":{"Enabled":true}},
             "Channels":{"JawOpen":{"Offset":0.15}}}
            """);
        var pipeline = new PspSignalPipeline(cfg);
        var s = new float[52];
        s[(int)EyeBlinkL] = 0.4f;
        s[(int)EyeBlinkR] = 0.3f;
        s[(int)EyeLookDownL] = s[(int)EyeLookDownR] = 0.23f;
        s[(int)EyeLookUpL] = s[(int)EyeLookUpR] = 0.04f;
        s[(int)JawOpen] = 0.235f;
        var output = new ProcessedTrackingResult();
        for (int i = 0; i < 450; ++i) pipeline.ProcessInto(s, 1f / 90f, 6, null, output);
        Assert.False(pipeline.Session.CenterLocked || pipeline.Session.FaceLocked || pipeline.Session.BlinkLocked);
        Assert.False(cfg.AutoFace || cfg.Eye.AdaptiveBaseline.Enabled);
        Assert.Equal(1f, output.LeftEye.Openness);
        Assert.Equal(1f, output.RightEye.Openness);
        Assert.Equal(0f, output.LeftEye.GazeY);
        Assert.Equal(0.1f, output.ProcessedPicoShapes[(int)JawOpen], 5);
    }

    [Fact]
    public void SharedFitUsesNeutralQuantilesAndHasNoTongueCurve()
    {
        var records = new List<CaptureFrameRecord>();
        for (int i = 1; i <= 90; i++)
        {
            var s = new float[52];
            s[(int)EyeBlinkL] = i % 5 == 0 ? 1 : 0.4f;
            s[(int)EyeBlinkR] = 0.45f;
            s[(int)EyeLookDownL] = s[(int)EyeLookDownR] = i % 4 == 0 ? 0 : 0.27f;
            s[(int)EyeLookUpL] = s[(int)EyeLookUpR] = 0.05f;
            s[(int)MouthRollLower] = 0.56f;
            s[(int)TongueOut] = 0.07f;
            records.Add(new(i * 11_111_111L, "neutral", s, i));
        }
        var fit = ReplayAnalyzer.Analyze(records, ConfigPresets.CreatePspDefault()).SuggestedConfig;
        Assert.Equal(2, fit.SchemaVersion);
        Assert.Equal(CalibrationMode.Personal, fit.CalibrationMode);
        Assert.Equal(0.408f, fit.Eye.BlinkOpenThresholdL);
        Assert.Equal(0.45f, fit.Eye.BlinkOpenThresholdR);
        Assert.Equal(-0.22f, fit.Eye.GazeRestOffsetY);
        Assert.Equal(0.56f, fit.Channels["MouthRollLower"].Offset);
        Assert.False(fit.Channels.ContainsKey("TongueOut"));
    }

    [Fact]
    public void HotReloadPublishesOneSnapshotAndRecenterClearsAllTemporalStateAtBoundary()
    {
        var studio = new LiveConfigService(_root);
        studio.EnsureCreated();
        using var live = new LiveConfigManager(studio.ConfigPath);
        Assert.True(live.LoadOrInitialize());
        var pipeline = new PspSignalPipeline(live.Current);
        live.ConfigReloaded += pipeline.QueueConfig;
        var s = new float[52];
        s[(int)EyeBlinkL] = s[(int)EyeBlinkR] = 0.34f;
        s[(int)JawOpen] = 0.2f;
        var output = new ProcessedTrackingResult();
        void Feed() => pipeline.ProcessInto(s, 1f / 90f, 6, null, output);
        for (int i = 0; i < 300; ++i) Feed();
        studio.Tune("SmileBlinkCompensation", JsonSerializer.SerializeToElement(false));
        Assert.True(live.TryReloadNow());
        Assert.True(pipeline.Config.SmileBlinkCompensation);
        Assert.True(pipeline.ApplyPendingConfig());
        Assert.True(pipeline.Session.FaceLocked);
        s[(int)TongueOut] = 1;
        s[(int)EyeBlinkL] = 0.96f;
        Feed();
        Assert.True(output.ProcessedPicoShapes[(int)TongueOut] > 0);
        studio.Recenter();
        Assert.True(live.TryReloadNow());
        Assert.Equal(0, pipeline.Config.RecenterNonce);
        Assert.True(pipeline.Session.BlinkLocked);
        Assert.True(pipeline.ApplyPendingConfig());
        Assert.False(pipeline.ApplyPendingConfig());
        Assert.Equal(1, pipeline.Config.RecenterNonce);
        Assert.False(pipeline.Session.FaceLocked || pipeline.Session.CenterLocked || pipeline.Session.BlinkLocked);
        s[(int)TongueOut] = 0;
        s[(int)EyeBlinkL] = s[(int)EyeBlinkR] = 0.52f;
        Feed();
        Assert.Equal(output.LeftEye.Openness, output.RightEye.Openness);
        Assert.Equal(0, output.ProcessedPicoShapes[(int)TongueOut]);
        Assert.Equal(0.2f, output.ProcessedPicoShapes[(int)JawOpen]);
        var profile = ConfigPresets.CreatePersonal();
        profile.Channels["JawOpen"] = new() { Offset = 0.1f, BypassFilter = true };
        pipeline.QueueConfig(ConfigPresets.CreateRawNeutral());
        pipeline.QueueConfig(profile);
        Feed();
        Assert.Equal(CalibrationMode.Auto, pipeline.Config.CalibrationMode);
        Assert.True(pipeline.ApplyPendingConfig());
        Feed();
        s[(int)JawOpen] = 0.55f;
        Feed();
        Assert.Equal(0.5f, output.ProcessedPicoShapes[(int)JawOpen], 5);
    }

    [Fact]
    public void StudioRecenterUpdatesAreAtomicAcrossServiceInstances()
    {
        Parallel.For(0, 20, _ => new LiveConfigService(_root).Recenter());
        var studio = new LiveConfigService(_root);
        Assert.Equal(20, studio.Read()["RecenterNonce"]!.GetValue<int>());
        studio.Tune("AutoFace", JsonSerializer.SerializeToElement(false));
        Assert.False(studio.Effective()["AutoFace"]!.GetValue<bool>());
        studio.SelectPreset("Raw");
        Assert.Throws<InvalidOperationException>(studio.Recenter);
        studio.SelectPreset("Auto");
        Assert.Equal(20, studio.Read()["RecenterNonce"]!.GetValue<int>());
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }
}
