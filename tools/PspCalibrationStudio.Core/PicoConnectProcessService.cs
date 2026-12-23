using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using VRCFT.PicoSpacePro.Configuration;

[assembly: InternalsVisibleTo("VRCFT.PicoSpacePro.Tests")]

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

/// <param name="EarliestStartUtc">When the oldest process started, or null if Windows does not say for all of them.</param>
public sealed record PicoConnectProcessState(bool Running, DateTime? EarliestStartUtc, int ProcessCount)
{
    public static PicoConnectProcessState NotRunning { get; } = new(false, null, 0);
}

/// <summary>Access to the processes of one PICO Connect client: the standard build, or the TMP build for Space Pro.</summary>
public interface IPicoConnectProcessAdapter
{
    PicoConnectProcessState Inspect(bool tmp);

    /// <summary>Closes the client. Returns even if it stays open, so check with <see cref="Inspect"/>.</summary>
    Task StopAsync(bool tmp, CancellationToken ct = default);
}

/// <summary>PICO Connect as one headset sees it.</summary>
public sealed class PicoConnectProcessService(HeadsetProfile? headset = null, IPicoConnectProcessAdapter? adapter = null)
{
    internal static IPicoConnectProcessAdapter Default { get; } = new SystemPicoConnectProcesses();
    private readonly IPicoConnectProcessAdapter _adapter = adapter ?? Default;

    /// <summary>The clients that matter to a headset, as values of "tmp". PICO 4 Pro has no TMP build.</summary>
    internal static bool[] Clients(HeadsetProfile? headset) => headset == HeadsetProfile.Pico4Pro ? [false] : [false, true];

    public PicoConnectProcessState InspectRunning()
    {
        var running = Clients(headset).Select(_adapter.Inspect).Where(s => s.Running).ToArray();
        if (running.Length == 0) return PicoConnectProcessState.NotRunning;
        return new(true, running.Any(s => s.EarliestStartUtc == null) ? null : running.Min(s => s.EarliestStartUtc),
            running.Sum(s => s.ProcessCount));
    }

    /// <summary>Closes every running client of this headset. Returns false if one is still open afterwards.</summary>
    public async Task<bool> StopAsync(CancellationToken ct = default)
    {
        foreach (bool tmp in Clients(headset))
            if (_adapter.Inspect(tmp).Running) await _adapter.StopAsync(tmp, ct).ConfigureAwait(false);
        return !InspectRunning().Running;
    }
}

internal sealed class SystemPicoConnectProcesses(string[]? standardNames = null, string[]? tmpNames = null) : IPicoConnectProcessAdapter
{
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan KillTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    // Names match exactly, so the standard build never includes the TMP one.
    private readonly string[] _standard = standardNames ?? ["PICO Connect", "PICOConnect"];
    private readonly string[] _tmp = tmpNames ?? ["PICO Connect TMP", "PICOConnectTMP"];

    public PicoConnectProcessState Inspect(bool tmp)
    {
        int count = 0;
        bool known = true;
        DateTime? earliest = null;
        ForEach(tmp, process =>
        {
            count++;
            if (Try(() => process.StartTime.ToUniversalTime(), out DateTime start))
                earliest = earliest < start ? earliest : start;
            else
                known = false;
        });
        return count == 0 ? PicoConnectProcessState.NotRunning : new(true, known ? earliest : null, count);
    }

    public async Task StopAsync(bool tmp, CancellationToken ct = default)
    {
        bool asked = false;
        ForEach(tmp, process => asked |= Try(process.CloseMainWindow, out bool sent) && sent);
        if (asked && await ClosedAsync(tmp, CloseTimeout, ct).ConfigureAwait(false)) return;

        // Closing the window may only hide it in the tray. Child processes with other names, such as SteamVR, stay.
        ForEach(tmp, process => Try(() => { process.Kill(); return true; }, out _));
        await ClosedAsync(tmp, KillTimeout, ct).ConfigureAwait(false);
    }

    private async Task<bool> ClosedAsync(bool tmp, TimeSpan timeout, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        while (Inspect(tmp).Running)
        {
            if (clock.Elapsed >= timeout) return false;
            await Task.Delay(Poll, ct).ConfigureAwait(false);
        }
        return true;
    }

    private void ForEach(bool tmp, Action<Process> visit)
    {
        foreach (string name in tmp ? _tmp : _standard)
        {
            if (!Try(() => Process.GetProcessesByName(name), out var processes)) continue;
            foreach (var process in processes!)
                using (process) visit(process);
        }
    }

    /// <summary>A process can end at any moment, and one started as administrator refuses access.</summary>
    private static bool Try<T>(Func<T> read, out T? value)
    {
        try
        {
            value = read();
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            value = default;
            return false;
        }
    }
}
