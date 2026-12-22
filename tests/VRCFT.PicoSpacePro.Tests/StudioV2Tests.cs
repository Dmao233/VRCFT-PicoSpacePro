using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using PspReplayCalibrator;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using VRCFT.PicoSpacePro.Configuration;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class StudioV2Tests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("studio-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);
    private string Dir(params string[] parts) => Directory.CreateDirectory(Path.Combine([_root, .. parts])).FullName;

    [Theory]
    [InlineData("5.2.3", "net7.0")]
    [InlineData("5.4.5", "net10.0")]
    [InlineData("6.0", "net10.0")]
    [InlineData("4.0", null)]
    public void StartupLogVersionIsScopedToDataRoot(string version, string? expected)
    {
        File.WriteAllText(Path.Combine(Dir("Logs"), "startup.log"), $"[INFO] VRCFT Version {version}\n");
        var result = VrcftHostDetector.Detect([], _root);
        Assert.Equal(expected, result.Tfm);
        Assert.Equal(version, result.Version);
        Assert.Null(VrcftHostDetector.Detect([], Dir("elsewhere")).Tfm);
    }

    [Fact]
    public void RuntimeConflictOrUnknownNeverDefaultsToModernModule()
    {
        var old = Dir("custom", "VRCFaceTracking");
        var modern = Dir("secondary");
        const string file = "VRCFaceTracking.runtimeconfig.json";
        File.WriteAllText(Path.Combine(old, file), """{"runtimeOptions":{"tfm":"net7.0"}}""");
        File.WriteAllText(Path.Combine(modern, file), """{"runtimeOptions":{"framework":{"version":"10.0.0"}}}""");
        Assert.Equal("net7.0", VrcftHostDetector.Detect([old], _root).Tfm);
        Assert.Equal("net10.0", VrcftHostDetector.Detect([modern], _root).Tfm);
        var conflict = VrcftHostDetector.Detect([old, modern], _root);
        Assert.True(conflict.Ambiguous);
        Assert.Null(conflict.Tfm);
        File.WriteAllText(Path.Combine(old, file), "invalid");
        Assert.Null(VrcftHostDetector.Detect([old], _root).Tfm);
        File.WriteAllText(Path.Combine(Dir("Logs"), "startup.log"), "VRCFT Version 5.2.3");
        Assert.Null(VrcftHostDetector.Detect([modern], _root).Tfm);
    }

    [Fact]
    public void MsixAndSteamLibraryAndManifestCandidatesAreDistinct()
    {
        string standard = Dir("roaming", "VRCFaceTracking");
        string store = Dir("local", "Packages", "96ba052f-0948-44d8-86c4-a0212e4ae047_example",
            "LocalCache", "Roaming", "VRCFaceTracking");
        var locations = VrcftHostDetector.DataLocations(Dir("roaming"), Dir("local"));
        Assert.Equal([new DataLocation(standard, false), new DataLocation(store, true)], locations);
        var library = Dir("library");
        var custom = Dir("custom");
        File.WriteAllText(Path.Combine(Dir("steam", "steamapps"), "libraryfolders.vdf"),
            $"\"path\" {JsonSerializer.Serialize(library)}");
        File.WriteAllText(Path.Combine(Dir("library", "config"), "appconfig.json"),
            JsonSerializer.Serialize(new { manifest_paths = new[] { Path.Combine(custom, "VRCFaceTracking.vrmanifest") } }));
        var candidates = VrcftHostDetector.SteamCandidates([Dir("steam")]).ToArray();
        Assert.Contains(Path.Combine(library, "steamapps", "common", "VRCFaceTracking"), candidates);
        Assert.Contains(custom, candidates);
    }

    private static MemoryStream Package(string version, string downloadTfm = "net10.0", string? extra = null)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            void Write(string name, string text)
            {
                using var output = new StreamWriter(zip.CreateEntry(name).Open());
                output.Write(text);
            }
            Write("module.json", JsonSerializer.Serialize(new
            {
                HeadsetProfile.PicoSpacePro.ModuleId, Version = version, AuthorName = "Dmao233", DllFileName = "PicoSpaceProModule.dll",
                DownloadUrl = $"{GitHubReleaseService.Repo}/releases/latest/download/VRCFT-PicoSpacePro-{downloadTfm}.zip"
            }));
            Write("LICENSE", "MITNC-1.0");
            zip.CreateEntryFromFile(typeof(PicoSpaceProConfig).Assembly.Location, "PicoSpaceProModule.dll");
            if (extra != null) Write(extra, "unexpected");
        }
        stream.Position = 0;
        return stream;
    }

    [Fact]
    public void InstallAndTwoRollbacksProtectVirtualDesktopAndExistingConfig()
    {
        var legacy = Dir("CustomLibs", "legacy");
        File.WriteAllText(Path.Combine(legacy, "UnifiedPicoModule.dll"), "original");
        var vd = Dir("CustomLibs", "VirtualDesktopExtra");
        var mixed = Dir("CustomLibs", "4d885bd8-e97f-4e0d-be40-55c8503e0620");
        File.WriteAllText(Path.Combine(mixed, "module.json"), """{"DllFileName":"VirtualDesktop.dll"}""");
        var both = Dir("CustomLibs", "mixed");
        File.WriteAllText(Path.Combine(both, "VirtualDesktop.dll"), "original");
        foreach (var folder in new[] { vd, mixed, both })
            File.WriteAllText(Path.Combine(folder, "Pico4SAFTExtTrackingModule.dll"), "keep");
        var config = new LiveConfigService(_root);
        File.WriteAllText(config.ConfigPath, """{"note":42}""");
        var installer = new ModuleInstallerService(_root);
        using var first = Package("1.3.0");
        using var second = Package("1.4.0");
        installer.Install(first, "net10.0");
        Assert.False(Directory.Exists(legacy));
        foreach (var folder in new[] { vd, mixed, both }) Assert.True(Directory.Exists(folder));
        installer.Install(second, "net10.0");
        Assert.Equal("1.4.0", installer.Installed()!.Version);
        installer.Rollback();
        Assert.Equal("1.3.0", installer.Installed()!.Version);
        Assert.False(Directory.Exists(legacy));
        installer.Rollback();
        Assert.False(installer.CanRollback);
        Assert.Null(installer.Installed());
        Assert.Equal("original", File.ReadAllText(Path.Combine(legacy, "UnifiedPicoModule.dll")));
        Assert.Equal(42, config.Read()["note"]!.GetValue<int>());
    }

    [Fact]
    public void RollbackCollisionLeavesCurrentModuleIntact()
    {
        const string id = "8322e16d-c38b-42f0-8d35-68f27227b442";
        Dir("CustomLibs", id);
        var installer = new ModuleInstallerService(_root);
        using var archive = Package("1.3.0");
        installer.Install(archive, "net10.0");
        File.WriteAllText(Path.Combine(Dir("CustomLibs", id), "VirtualDesktop.dll"), "keep");
        Assert.ThrowsAny<IOException>(installer.Rollback);
        Assert.True(installer.CanRollback);
        Assert.Equal("1.3.0", installer.Installed()!.Version);
    }

    [Theory]
    [InlineData("net7.0", "net7.0", null)]
    [InlineData("net10.0", "net7.0", null)]
    [InlineData("net10.0", "net10.0", "../outside.dll")]
    public void RejectMismatchedOrUnsafePayloadBeforeMovingAnything(string tfm, string urlTfm, string? extra)
    {
        var installer = new ModuleInstallerService(_root);
        using var stream = Package("1.3.0", urlTfm, extra);
        Assert.Throws<InvalidDataException>(() => installer.Install(stream, tfm));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Theory]
    [InlineData("PICO Connect")]
    [InlineData("PICO Connect TMP")]
    public void RepairConnectIsIdempotentAndPreservesOtherKeys(string name)
    {
        string settings = Path.Combine(Dir(name), "settings.json");
        File.WriteAllText(settings, """{"lab":{"faceTrackingMode":2,"faceTrackingTransferProtocol":1,"keep":42}}""");
        Assert.False(ModuleInstallerService.InspectConnect(_root).Single().Ready);
        ModuleInstallerService.InspectConnect(_root, true);
        ModuleInstallerService.InspectConnect(_root, true);
        var result = Assert.Single(ModuleInstallerService.InspectConnect(_root));
        Assert.Equal(1, result.Mode);
        Assert.Equal(2, result.Protocol);
        Assert.Single(Directory.GetFiles(Dir(name), "*.bak"));
        Assert.Equal(42, JsonNode.Parse(File.ReadAllText(settings))!["lab"]!["keep"]!.GetValue<int>());
    }

    [Theory]
    [InlineData("v2.1.0", "1.11.8", 1)]
    [InlineData("1.4.0-beta.2", "1.4.0-beta.10", -1)]
    [InlineData("1.3.0+rev", "1.3.0", 0)]
    [InlineData("1.4.0-rc.1", "1.4.0", -1)]
    public void ReleasePrecedenceIsSemantic(string left, string right, int sign) =>
        Assert.Equal(sign, Math.Sign(GitHubReleaseService.Compare(left, right)));

    private sealed class FakeHttp(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Contains($"PspCalibrationStudio/{CalibrationConstants.StudioVersion}", request.Headers.UserAgent.ToString());
            return Task.FromResult(reply(request));
        }
    }

    private sealed class Recorder : IProgress<int>
    {
        public readonly List<int> Values = [];
        public void Report(int value) => Values.Add(value);
    }

    [Fact]
    public async Task LatestSelectsOnlyMatchingAssetsAndReportsProgress()
    {
        string json = JsonSerializer.Serialize(new
        {
            tag_name = "v1.4.0", body = "Studio: 1.4.1\nModule: 1.4.0",
            assets = new[] { "net10.0", "net7.0" }.Select(tfm => GitHubReleaseService.AssetName(tfm))
                .Select(name => new { name, browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.4.0/{name}" })
        });
        using var http = new HttpClient(new FakeHttp(request =>
        {
            if (request.RequestUri!.AbsoluteUri == GitHubReleaseService.Latest)
                return new(HttpStatusCode.OK) { Content = new StringContent(json) };
            Assert.EndsWith("net7.0.zip", request.RequestUri.AbsoluteUri);
            return new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
        }));
        var service = new GitHubReleaseService(http);
        var release = await service.CheckAsync();
        Assert.NotNull(release);
        Assert.Equal("1.4.1", release.StudioVersion);
        Assert.Equal("1.4.0", release.ModuleVersion);
        Assert.EndsWith("net10.0.zip", release.For("net10.0")!.AbsoluteUri);
        Assert.Throws<ArgumentException>(() => release.For("unknown"));
        var progress = new Recorder();
        using var result = await service.DownloadAsync(release, "net7.0", progress);
        Assert.Equal(3, result.Length);
        Assert.Equal(100, progress.Values.Last());
        Assert.Null(GitHubReleaseService.Parse(json.Replace("github.com", "example.invalid")).For("net7.0"));
    }

    [Fact]
    public async Task OfflineCheckReturnsNoRelease()
    {
        using var http = new HttpClient(new FakeHttp(_ => throw new HttpRequestException()));
        Assert.Null(await new GitHubReleaseService(http).CheckAsync());
    }

    [Fact]
    public void LiveTuningPreservesUnknownFieldsAndUsesRealHotReloadSchema()
    {
        var config = new LiveConfigService(_root);
        File.WriteAllText(config.ConfigPath, """{"eye":{"Dynamics":{"future":42}},"extra":[1,2],"Transport":{"Header16Port":30000}}""");
        config.Tune("Eye.Dynamics.Enabled", JsonSerializer.SerializeToElement(false));
        config.Tune("Tongue.Gain", JsonSerializer.SerializeToElement(1.5));
        var runtime = JsonSerializer.Deserialize<PicoSpaceProConfig>(File.ReadAllText(config.ConfigPath), PicoSpaceProConfig.SerializerOptions)!;
        Assert.False(runtime.Eye.Dynamics.Enabled);
        Assert.Equal(1.5f, runtime.Tongue.Gain);
        Assert.Throws<ArgumentOutOfRangeException>(() => config.Tune("Tongue.Gain", JsonSerializer.SerializeToElement(100)));
        Assert.Throws<ArgumentException>(() => config.Tune("Transport.Header16Port", JsonSerializer.SerializeToElement(0)));
        config.SelectPreset("RawNeutral");
        Assert.False(config.Effective()["Tongue"]!["Enabled"]!.GetValue<bool>());
        config.SelectPreset("PspDefault");
        Assert.True(config.Effective()["Tongue"]!["Enabled"]!.GetValue<bool>());
        Assert.Equal(42, config.Read()["Eye"]!["Dynamics"]!["future"]!.GetValue<int>());
        Assert.Equal(2, config.Read()["extra"]!.AsArray().Count);
        Assert.Equal(30000, config.Read()["Transport"]!["Header16Port"]!.GetValue<int>());
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Fact]
    public void CorruptJsonIsNeverSilentlyOverwritten()
    {
        var config = new LiveConfigService(_root);
        File.WriteAllText(config.ConfigPath, "{");
        Assert.ThrowsAny<JsonException>(() => config.SelectPreset("PspDefault"));
        Assert.Equal("{", File.ReadAllText(config.ConfigPath));
    }

    private static Dictionary<string, IReadOnlyList<CalibrationPacketRecord>> Session()
    {
        var result = new Dictionary<string, IReadOnlyList<CalibrationPacketRecord>>();
        int n = 0;
        foreach (var stage in CalibrationConstants.CanonicalStages)
        {
            var packets = new List<CalibrationPacketRecord>();
            for (int i = 0; i < 40; i++)
            {
                float[] shapes = new float[52];
                shapes[7] = stage.Key == "jaw_open" ? 0.8f : 0.05f;
                shapes[28] = shapes[38] = stage.Key == "blink_squint" ? 0.85f : 0.12f;
                shapes[31] = shapes[35] = stage.Key == "eye_gaze" ? 0.4f : 0.1f;
                packets.Add(new(n / 90.0, 29765, 912, "private-sender", "StreamingHeader16", stage.Key,
                    new("private-header", 0, 51, 2, 1, 0, 1, 1, 9000000000L), "private-tail",
                    new(7000000000L + n++ * 11111111L, shapes, new float[20], new float[10], 0, new float[10], 0)));
            }
            result.Add(stage.Key, packets);
        }
        return result;
    }

    [Fact]
    public void PersonalFitMatchesReplayAndRestoresOriginalAfterAtomicSave()
    {
        var config = new LiveConfigService(_root);
        config.EnsureCreated();
        var original = config.Read();
        var session = Session();
        var service = new PersonalCalibrationService(config);
        var preview = service.Preview(session);
        Assert.Equal(400, preview.Frames);
        Assert.Contains(preview.Changes, c => c.Field == "GazeGainUp" && c.After != c.Before);
        Assert.False(config.CanRestore);
        var bundle = CaptureExporter.Export(_root, session);
        using (var zip = ZipFile.OpenRead(bundle.ZipPath))
        {
            Assert.Equal(3, zip.Entries.Count);
            foreach (var item in zip.Entries)
            {
                using var reader = new StreamReader(item.Open());
                Assert.DoesNotContain("private-", reader.ReadToEnd());
            }
        }
        var frames = JsonlCaptureReader.ReadFile(bundle.JsonlPath);
        Assert.Equal(400, frames.Count);
        var replay = ReplayAnalyzer.Analyze(frames, ConfigPresets.CreatePspDefault()).SuggestedConfig;
        service.Apply(preview);
        Assert.True(config.CanRestore);
        var actual = config.Read();
        Assert.Equal(replay.Eye.GazeGainUp, actual["Eye"]!["GazeGainUp"]!.GetValue<float>());
        Assert.Equal(replay.Channels["JawOpen"].Offset, actual["Channels"]!["JawOpen"]!["Offset"]!.GetValue<float>());
        Assert.Equal(2, actual["SchemaVersion"]!.GetValue<int>());
        Assert.Equal("Personal", actual["CalibrationMode"]!.GetValue<string>());
        Assert.Equal(replay.Eye.BlinkOpenThresholdL, actual["Eye"]!["BlinkOpenThresholdL"]!.GetValue<float>());
        Assert.Equal(replay.Eye.BlinkOpenThresholdR, actual["Eye"]!["BlinkOpenThresholdR"]!.GetValue<float>());
        Assert.Equal("PspCalibrated", actual["Preset"]!.GetValue<string>());
        config.Restore();
        Assert.True(JsonNode.DeepEquals(original, config.Read()));
    }

    [Fact]
    public void StoredPersonalFitSurvivesAutoAndRawWithoutBecomingActive()
    {
        var config = new LiveConfigService(_root);
        var service = new PersonalCalibrationService(config);
        Assert.Throws<InvalidOperationException>(() => config.SelectPreset("Personal"));
        service.Apply(service.Preview(Session()));
        var personal = config.Effective();
        config.SelectPreset("Auto");
        Assert.Empty(config.Effective()["Channels"]!.AsObject());
        Assert.Equal(0f, config.Effective()["Eye"]!["GazeRestOffsetY"]!.GetValue<float>());
        config.SelectPreset("Raw");
        Assert.Equal("Raw", config.Effective()["CalibrationMode"]!.GetValue<string>());
        config.SelectPreset("Personal");
        var restored = config.Effective();
        Assert.True(JsonNode.DeepEquals(personal["Channels"], restored["Channels"]));
        Assert.True(JsonNode.DeepEquals(personal["Eye"], restored["Eye"]));
        Assert.False(restored["AutoFace"]!.GetValue<bool>());
    }

    [Fact]
    public void IncompleteOrStalePreviewDoesNotReplaceLiveEdits()
    {
        var config = new LiveConfigService(_root);
        var service = new PersonalCalibrationService(config);
        var stages = Session();
        var preview = service.Preview(stages);
        config.Tune("Eye.GazeGainX", JsonSerializer.SerializeToElement(2.0));
        Assert.Throws<InvalidOperationException>(() => service.Apply(preview));
        stages.Remove("neutral");
        Assert.Throws<InvalidDataException>(() => service.Preview(stages));
        Assert.False(config.CanRestore);
    }

    [Fact]
    public void DiagnosticReportExcludesPathsAndConfigurationContents()
    {
        var config = new LiveConfigService(_root);
        File.WriteAllText(config.ConfigPath, """{"note":"private-marker"}""");
        var host = new HostInfo("5.2.3", "net7.0", false, _root);
        var status = DiagnosticsService.Inspect(new(_root, false), host, _root);
        string report = DiagnosticsService.Report(status, [new(29765, true, 90, "StreamingHeader16")]);
        Assert.Contains("90 Hz", report);
        Assert.DoesNotContain(_root, report);
        Assert.DoesNotContain("private-marker", report);
    }

    [Fact]
    public async Task AtomicWriteIsObservedByTheRunningModuleWatcher()
    {
        var config = new LiveConfigService(_root);
        config.EnsureCreated();
        using var reader = new LiveConfigManager(config.ConfigPath, debounceMs: 200);
        Assert.True(reader.LoadOrInitialize());
        var observed = new TaskCompletionSource<float>(TaskCreationOptions.RunContinuationsAsynchronously);
        reader.ConfigReloaded += value => observed.TrySetResult(value.Eye.Conjugate.ConjugateWeightY);
        reader.StartWatching();
        config.Tune("Eye.Conjugate.ConjugateWeightY", JsonSerializer.SerializeToElement(.47));
        Assert.Equal(.47f, await observed.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void FirstPersonalApplyCanRestoreDefaultsAndExistingFilterOwnershipIsPreserved()
    {
        var config = new LiveConfigService(_root);
        var service = new PersonalCalibrationService(config);
        service.Apply(service.Preview(Session()));
        config.Restore();
        Assert.Equal("PspDefault", config.Read()["Preset"]!.GetValue<string>());
        File.WriteAllText(config.ConfigPath, """{"Channels":{"JawOpen":{"BypassFilter":true,"custom":123}}}""");
        service.Apply(service.Preview(Session()));
        var jaw = config.Read()["Channels"]!["JawOpen"]!;
        Assert.True(jaw["BypassFilter"]!.GetValue<bool>());
        Assert.Equal(123, jaw["custom"]!.GetValue<int>());
    }

    [Fact]
    public void UnchangingSessionRejectsPersonalFit()
    {
        var stages = Session();
        foreach (var frame in stages.Values.SelectMany(s => s)) Array.Clear(frame.Body.Shapes);
        var service = new PersonalCalibrationService(new LiveConfigService(_root));
        Assert.Throws<InvalidDataException>(() => service.Preview(stages));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void InvalidConnectSettingsAndVirtualDesktopAtTargetFailClosed()
    {
        string settings = Path.Combine(Dir("PICO Connect"), "settings.json");
        File.WriteAllText(settings, "{broken");
        Assert.True(Assert.Single(ModuleInstallerService.InspectConnect(_root)).Invalid);
        Assert.ThrowsAny<JsonException>(() => ModuleInstallerService.InspectConnect(_root, true));
        Assert.Equal("{broken", File.ReadAllText(settings));
        var path = Path.Combine(Dir("CustomLibs", HeadsetProfile.PicoSpacePro.ModuleId), "VirtualDesktopModule.dll");
        File.WriteAllText(path, "untouched");
        using var package = Package("1.3.0");
        var installer = new ModuleInstallerService(_root);
        Assert.ThrowsAny<IOException>(() => installer.Install(package, "net10.0"));
        Assert.Equal("untouched", File.ReadAllText(path));
    }

    [Fact]
    public void StaleRollbackDoesNotDisplaceExternalUpgrade()
    {
        var installer = new ModuleInstallerService(_root);
        using var stream = Package("1.3.0");
        installer.Install(stream, "net10.0");
        string metadata = Path.Combine(_root, "CustomLibs", HeadsetProfile.PicoSpacePro.ModuleId, "module.json");
        File.WriteAllText(metadata, File.ReadAllText(metadata).Replace("1.3.0", "1.4.0"));
        Assert.Throws<IOException>(installer.Rollback);
        Assert.Equal("1.4.0", installer.Installed()!.Version);
        Assert.True(installer.CanRollback);
    }
}
