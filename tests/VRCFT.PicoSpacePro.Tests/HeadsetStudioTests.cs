extern alias StudioModels;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using PspReplayCalibrator;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using StudioModels::VRCFT.PicoSpacePro.Configuration;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

/// <summary>Studio serving two headsets: selection, matching downloads, one module at a time, and tagged captures.</summary>
public sealed class HeadsetStudioTests : IDisposable
{
    private const string Current = CalibrationConstants.StudioVersion;
    private static readonly HeadsetProfile Psp = HeadsetProfile.PicoSpacePro, P4p = HeadsetProfile.Pico4Pro;
    private readonly string _root = Directory.CreateTempSubdirectory("headset-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);
    private string Lib(HeadsetProfile headset) => Path.Combine(_root, "CustomLibs", headset.ModuleId);
    private ModuleInstallerService Installer(HeadsetProfile headset) => new(_root, headset);

    // ---- Selection ----

    [Fact]
    public void SelectedHeadsetIsRememberedWithoutTouchingTheWelcome()
    {
        var service = new StudioStateService(_root);
        Assert.Equal(Headset.PicoSpacePro, new StudioState(false, null).Headset);
        service.SelectHeadset(Headset.Pico4Pro);
        Assert.Equal(new StudioState(false, null, Headset.Pico4Pro), service.Read());
        Assert.Equal(StudioStateService.Onboarding, StudioStateService.Welcome(service.Read(), false, Current));
        service.CompleteOnboarding(Current);
        service.AcknowledgeRelease(Current);
        Assert.Equal(new StudioState(true, Current, Headset.Pico4Pro), service.Read());
        service.SelectHeadset(Headset.PicoSpacePro);
        Assert.Equal(new StudioState(true, Current), service.Read());
    }

    [Theory]
    [InlineData("""{"OnboardingCompleted":true,"LastSeenVersion":"1.4.1"}""")]
    [InlineData("""{"OnboardingCompleted":true,"LastSeenVersion":"1.4.1","Headset":"Quest"}""")]
    [InlineData("""{"OnboardingCompleted":true,"LastSeenVersion":"1.4.1","Headset":1}""")]
    public void OlderOrUnknownSelectionMeansSpacePro(string json)
    {
        var service = new StudioStateService(_root);
        File.WriteAllText(service.FilePath, json);
        Assert.Equal(new StudioState(true, "1.4.1"), service.Read());
        Assert.Equal(StudioStateService.WhatsNew, StudioStateService.Welcome(service.Read(), true, Current));
    }

    [Fact]
    public void APico4ProInstallationCountsAsAnExistingUser()
    {
        DataLocation[] here = [new(_root, false)];
        Assert.False(StudioStateService.HasInstallation(here));
        new LiveConfigService(_root, P4p).EnsureCreated();
        Assert.True(StudioStateService.HasInstallation(here));
    }

    // ---- Releases ----

    [Fact]
    public void ReleasesAreMatchedByHeadsetAndRuntime()
    {
        GitHubRelease Release(params string[] names) => GitHubReleaseService.Parse(JsonSerializer.Serialize(new
        {
            tag_name = "v1.5.0", body = "",
            assets = names.Select(name => new { name, browser_download_url = $"{GitHubReleaseService.Repo}/releases/download/v1.5.0/{name}" })
        }));
        var full = Release("VRCFT-PicoSpacePro-net7.0.zip", "VRCFT-PicoSpacePro-net10.0.zip", "VRCFT-Pico4Pro-net7.0.zip",
            "VRCFT-Pico4Pro-net10.0.zip", "PspCalibrationStudio-win-x64.zip", "VRCFT-PicoSpacePro-Windows-OneClick.zip");
        Assert.Equal(5, full.Assets.Count);
        foreach (var headset in HeadsetProfile.All)
            foreach (string tfm in GitHubReleaseService.Runtimes)
                Assert.EndsWith($"/v1.5.0/{headset.PackageName}-{tfm}.zip", full.For(tfm, headset)!.AbsoluteUri);
        // A release from before PICO 4 Pro support offers nothing instead of the wrong module.
        var old = Release("VRCFT-PicoSpacePro-net7.0.zip", "VRCFT-PicoSpacePro-net10.0.zip");
        Assert.Null(old.For("net10.0", P4p));
        Assert.NotNull(old.For("net10.0"));
    }

    // ---- Installing ----

    private static MemoryStream Package(HeadsetProfile headset, string version = Current, HeadsetProfile? dllOf = null)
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
                headset.ModuleId, Version = version, AuthorName = "Dmao233", headset.DllFileName,
                DownloadUrl = $"{GitHubReleaseService.Repo}/releases/latest/download/{headset.PackageName}-net10.0.zip"
            }));
            Write("LICENSE", "MITNC-1.0");
            Write(Path.GetFileNameWithoutExtension(headset.ConfigFileName) + ".example.json", "{}");
            zip.CreateEntryFromFile(AssemblyReferenceAuditTests.ResolveModuleAssemblyPath((dllOf ?? headset).Id, "net10.0"), headset.DllFileName);
        }
        stream.Position = 0;
        return stream;
    }

    private void Install(HeadsetProfile headset, string version = Current)
    {
        using var package = Package(headset, version);
        Installer(headset).Install(package, "net10.0", version);
    }

    [Fact]
    public void SwitchingHeadsetsNeverLeavesTwoModulesAndCanBeTakenBack()
    {
        Install(Psp, "1.4.1");
        File.WriteAllText(Path.Combine(_root, Psp.ConfigFileName), """{"SchemaVersion":2,"CalibrationMode":"Personal","note":7}""");
        Assert.Equal([Psp], Installer(P4p).Others);

        Install(P4p);
        Assert.False(Directory.Exists(Lib(Psp)));
        Assert.Equal(new InstalledModule(Current, "net10.0"), Installer(P4p).Installed());
        Assert.Empty(Installer(P4p).Others);
        Assert.True(File.Exists(Path.Combine(_root, P4p.ConfigFileName)));
        Assert.Contains("\"note\":7", File.ReadAllText(Path.Combine(_root, Psp.ConfigFileName)));

        // The rollback works from either headset's page, and says which module comes back.
        Assert.Equal(Headset.PicoSpacePro, Installer(P4p).RollbackHeadset);
        Installer(Psp).Rollback();
        Assert.Null(Installer(P4p).Installed());
        Assert.Equal("1.4.1", Installer(Psp).Installed()!.Version);
        Assert.Null(Installer(Psp).RollbackHeadset);
        Assert.True(Installer(Psp).CanRollback);
        Installer(P4p).Rollback();
        Assert.False(Installer(Psp).CanRollback);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_root, "CustomLibs")));
    }

    private HealthSnapshot Inspect(HeadsetProfile headset) =>
        DiagnosticsService.Inspect(new(_root, false), new HostInfo("6.0.1", "net10.0", false, "runtime"), _root, headset);

    [Fact]
    public void TwoInstalledModulesAreReportedAndOneClickKeepsTheSelectedOne()
    {
        Install(P4p);
        string aside = Path.Combine(_root, "aside");
        Directory.Move(Lib(P4p), aside);
        Install(Psp);
        Assert.False(Inspect(Psp).Conflict);
        Directory.Move(aside, Lib(P4p)); // for example installed from VRCFT's own module list
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Lib(P4p), "Assets")).FullName, "mine.png"), "keep");

        foreach (var headset in HeadsetProfile.All) Assert.True(Inspect(headset).Conflict);
        Assert.Contains("otherHeadsetModule=True", DiagnosticsService.Report(Inspect(P4p), []));

        Installer(P4p).KeepOnly();
        var status = Inspect(P4p);
        Assert.False(status.Conflict || status.OtherModule);
        Assert.Equal(Current, status.Module!.Version);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(Lib(P4p), "Assets", "mine.png")));
        Assert.False(Directory.Exists(Lib(Psp)));
        Assert.True(Inspect(Psp).OtherModule);
        Assert.False(Inspect(Psp).Conflict);

        Installer(P4p).Rollback();
        Assert.True(Inspect(P4p).Conflict);
        Assert.Throws<InvalidOperationException>(() => new ModuleInstallerService(Path.Combine(_root, "empty"), P4p).KeepOnly());
    }

    [Fact]
    public void PackagesOfTheOtherHeadsetAreRejectedBeforeAnythingMoves()
    {
        using var wrong = Package(Psp);
        Assert.Throws<InvalidDataException>(() => Installer(P4p).Install(wrong, "net10.0"));
        using var disguised = Package(P4p, dllOf: Psp);
        Assert.Throws<InvalidDataException>(() => Installer(P4p).Install(disguised, "net10.0"));
        Assert.Empty(Directory.GetFileSystemEntries(_root));
    }

    [Fact]
    public void BackupsFromTheOlderStudioCanStillBeRolledBack()
    {
        Install(Psp);
        string marker = Directory.GetFiles(Path.Combine(_root, "Backup"), "installed", SearchOption.AllDirectories).Single();
        Assert.Equal(Current, File.ReadAllText(marker)); // the exact v1.4 form
        Installer(P4p).Rollback();
        Assert.Null(Installer(Psp).Installed());
    }

    [Fact]
    public void DiagnosticsWriteNothingAndIgnoreTheTmpClientForPico4Pro()
    {
        string settings = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "PICO Connect TMP")).FullName, "settings.json");
        File.WriteAllText(settings, """{"lab":{"faceTrackingMode":0}}""");
        string[] before = Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories);
        Assert.Single(Inspect(Psp).Connect);
        Assert.Empty(Inspect(P4p).Connect);
        Assert.Equal(before, Directory.GetFileSystemEntries(_root, "*", SearchOption.AllDirectories));
        string report = DiagnosticsService.Report(Inspect(P4p), []);
        Assert.StartsWith($"PICO 4 Pro · Studio {Current}\n", report);
        Assert.Contains("Pico4ProConfig.json missing", report);
        Assert.DoesNotContain(_root, report);
    }

    // ---- Tuning and calibration ----

    [Fact]
    public void TuningOneHeadsetLeavesTheOtherAlone()
    {
        var (psp, p4p) = (new LiveConfigService(_root), new LiveConfigService(_root, P4p));
        psp.EnsureCreated();
        string before = File.ReadAllText(psp.ConfigPath);
        p4p.Tune("Eye.Conjugate.ConjugateWeightX", JsonSerializer.SerializeToElement(0.3));
        p4p.SelectPreset("Raw");
        p4p.SelectPreset("Auto");
        p4p.Recenter();
        var effective = p4p.Effective();
        Assert.Equal(("P4pDefault", "Auto", 1), (effective["Preset"]!.GetValue<string>(), effective["CalibrationMode"]!.GetValue<string>(),
            effective["RecenterNonce"]!.GetValue<int>()));
        Assert.Equal(0.12f, effective["Eye"]!["Conjugate"]!["ConjugateWeightX"]!.GetValue<float>());
        Assert.Equal(before, File.ReadAllText(psp.ConfigPath));
        Assert.True(p4p.CanRestore);
        Assert.False(psp.CanRestore);
    }

    private static Dictionary<string, IReadOnlyList<CalibrationPacketRecord>> Session(float weakerBlink = 0.85f)
    {
        var result = new Dictionary<string, IReadOnlyList<CalibrationPacketRecord>>();
        int n = 0;
        foreach (var stage in CalibrationConstants.CanonicalStages)
            result[stage.Key] = Enumerable.Range(0, 40).Select(_ =>
            {
                var shapes = new float[52];
                shapes[7] = stage.Key == "jaw_open" ? 0.8f : 0.25f;
                shapes[28] = stage.Key == "blink_squint" ? 0.95f : 0.12f;
                shapes[38] = stage.Key == "blink_squint" ? weakerBlink : 0.15f;
                shapes[31] = shapes[35] = stage.Key == "eye_gaze" ? 0.5f : 0.1f;
                return new CalibrationPacketRecord(n / 90.0, 29765, 912, "private-sender", "StreamingHeader16", stage.Key,
                    new("private-header", 0, 51, 2, 1, 0, 1, 1, 9000000000L), "private-tail",
                    new(7000000000L + n++ * 11111111L, shapes, new float[20], new float[10], 0, new float[10], 0));
            }).ToArray();
        return result;
    }

    [Fact]
    public void GuidedCalibrationWritesTheSelectedHeadsetsModel()
    {
        var config = new LiveConfigService(_root, P4p);
        var service = new PersonalCalibrationService(config);
        service.Apply(service.Preview(Session(weakerBlink: 0.70f)));
        Assert.False(File.Exists(Path.Combine(_root, Psp.ConfigFileName)));
        var saved = ConfigPresets.Load(File.ReadAllText(config.ConfigPath), P4p);
        Assert.Equal((CalibrationMode.Personal, "P4pCalibrated", 0.12f, 0.12f), (saved.CalibrationMode, saved.Preset,
            saved.Eye.Conjugate.ConjugateWeightX, saved.SmileBlinkCap));
        // Both lids can close completely, even though the right eye camera reads lower.
        Assert.InRange(saved.Eye.BlinkClosedThreshold, 0.55f, 0.70f);
        Assert.Equal(0.25f, saved.Channels["JawOpen"].Offset, 0.001f);
    }

    [Theory]
    [InlineData(Headset.PicoSpacePro, "psp_calibration_")]
    [InlineData(Headset.Pico4Pro, "p4p_calibration_")]
    public void FeedbackArchiveNamesTheHeadsetAndNothingPersonal(Headset id, string prefix)
    {
        var headset = HeadsetProfile.For(id);
        var bundle = CaptureExporter.Export(_root, Session(), headset);
        Assert.StartsWith(prefix, Path.GetFileName(bundle.ZipPath));
        using var zip = ZipFile.OpenRead(bundle.ZipPath);
        var files = zip.Entries.ToDictionary(e => e.FullName, e => { using var reader = new StreamReader(e.Open()); return reader.ReadToEnd(); });
        Assert.Equal(3, files.Count);
        foreach (string text in files.Values)
        {
            Assert.Contains(headset.Id, text);
            Assert.DoesNotContain(HeadsetProfile.All.Single(p => p != headset).Id, text);
            foreach (string secret in new[] { "private-", _root, Environment.UserName, Environment.MachineName })
                if (secret.Length > 3) Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
        }
        var summary = JsonNode.Parse(files.Single(f => f.Key.EndsWith(".summary.json")).Value)!;
        Assert.Equal((id.ToString(), Current, 2, 2, "StreamingHeader16"), (summary["headset"]!.GetValue<string>(),
            summary["app_version"]!.GetValue<string>(), summary["config_schema"]!.GetValue<int>(),
            summary["capture_schema"]!.GetValue<int>(), summary["packet_format"]!.GetValue<string>()));

        // The replay tool recognizes the headset from the recording.
        var frames = JsonlCaptureReader.ReadFile(bundle.JsonlPath);
        Assert.Equal(400, frames.Count);
        Assert.All(frames, f => Assert.Equal(id.ToString(), f.Headset));
    }

    [Fact]
    public void SwitchingHeadsetsDropsWhatWasLearned()
    {
        using var capture = new CalibrationSessionController();
        capture.Listen(false);
        capture.SelectHeadset(P4p);
        Assert.Null(capture.SessionFit);
        Assert.False(capture.Recording);
        // A fit is only offered from the snapshot of the selected headset.
        File.WriteAllText(Path.Combine(_root, Psp.SnapshotFileName), """{"SchemaVersion":1,"CapturedUtc":"2026-12-22T00:00:00Z","BlinkLocked":true,"CenterLocked":true}""");
        SnapshotChoice Choose(HeadsetProfile h) => new CalibrationLockService(new LiveConfigService(_root, h), _root)
            .Choose(null, false, true, DateTime.UtcNow);
        Assert.True(Choose(Psp).Status.Available);
        Assert.False(Choose(P4p).Status.Available);
    }
}
