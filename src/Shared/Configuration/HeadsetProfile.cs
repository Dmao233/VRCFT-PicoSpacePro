using System.Text.Json.Serialization;
using VRCFT.PicoSpacePro.Processing;

namespace VRCFT.PicoSpacePro.Configuration;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Headset { PicoSpacePro, Pico4Pro }

/// <summary>
/// Everything that differs between the two modules: identity, file names, default signal values and how
/// a session is learned. All other shared code is headset-neutral and takes one of these two profiles.
/// </summary>
public sealed class HeadsetProfile
{
    public static readonly HeadsetProfile PicoSpacePro = new()
    {
        Headset = Headset.PicoSpacePro,
        DisplayName = "PICO Space Pro",
        ModuleId = "6f3e2b9a-8c41-4d75-b2e0-91a4d7c3f812",
        AssemblyName = "PicoSpaceProModule",
        PackageName = "VRCFT-PicoSpacePro",
        ConfigFileName = "PicoSpaceProConfig.json",
        SnapshotFileName = "PicoSpaceProSessionSnapshot.json",
        IconFileName = "space-pro-hmd.png",
        CapturePrefix = "psp_calibration",
        DefaultPreset = ConfigPresets.PspDefaultName,
        PersonalPreset = ConfigPresets.PersonalName,
        CreateDefault = ConfigPresets.CreatePspDefault,
        Session = SessionTuning.SpacePro,
        HasLegacySchema = true,
        SourceClockIsNanoseconds = true
    };

    public static readonly HeadsetProfile Pico4Pro = new()
    {
        Headset = Headset.Pico4Pro,
        DisplayName = "PICO 4 Pro",
        ModuleId = "d710bc63-6912-4650-8050-0286fd46d1c8",
        AssemblyName = "Pico4ProModule",
        PackageName = "VRCFT-Pico4Pro",
        ConfigFileName = "Pico4ProConfig.json",
        SnapshotFileName = "Pico4ProSessionSnapshot.json",
        IconFileName = "pico-4-pro-hmd.png",
        CapturePrefix = "p4p_calibration",
        DefaultPreset = ConfigPresets.P4pDefaultName,
        PersonalPreset = ConfigPresets.P4pPersonalName,
        CreateDefault = ConfigPresets.CreateP4pDefault,
        Session = SessionTuning.Pico4Pro,
        AcceptCompactPackets = true
    };

    public static readonly IReadOnlyList<HeadsetProfile> All = [PicoSpacePro, Pico4Pro];

    private HeadsetProfile() { }

    public required Headset Headset { get; init; }
    public required string DisplayName { get; init; }
    public required string ModuleId { get; init; }
    public required string AssemblyName { get; init; }
    public required string PackageName { get; init; }
    public required string ConfigFileName { get; init; }
    public required string SnapshotFileName { get; init; }
    public required string IconFileName { get; init; }
    public required string CapturePrefix { get; init; }
    public required string DefaultPreset { get; init; }
    public required string PersonalPreset { get; init; }
    public required Func<PicoSpaceProConfig> CreateDefault { get; init; }
    public required SessionTuning Session { get; init; }

    /// <summary>Space Pro shipped a v1 schema that has to be migrated. PICO 4 Pro starts at the current one.</summary>
    public bool HasLegacySchema { get; init; }

    /// <summary>Also decode datagrams that carry only the 72 weights, with or without their timestamp.</summary>
    public bool AcceptCompactPackets { get; init; }

    /// <summary>Confirmed on real recordings. Until then, the frame clock checks the unit against arrival times.</summary>
    public bool SourceClockIsNanoseconds { get; init; }

    public string Id => Headset.ToString();
    public string DllFileName => AssemblyName + ".dll";
    public string IconResourceName => $"{AssemblyName}.Assets.{IconFileName}";

    /// <summary>The first-run live config. Everything it leaves out comes from the profile defaults.</summary>
    public string MinimalAutoJson => $$"""
        {
          "SchemaVersion": {{PicoSpaceProConfig.CurrentSchema}},
          "CalibrationMode": "Auto",
          "Preset": "{{DefaultPreset}}"
        }
        """;

    public static HeadsetProfile For(Headset headset) => All.Single(p => p.Headset == headset);
}
