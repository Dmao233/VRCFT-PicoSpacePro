using System.Diagnostics;

namespace VRCFT.PicoSpacePro.Transport;

public enum DetectedPicoRuntime
{
    None = 0,
    PicoConnectTmp = 1,
    PicoConnect = 2
}

/// <summary>
/// Detects running PICO Connect TMP (Space Pro) or standard PICO Connect processes on Windows.
/// Gracefully returns None on non-Windows platforms.
/// </summary>
public static class PicoProcessDetector
{
    private static readonly string[] SpaceProProcessNames =
    [
        "PICO Connect TMP",
        "PICOConnectTMP"
    ];

    private static readonly string[] StandardProcessNames =
    [
        "PICO Connect",
        "PICOConnect",
        "Streaming Assistant"
    ];

    public static DetectedPicoRuntime Detect()
    {
        if (!OperatingSystem.IsWindows())
        {
            return DetectedPicoRuntime.None;
        }

        if (HasAnyProcess(SpaceProProcessNames))
        {
            return DetectedPicoRuntime.PicoConnectTmp;
        }

        if (HasAnyProcess(StandardProcessNames))
        {
            return DetectedPicoRuntime.PicoConnect;
        }

        return DetectedPicoRuntime.None;
    }

    public static string ResolveModuleDisplayName(string? configuredDisplayName, DetectedPicoRuntime runtime)
    {
        if (!string.IsNullOrWhiteSpace(configuredDisplayName))
        {
            return configuredDisplayName.Trim();
        }

        return runtime switch
        {
            DetectedPicoRuntime.PicoConnectTmp => "PICO Space Pro",
            DetectedPicoRuntime.PicoConnect => "PICO Space Pro (PICO Connect)",
            _ => "PICO Space Pro"
        };
    }

    private static bool HasAnyProcess(string[] names)
    {
        foreach (string name in names)
        {
            Process[]? procs = null;
            try
            {
                procs = Process.GetProcessesByName(name);
                if (procs.Length > 0)
                {
                    return true;
                }
            }
            catch
            {
                // Ignore restricted process inspection errors.
            }
            finally
            {
                if (procs != null)
                {
                    foreach (Process p in procs)
                    {
                        p.Dispose();
                    }
                }
            }
        }

        return false;
    }
}
