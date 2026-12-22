using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace VRCFT.PicoSpacePro.Sdk;

/// <summary>
/// Disables Windows 11 background timer-resolution throttling
/// (PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION) while tracking is active
/// so VRCFaceTracking's Update() cadence stays smooth when VRChat is in focus.
/// No-op on non-Windows platforms.
/// </summary>
public sealed class WindowsTimerResolutionGuard : IDisposable
{
    private const int ProcessPowerThrottling = 4;
    private const uint ProcessPowerThrottlingCurrentVersion = 1;
    private const uint ProcessPowerThrottlingIgnoreTimerResolution = 0x4;

    private bool _applied;
    private bool _disposed;

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessPowerThrottlingState
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    public bool TryEnable()
    {
        if (!OperatingSystem.IsWindows() || _applied)
        {
            return false;
        }

        if (SetIgnoreTimerResolution(ignore: false))
        {
            _applied = true;
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_applied && OperatingSystem.IsWindows())
        {
            // Restore default OS policy (clear ControlMask/StateMask).
            SetIgnoreTimerResolution(ignore: null);
            _applied = false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool SetIgnoreTimerResolution(bool? ignore)
    {
        try
        {
            var state = new ProcessPowerThrottlingState
            {
                Version = ProcessPowerThrottlingCurrentVersion,
                ControlMask = ignore.HasValue ? ProcessPowerThrottlingIgnoreTimerResolution : 0u,
                StateMask = ignore == true ? ProcessPowerThrottlingIgnoreTimerResolution : 0u
            };

            return SetProcessInformation(
                GetCurrentProcess(),
                ProcessPowerThrottling,
                ref state,
                Marshal.SizeOf<ProcessPowerThrottlingState>());
        }
        catch
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessInformation(
        IntPtr hProcess,
        int processInformationClass,
        ref ProcessPowerThrottlingState processInformation,
        int processInformationSize);
}
