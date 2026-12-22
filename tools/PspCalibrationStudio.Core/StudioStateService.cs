using System.Text.Json;
using System.Text.Json.Nodes;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record StudioState(bool OnboardingCompleted, string? LastSeenVersion);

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
            return new(doc["OnboardingCompleted"]?.GetValue<bool>() ?? false,
                seen != null && GitHubReleaseService.ValidVersion(seen) ? seen : null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException
            or InvalidOperationException or FormatException) { return null; }
    }

    private StudioState Save(StudioState state)
    {
        AtomicJson.Write(FilePath, new JsonObject
        {
            ["SchemaVersion"] = CurrentSchema,
            ["OnboardingCompleted"] = state.OnboardingCompleted,
            ["LastSeenVersion"] = state.LastSeenVersion
        });
        return state;
    }

    /// <summary>The guide ends with this version's highlights, so its announcement counts as seen too.</summary>
    public StudioState CompleteOnboarding(string version) => Save(new(true, version));
    public StudioState AcknowledgeRelease(string version) => Save(new(Read()?.OnboardingCompleted ?? false, version));

    /// <summary>An installed module or a live config means the user knew this app before it kept state.</summary>
    public static bool HasInstallation(IEnumerable<DataLocation> locations) => locations.Any(l =>
        Directory.Exists(Path.Combine(l.Root, "CustomLibs", ModuleInstallerService.ModuleId))
        || File.Exists(new LiveConfigService(l.Root).ConfigPath));

    /// <summary>At most one welcome per launch: the guide for a new user, the announcement for everyone else.</summary>
    public static string Welcome(StudioState? state, bool hasInstallation, string version) => state switch
    {
        { LastSeenVersion: { } seen } => seen == version ? None : WhatsNew,
        { OnboardingCompleted: true } => WhatsNew,
        _ => hasInstallation ? WhatsNew : Onboarding
    };
}
