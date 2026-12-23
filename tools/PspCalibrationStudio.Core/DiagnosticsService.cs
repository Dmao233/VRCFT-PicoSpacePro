using System.Text;
using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record HealthSnapshot(HostInfo Host, bool Msix, InstalledModule? Module, bool InvalidModule,
    bool CanRollback, IReadOnlyList<ConnectStatus> Connect, string Config, bool CanRestore, bool Running,
    Headset Headset, bool OtherModule, Headset? RollbackHeadset, bool ConnectRunning = false)
{
    /// <summary>Two modules on UDP 29765 split the stream between them.</summary>
    public bool Conflict => OtherModule && (Module != null || InvalidModule);
}

/// <summary>Reads the state of this PC. Nothing here writes a file or changes a setting.</summary>
public sealed class DiagnosticsService
{
    public static HealthSnapshot Inspect(DataLocation location, HostInfo host, string roaming, HeadsetProfile? headset = null,
        IPicoConnectProcessAdapter? connectProcesses = null)
    {
        headset ??= HeadsetProfile.PicoSpacePro;
        var installer = new ModuleInstallerService(location.Root, headset);
        var config = new LiveConfigService(location.Root, headset);
        InstalledModule? module = null;
        bool invalidModule = false;
        try { module = installer.Installed(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { invalidModule = true; }
        string state;
        try
        {
            _ = config.Read();
            state = File.Exists(config.ConfigPath) ? "ready" : "missing";
            if (File.Exists(Path.Combine(location.Root, "CustomLibs", headset.ModuleId, headset.ConfigFileName))) state = "shadowed";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { state = "invalid"; }
        return new(host, location.Msix, module, invalidModule, installer.CanRollback,
            ModuleInstallerService.InspectConnect(roaming, headset: headset, processAdapter: connectProcesses), state, config.CanRestore,
            VrcftHostDetector.IsRunning(), headset.Headset, installer.Others.Any(), installer.RollbackHeadset,
            // Also known when there is no settings file to list.
            new PicoConnectProcessService(headset, connectProcesses).InspectRunning().Running);
    }

    public static string Report(HealthSnapshot status, PortState[] ports, IReadOnlyList<PortDiagnosticsSnapshot>? diagnostics = null)
    {
        // Only normalized versions, numeric readings and fixed status codes cross the clipboard boundary.
        var report = new StringBuilder($"{HeadsetProfile.For(status.Headset).DisplayName} · Studio {CalibrationConstants.StudioVersion}\n");
        report.AppendLine($"VRCFT {status.Host.Version ?? "?"} {status.Host.Tfm ?? "?"} MSIX={status.Msix} running={status.Running}");
        report.AppendLine($"Module {status.Module?.Version ?? "?"} {status.Module?.Tfm ?? "?"} invalid={status.InvalidModule} otherHeadsetModule={status.OtherModule}");
        report.AppendLine($"{HeadsetProfile.For(status.Headset).ConfigFileName} {status.Config}");
        report.AppendLine($"PICO Connect running={status.ConnectRunning} needsRestart={status.Connect.Any(c => c.NeedsRestart)}");
        if (status.Connect.Count == 0) report.AppendLine("PICO Connect ?");
        foreach (var c in status.Connect)
            report.AppendLine($"PICO Connect TMP={c.Tmp} mode={c.Mode} protocol={c.Protocol} invalid={c.Invalid} " +
                $"running={c.Running} needsRestart={c.NeedsRestart} reverted={c.Reverted?.ToString() ?? "?"}");
        foreach (var p in ports) report.AppendLine($"UDP {p.Port} bound={p.Bound} {p.Hz} Hz {p.Format ?? "?"}");
        foreach (var d in diagnostics ?? [])
            report.AppendLine($"UDP {d.Port} raw={d.RawPackets} valid={d.ValidPackets} hb={d.HeartbeatPackets} zero={d.AllZeroPackets} " +
                $"compact={d.CompactRejectedPackets} other={d.NonFacePackets + d.UnknownPackets} " +
                $"lastLen={d.LastRejectedLength?.ToString() ?? "?"} typeSub={d.LastHeaderTypeSub ?? "?"} state={d.DiagnosisKind}");
        return report.ToString();
    }
}
