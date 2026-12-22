using System.Text.Json;
using System.Text.Json.Nodes;
using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record StudioState(
    bool OnboardingCompleted,
    string? LastSeenVersion,
    Headset Headset = Headset.PicoSpacePro,
    int LaunchCount = 0,
    bool StarPromptDismissed = false,
    bool StarClicked = false);

/// <summary>What Studio has already shown on this PC. Kept apart from the tracking config, and holds nothing personal.</summary>
public sealed class StudioStateService(string folder)
{
    public const string FileName = "PicoSpaceProStudioState.json";
    public const int CurrentSchema = 1;
    public const string None = "none", Onboarding = "onboarding", WhatsNew = "whatsNew";
    public string FilePath { get; } = Path.Combine(folder, FileName);

    /// <summary>Null when Studio has never saved its state, or when the file is damaged.</summary>
    public StudioState? Read()
    {
        try
        {
            var doc = AtomicJson.Read(FilePath);
            string? seen = doc["LastSeenVersion"]?.GetValue<string>();
            int launchCount = doc["LaunchCount"]?.GetValue<int>() ?? 0;
            if (launchCount < 0) return null;
            bool starClicked = doc["StarClicked"]?.GetValue<bool>() ?? false;
            bool starDismissed = (doc["StarPromptDismissed"]?.GetValue<bool>() ?? false) || starClicked;
            return new(doc["OnboardingCompleted"]?.GetValue<bool>() ?? false,
                seen != null && GitHubReleaseService.ValidVersion(seen) ? seen : null,
                ParseHeadset((doc["Headset"] as JsonValue)?.ToString()),
                launchCount,
                starDismissed,
                starClicked);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>Only the exact names count. Anything else, including a number, means the default.</summary>
    public static Headset ParseHeadset(string? name) =>
        HeadsetProfile.All.FirstOrDefault(p => p.Id == name)?.Headset ?? Headset.PicoSpacePro;

    private StudioState Save(StudioState state)
    {
        var normalized = state with
        {
            LaunchCount = Math.Max(0, state.LaunchCount),
            StarPromptDismissed = state.StarPromptDismissed || state.StarClicked
        };
        AtomicJson.Write(FilePath, new JsonObject
        {
            ["SchemaVersion"] = CurrentSchema,
            ["OnboardingCompleted"] = normalized.OnboardingCompleted,
            ["LastSeenVersion"] = normalized.LastSeenVersion,
            ["Headset"] = normalized.Headset.ToString(),
            ["LaunchCount"] = normalized.LaunchCount,
            ["StarPromptDismissed"] = normalized.StarPromptDismissed,
            ["StarClicked"] = normalized.StarClicked
        });
        return normalized;
    }

    /// <summary>Counts a real cold launch once per Studio process without changing welcome progress.</summary>
    public StudioState RecordLaunch()
    {
        var current = Read() ?? New;
        return Save(current with { LaunchCount = current.LaunchCount + 1 });
    }

    /// <summary>The guide ends with this version's highlights, so its announcement counts as seen too.</summary>
    public StudioState CompleteOnboarding(string version) => Save((Read() ?? New) with { OnboardingCompleted = true, LastSeenVersion = version });
    public StudioState AcknowledgeRelease(string version) => Save((Read() ?? New) with { LastSeenVersion = version });

    /// <summary>Permanently suppresses the one-time second-launch Star reminder.</summary>
    public StudioState DismissStarPrompt() => Save((Read() ?? New) with { StarPromptDismissed = true });

    /// <summary>Records that the user opened the GitHub repository to star it, and suppresses future prompts.</summary>
    public StudioState MarkStarClicked() => Save((Read() ?? New) with { StarClicked = true, StarPromptDismissed = true });

    /// <summary>Remembers the headset without marking the guide or an announcement as seen.</summary>
    public StudioState SelectHeadset(Headset headset) => Save((Read() ?? New) with { Headset = headset });
    private static StudioState New => new(false, null);

    /// <summary>An installed module or a live config means the user knew this app before it kept state.</summary>
    public static bool HasInstallation(IEnumerable<DataLocation> locations) => locations.Any(l => HeadsetProfile.All.Any(p =>
        Directory.Exists(Path.Combine(l.Root, "CustomLibs", p.ModuleId)) || File.Exists(Path.Combine(l.Root, p.ConfigFileName))));

    /// <summary>At most one welcome per launch: the guide for a new user, the announcement for everyone else.</summary>
    public static string Welcome(StudioState? state, bool hasInstallation, string version) => state switch
    {
        { LastSeenVersion: { } seen } => seen == version ? None : WhatsNew,
        { OnboardingCompleted: true } => WhatsNew,
        _ => hasInstallation ? WhatsNew : Onboarding
    };

    /// <summary>Shows the one-time Star reminder starting from the second launch once onboarding is done and no modal is open.</summary>
    public static bool ShouldShowStarPrompt(StudioState? state, bool activeModalBlocking = false, bool dismissedInSession = false) =>
        state is { OnboardingCompleted: true, LaunchCount: >= 2, StarPromptDismissed: false, StarClicked: false }
        && !activeModalBlocking
        && !dismissedInSession;
}
