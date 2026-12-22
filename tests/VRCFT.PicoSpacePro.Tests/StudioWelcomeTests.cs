extern alias StudioModels;
using System.Text.Json;
using System.Text.Json.Nodes;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using StudioModels::VRCFT.PicoSpacePro.Configuration;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

/// <summary>First-run guide, once-per-version announcement, and published release notes.</summary>
public sealed class StudioWelcomeTests : IDisposable
{
    private const string Current = CalibrationConstants.StudioVersion;
    private readonly string _root = Directory.CreateTempSubdirectory("welcome-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Route(StudioStateService service) =>
        StudioStateService.Welcome(service.Read(), StudioStateService.HasInstallation([new(_root, false)]), Current);

    [Fact]
    public void NewUserGetsTheGuideOnceAndNoSecondModal()
    {
        var service = new StudioStateService(_root);
        Assert.Null(service.Read());
        Assert.Equal(StudioStateService.Onboarding, Route(service));
        Assert.Equal(new StudioState(true, Current), service.CompleteOnboarding(Current));
        Assert.Equal(StudioStateService.None, Route(service));
        Assert.Equal(StudioStateService.WhatsNew, StudioStateService.Welcome(service.Read(), true, "1.6.0"));
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ExistingUserSeesTheAnnouncementOnceAndMaySkipTheGuide(bool module)
    {
        if (module) Directory.CreateDirectory(Path.Combine(_root, "CustomLibs", HeadsetProfile.PicoSpacePro.ModuleId));
        else new LiveConfigService(_root).EnsureCreated();
        var service = new StudioStateService(_root);
        Assert.Equal(StudioStateService.WhatsNew, Route(service));
        Assert.False(service.AcknowledgeRelease(Current).OnboardingCompleted);
        Assert.Equal(StudioStateService.None, Route(service));
        service.CompleteOnboarding(Current);
        Assert.True(service.AcknowledgeRelease(Current).OnboardingCompleted);
    }

    [Theory]
    [InlineData(true, "1.4.0", false, "whatsNew")]
    [InlineData(false, "1.4.0", false, "whatsNew")]
    [InlineData(true, null, false, "whatsNew")]
    [InlineData(true, Current, true, "none")]
    [InlineData(false, null, false, "onboarding")]
    [InlineData(false, null, true, "whatsNew")]
    public void WelcomeRouting(bool onboarded, string? seen, bool installed, string expected) =>
        Assert.Equal(expected, StudioStateService.Welcome(new(onboarded, seen), installed, Current));

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("""{"OnboardingCompleted":"yes"}""")]
    [InlineData("""{"LastSeenVersion":5}""")]
    [InlineData("""{"LaunchCount":"two"}""")]
    [InlineData("""{"LaunchCount":-1}""")]
    [InlineData("""{"StarPromptDismissed":"no"}""")]
    [InlineData("""{"StarClicked":1}""")]
    public void DamagedStateFallsBackToDetection(string json)
    {
        var service = new StudioStateService(_root);
        File.WriteAllText(service.FilePath, json);
        Assert.Null(service.Read());
        service.CompleteOnboarding(Current);
        Assert.Equal(new StudioState(true, Current), service.Read());
    }

    [Fact]
    public void StateFileHoldsSevenFieldsAndNoPersonalData()
    {
        var service = new StudioStateService(_root);
        service.CompleteOnboarding(Current);
        var json = JsonNode.Parse(File.ReadAllText(service.FilePath))!.AsObject();
        Assert.Equal(["SchemaVersion", "OnboardingCompleted", "LastSeenVersion", "Headset", "LaunchCount", "StarPromptDismissed", "StarClicked"], json.Select(p => p.Key));
        Assert.Equal(1, json["SchemaVersion"]!.GetValue<int>());
        Assert.Equal(0, json["LaunchCount"]!.GetValue<int>());
        Assert.False(json["StarPromptDismissed"]!.GetValue<bool>());
        Assert.False(json["StarClicked"]!.GetValue<bool>());
        File.WriteAllText(service.FilePath, """{"LastSeenVersion":"../../etc"}""");
        Assert.Null(service.Read()!.LastSeenVersion);
    }

    [Fact]
    public void LegacyStateFileDefaultsNewStarFieldsSafely()
    {
        var service = new StudioStateService(_root);
        File.WriteAllText(service.FilePath, """{"SchemaVersion":1,"OnboardingCompleted":true,"LastSeenVersion":"1.5.0","Headset":"Pico4Pro"}""");
        var state = service.Read();
        Assert.NotNull(state);
        Assert.Equal(new StudioState(true, "1.5.0", Headset.Pico4Pro, 0, false, false), state);
        // First launch after upgrading increments to 1 -> does not show Star prompt yet.
        var launch1 = service.RecordLaunch();
        Assert.Equal(1, launch1.LaunchCount);
        Assert.Equal(Headset.Pico4Pro, launch1.Headset);
        Assert.False(StudioStateService.ShouldShowStarPrompt(launch1));
        // Second launch increments to 2 -> shows Star prompt once no modal blocks.
        var launch2 = service.RecordLaunch();
        Assert.Equal(2, launch2.LaunchCount);
        Assert.True(StudioStateService.ShouldShowStarPrompt(launch2));
    }

    [Fact]
    public void StarPromptLifecycleCoversFirstSecondDismissAndClick()
    {
        var service = new StudioStateService(_root);
        // Launch 1: new user sees onboarding, never the Star prompt.
        var first = service.RecordLaunch();
        Assert.Equal(1, first.LaunchCount);
        Assert.Equal(StudioStateService.Onboarding, Route(service));
        Assert.False(StudioStateService.ShouldShowStarPrompt(first));

        var onboarded = service.CompleteOnboarding(Current);
        Assert.Equal(1, onboarded.LaunchCount);
        Assert.False(StudioStateService.ShouldShowStarPrompt(onboarded));

        // Launch 2: onboarding done, no blocking modal -> shows Star prompt.
        var second = service.RecordLaunch();
        Assert.Equal(2, second.LaunchCount);
        Assert.Equal(StudioStateService.None, Route(service));
        Assert.False(StudioStateService.ShouldShowStarPrompt(second, activeModalBlocking: true));
        Assert.False(StudioStateService.ShouldShowStarPrompt(second, dismissedInSession: true));
        Assert.True(StudioStateService.ShouldShowStarPrompt(second));

        // "Maybe later" / closing dismisses permanently without marking StarClicked.
        var dismissed = service.DismissStarPrompt();
        Assert.True(dismissed.StarPromptDismissed);
        Assert.False(dismissed.StarClicked);
        Assert.False(StudioStateService.ShouldShowStarPrompt(dismissed));

        // Launch 3+: stays permanently suppressed.
        var third = service.RecordLaunch();
        Assert.Equal(3, third.LaunchCount);
        Assert.False(StudioStateService.ShouldShowStarPrompt(third));
    }

    [Fact]
    public void StarringOnFirstLaunchSuppressesSecondLaunchPrompt()
    {
        var service = new StudioStateService(_root);
        service.RecordLaunch();
        service.CompleteOnboarding(Current);
        var clicked = service.MarkStarClicked();
        Assert.True(clicked.StarClicked);
        Assert.True(clicked.StarPromptDismissed);

        var second = service.RecordLaunch();
        Assert.Equal(2, second.LaunchCount);
        Assert.True(second.StarClicked);
        Assert.True(second.StarPromptDismissed);
        Assert.False(StudioStateService.ShouldShowStarPrompt(second));
    }

    [Fact]
    public void StarClickedInJsonImpliesPromptDismissed()
    {
        var service = new StudioStateService(_root);
        File.WriteAllText(service.FilePath, """{"SchemaVersion":1,"OnboardingCompleted":true,"LastSeenVersion":"1.5.1","Headset":"PicoSpacePro","LaunchCount":3,"StarPromptDismissed":false,"StarClicked":true}""");
        var state = service.Read();
        Assert.NotNull(state);
        Assert.True(state!.StarClicked);
        Assert.True(state.StarPromptDismissed);
        Assert.False(StudioStateService.ShouldShowStarPrompt(state));
    }

    [Theory]
    [InlineData("https://github.com/Dmao233/VRCFT-PicoSpacePro", true)]
    [InlineData("https://github.com/Dmao233/VRCFT-PicoSpacePro/", true)]
    [InlineData("https://GITHUB.COM/Dmao233/VRCFT-PicoSpacePro", true)]
    [InlineData("http://github.com/Dmao233/VRCFT-PicoSpacePro", false)]
    [InlineData("https://github.com/Dmao233/OtherRepo", false)]
    [InlineData("https://github.com/Dmao233/VRCFT-PicoSpacePro/issues", false)]
    [InlineData("https://github.com/Dmao233/VRCFT-PicoSpacePro?tab=readme", false)]
    [InlineData("https://github.com/Dmao233/VRCFT-PicoSpacePro#readme", false)]
    [InlineData("https://evil.example/Dmao233/VRCFT-PicoSpacePro", false)]
    [InlineData("https://user@github.com/Dmao233/VRCFT-PicoSpacePro", false)]
    [InlineData("https://github.com:8443/Dmao233/VRCFT-PicoSpacePro", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///etc/passwd", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void RepoUrlValidationAllowsOnlyOfficialHttpsRepository(string? url, bool allowed)
    {
        Assert.Equal(allowed, GitHubReleaseService.IsAllowedRepoUrl(url));
        if (allowed) Assert.Equal(new Uri(url!, UriKind.Absolute), GitHubReleaseService.ValidateRepoUrl(url));
        else Assert.Throws<ArgumentException>(() => GitHubReleaseService.ValidateRepoUrl(url));
    }

    [Fact]
    public void DataLocationsKeepsBothStandardAndStoreAndPrefersActiveHost()
    {
        string roaming = Path.Combine(_root, "roaming"), local = Path.Combine(_root, "local");
        string standard = Path.Combine(roaming, "VRCFaceTracking");
        new StudioStateService(standard).CompleteOnboarding(Current);
        Assert.Equal([new DataLocation(standard, false)], VrcftHostDetector.DataLocations(roaming, local));

        string store = Directory.CreateDirectory(Path.Combine(local, "Packages", "96ba052f-0948-44d8-86c4-a0212e4ae047_example",
            "LocalCache", "Roaming", "VRCFaceTracking")).FullName;
        var both = VrcftHostDetector.DataLocations(roaming, local);
        // Never drops %APPDATA% when MSIX exists.
        Assert.Equal([new DataLocation(standard, false), new DataLocation(store, true)], both);

        // Neither has VRCFT activity yet (standard only holds StudioStateService.FileName) -> falls back to 0 (%APPDATA%).
        Assert.Equal(0, VrcftHostDetector.SelectPreferredDataLocationIndex(both, runningProcessPaths: []));

        // Once MSIX has a VRCFT log, smart selection prefers MSIX (index 1).
        string storeLogs = Directory.CreateDirectory(Path.Combine(store, "Logs")).FullName;
        string storeLog = Path.Combine(storeLogs, "vrcft.log");
        File.WriteAllText(storeLog, "VRCFT Version 6.0.0");
        File.SetLastWriteTimeUtc(storeLog, new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc));
        Assert.Equal(1, VrcftHostDetector.SelectPreferredDataLocationIndex(both, runningProcessPaths: []));

        // Running a standalone non-MSIX process overrides log timestamps and selects %APPDATA% (index 0).
        Assert.Equal(0, VrcftHostDetector.SelectPreferredDataLocationIndex(both, runningProcessPaths: [@"C:\VRCFaceTracking\VRCFaceTracking.exe"]));

        // Running an MSIX WindowsApps process selects MSIX (index 1) even if %APPDATA% has newer logs.
        string stdLogs = Directory.CreateDirectory(Path.Combine(standard, "Logs")).FullName;
        string stdLog = Path.Combine(stdLogs, "vrcft.log");
        File.WriteAllText(stdLog, "VRCFT Version 5.2.3");
        File.SetLastWriteTimeUtc(stdLog, new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc));
        Assert.Equal(0, VrcftHostDetector.SelectPreferredDataLocationIndex(both, runningProcessPaths: []));
        Assert.Equal(1, VrcftHostDetector.SelectPreferredDataLocationIndex(both, runningProcessPaths:
            [@"C:\Program Files\WindowsApps\96ba052f-0948-44d8-86c4-a0212e4ae047_6.0.0.0_x64__abc\VRCFaceTracking.exe"]));
    }

    [Fact]
    public void HostDetectorHandlesMissingOrInvalidPathsSafely()
    {
        Assert.Null(VrcftHostDetector.LatestHostActivityUtc(Path.Combine(_root, "does-not-exist")));
        Assert.Null(VrcftHostDetector.LatestHostActivityUtc(""));
        var single = new[] { new DataLocation(Path.Combine(_root, "missing"), false) };
        Assert.Equal(0, VrcftHostDetector.SelectPreferredDataLocationIndex(single, runningProcessPaths: []));
    }

    [Fact]
    public void CrashReporterWritesLogFormatsBilingualMessageAndNeverThrows()
    {
        var ex = new InvalidOperationException("Simulated startup error");
        string logDir = Path.Combine(_root, "crash-logs");
        string? written = StudioCrashReporter.WriteReport(ex, "unit-test", logDir);
        Assert.NotNull(written);
        Assert.True(File.Exists(written!));
        string content = File.ReadAllText(written!);
        Assert.Contains("unit-test", content);
        Assert.Contains("InvalidOperationException", content);
        Assert.Contains("Simulated startup error", content);
        Assert.Contains($"v{Current}", content);

        string zhMsg = StudioCrashReporter.FormatUserMessage(ex, written, zh: true);
        string enMsg = StudioCrashReporter.FormatUserMessage(ex, written, zh: false);
        Assert.Contains("解除锁定", zhMsg);
        Assert.Contains(written!, zhMsg);
        Assert.Contains("Unblock", enMsg);
        Assert.Contains(written!, enMsg);

        // Passing an existing regular file path as logDirectory must not throw a secondary exception.
        string fileNotDir = Path.Combine(_root, "not-a-directory");
        File.WriteAllText(fileNotDir, "lock");
        Assert.Null(StudioCrashReporter.WriteReport(ex, "readonly-test", fileNotDir));
        Assert.Contains("crash.log", StudioCrashReporter.FormatUserMessage(ex, null, zh: false));
    }

    [Fact]
    public void InstallPs1ValidatesPayloadBeforeBackupSupportsRollbackAndStaysPs51Compatible()
    {
        string repoRoot = AssemblyReferenceAuditTests.FindRepoRoot();
        string path = Path.Combine(repoRoot, "tools", "installer", "install.ps1");
        byte[] raw = File.ReadAllBytes(path);
        Assert.True(raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF, "install.ps1 must keep UTF-8 BOM for Windows PowerShell 5.1.");
        string text = File.ReadAllText(path);
        Assert.Contains("\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));

        int mainIdx = text.IndexOf("# ======================== Main ========================", StringComparison.Ordinal);
        Assert.True(mainIdx > 0);
        string mainBody = text[mainIdx..];
        int resolveIdx = mainBody.IndexOf("Resolve-PayloadDirectory", StringComparison.Ordinal);
        int backupIdx = mainBody.IndexOf("Backup-ConflictingPicoModules", StringComparison.Ordinal);
        int installIdx = mainBody.IndexOf("Install-ModuleFiles", StringComparison.Ordinal);
        int restoreIdx = mainBody.IndexOf("Restore-BackedUpModules", StringComparison.Ordinal);
        Assert.True(resolveIdx > 0 && backupIdx > resolveIdx && installIdx > backupIdx && restoreIdx > installIdx,
            "Main flow must validate payload before moving old modules and restore backups on install failure.");

        // Guard against PowerShell 7-only operators (??, &&, ||).
        Assert.DoesNotContain("??", text);
        Assert.DoesNotContain("&&", text);
        Assert.DoesNotContain("||", text);
    }

    private static GitHubRelease Parse(object? body, object? published = null) => GitHubReleaseService.Parse(JsonSerializer.Serialize(new
    {
        tag_name = "v1.5.0", body, published_at = published ?? "2026-12-22T05:57:36Z", assets = Array.Empty<object>()
    }));

    [Fact]
    public void ReleaseNotesAndDateArePassedThrough()
    {
        var release = Parse("## Highlights / 核心升级\r\n\r\n- **Lock** `psp_<timestamp>.zip`\r\n  - nested\r\nStudio: 1.6.0");
        Assert.Equal("## Highlights / 核心升级\n\n- **Lock** `psp_<timestamp>.zip`\n  - nested\nStudio: 1.6.0", release.ReleaseNotes);
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 5, 57, 36, TimeSpan.Zero), release.PublishedAt);
        Assert.Equal(("1.5.0", "1.6.0"), (release.ModuleVersion, release.StudioVersion));
    }

    [Fact]
    public void ReleaseNotesAreBoundedAndCleaned()
    {
        var release = Parse("A<!-- hidden\nnote --><script src=\"x\">b</script>\u202Ec\u0000\n\n\n\n<img src=x onerror=1>d");
        Assert.Equal("Abc\n\nd", release.ReleaseNotes);
        var lines = string.Join("\n", Enumerable.Repeat("- a line of release notes", 5000));
        string bounded = Parse(lines).ReleaseNotes;
        Assert.InRange(bounded.Length, 20_000, 24_010);
        Assert.EndsWith("notes\n\n…", bounded);
        Assert.Equal("", Parse(null).ReleaseNotes);
        Assert.Equal("", Parse(5).ReleaseNotes);
        Assert.Null(Parse("x", "yesterday-ish").PublishedAt);
    }
}
