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
    public void DamagedStateFallsBackToDetection(string json)
    {
        var service = new StudioStateService(_root);
        File.WriteAllText(service.FilePath, json);
        Assert.Null(service.Read());
        service.CompleteOnboarding(Current);
        Assert.Equal(new StudioState(true, Current), service.Read());
    }

    [Fact]
    public void StateFileHoldsFourFieldsAndNoPersonalData()
    {
        var service = new StudioStateService(_root);
        service.CompleteOnboarding(Current);
        var json = JsonNode.Parse(File.ReadAllText(service.FilePath))!.AsObject();
        Assert.Equal(["SchemaVersion", "OnboardingCompleted", "LastSeenVersion", "Headset"], json.Select(p => p.Key));
        Assert.Equal(1, json["SchemaVersion"]!.GetValue<int>());
        File.WriteAllText(service.FilePath, """{"LastSeenVersion":"../../etc"}""");
        Assert.Null(service.Read()!.LastSeenVersion);
    }

    [Fact]
    public void StateFileAloneDoesNotHideAStoreInstall()
    {
        string roaming = Path.Combine(_root, "roaming"), local = Path.Combine(_root, "local");
        string standard = Path.Combine(roaming, "VRCFaceTracking");
        new StudioStateService(standard).CompleteOnboarding(Current);
        Assert.Equal([new DataLocation(standard, false)], VrcftHostDetector.DataLocations(roaming, local));
        string store = Directory.CreateDirectory(Path.Combine(local, "Packages", "96ba052f-0948-44d8-86c4-a0212e4ae047_example",
            "LocalCache", "Roaming", "VRCFaceTracking")).FullName;
        Assert.Equal([new DataLocation(store, true)], VrcftHostDetector.DataLocations(roaming, local));
        new LiveConfigService(standard).EnsureCreated();
        Assert.Equal(2, VrcftHostDetector.DataLocations(roaming, local).Count);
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
