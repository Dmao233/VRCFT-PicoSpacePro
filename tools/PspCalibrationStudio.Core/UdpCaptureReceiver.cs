using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

/// <summary>
/// What arrived on one port during the last five seconds. Every datagram counts once, so the categories add up to
/// <see cref="RawPackets"/>. Holds numbers only, which is what makes it safe to put into a shared report.
/// </summary>
/// <param name="UnknownPackets">Unknown lengths, datagrams meant for the other port, and non-finite shapes.</param>
/// <param name="LastRejectedLength">Bytes of the newest datagram that was neither used nor a heartbeat.</param>
public sealed record PortDiagnosticsSnapshot(
    int Port,
    int RawPackets = 0,
    int ValidPackets = 0,
    int HeartbeatPackets = 0,
    int AllZeroPackets = 0,
    int CompactRejectedPackets = 0,
    int NonFacePackets = 0,
    int UnknownPackets = 0,
    int? LastRejectedLength = null,
    int? LastTrackingType = null,
    int? LastSubType = null)
{
    /// <summary>"trackingType:subType" of the newest header, such as "2:4".</summary>
    public string? LastHeaderTypeSub => LastTrackingType is { } type && LastSubType is { } sub ? $"{type}:{sub}" : null;

    /// <summary>The first matching state, from the most to the least telling one.</summary>
    public string DiagnosisKind =>
        ValidPackets > 0 ? "live"
        : RawPackets == 0 ? "none"
        : HeartbeatPackets == RawPackets ? "heartbeat_only"
        : AllZeroPackets > 0 ? "all_zero"
        : CompactRejectedPackets > 0 ? "compact_needs_p4p"
        : "unknown";
}

public sealed class UdpCaptureReceiver : IDisposable
{
    private const int SioUdpConnReset = -1744830452;

    private readonly Stopwatch _stopwatch;
    private readonly bool _acceptCompact;
    private readonly int _primaryPort;
    private readonly int _legacyPort;
    private readonly PortStatistics _primaryStatistics = new(CalibrationConstants.PrimaryPort);
    private readonly PortStatistics _legacyStatistics = new(CalibrationConstants.LegacyPort);
    private readonly ConcurrentQueue<CalibrationPacketRecord> _packetQueue = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly object _bindLock = new();

    private UdpClient? _client29765;
    private UdpClient? _client29763;
    private bool _disposed;

    /// <param name="primaryPort">Listens here instead of on 29765; 0 picks a free port. The protocol stays the same.</param>
    /// <param name="legacyPort">Listens here instead of on 29763; 0 picks a free port. The protocol stays the same.</param>
    public UdpCaptureReceiver(Stopwatch stopwatch, bool acceptCompact = false, int? primaryPort = null, int? legacyPort = null)
    {
        _acceptCompact = acceptCompact;
        _stopwatch = stopwatch;
        _primaryPort = primaryPort ?? CalibrationConstants.PrimaryPort;
        _legacyPort = legacyPort ?? CalibrationConstants.LegacyPort;
    }

    public bool IsPort29765Bound
    {
        get { lock (_bindLock) return _client29765 is not null; }
    }

    public bool IsPort29763Bound
    {
        get { lock (_bindLock) return _client29763 is not null; }
    }

    /// <summary>The local port in use for the 29765 stream, or null while it is not bound.</summary>
    public int? BoundPrimaryPort
    {
        get { lock (_bindLock) return LocalPort(_client29765); }
    }

    /// <summary>The local port in use for the 29763 stream, or null while it is not bound.</summary>
    public int? BoundLegacyPort
    {
        get { lock (_bindLock) return LocalPort(_client29763); }
    }

    public string LastBindError { get; private set; } = string.Empty;

    /// <summary>Replaced in tests, because only Windows reports a closed peer to a UDP receiver.</summary>
    internal Func<UdpClient, CancellationToken, ValueTask<UdpReceiveResult>> Receive { get; init; } =
        static (client, ct) => client.ReceiveAsync(ct);

    /// <summary>
    /// Counts for 29765 or 29763, also when the receiver listens on a substitute port.
    /// <paramref name="nowSec"/> is a time on the stopwatch given to the constructor.
    /// </summary>
    public PortDiagnosticsSnapshot GetPortDiagnostics(int port, double nowSec) => port switch
    {
        CalibrationConstants.PrimaryPort => _primaryStatistics.Snapshot(nowSec),
        CalibrationConstants.LegacyPort => _legacyStatistics.Snapshot(nowSec),
        _ => throw new ArgumentOutOfRangeException(nameof(port))
    };

    /// <summary>Counts for 29765, then 29763.</summary>
    public IReadOnlyList<PortDiagnosticsSnapshot> GetDiagnostics(double nowSec) =>
        [_primaryStatistics.Snapshot(nowSec), _legacyStatistics.Snapshot(nowSec)];

    public void TryBindMissingPorts()
    {
        lock (_bindLock)
        {
            if (_disposed)
            {
                return;
            }

            if (_client29765 is null)
            {
                _client29765 = TryCreateAndStart(CalibrationConstants.PrimaryPort);
            }

            if (_client29763 is null)
            {
                _client29763 = TryCreateAndStart(CalibrationConstants.LegacyPort);
            }
        }
    }

    public bool TryDequeue(out CalibrationPacketRecord? record) => _packetQueue.TryDequeue(out record);

    private static int? LocalPort(UdpClient? client) => (client?.Client.LocalEndPoint as IPEndPoint)?.Port;

    private UdpClient? TryCreateAndStart(int port)
    {
        var client = new UdpClient();
        try
        {
            client.ExclusiveAddressUse = true;
            client.Client.Bind(new IPEndPoint(IPAddress.Loopback, port == CalibrationConstants.PrimaryPort ? _primaryPort : _legacyPort));
            IgnoreClosedPeers(client.Client);
            _ = ReceiveLoopAsync(client, port, _cts.Token);
            if (port == CalibrationConstants.PrimaryPort)
            {
                LastBindError = string.Empty;
            }

            return client;
        }
        catch (SocketException ex)
        {
            client.Dispose();
            if (port == CalibrationConstants.PrimaryPort)
            {
                LastBindError = ex.Message;
            }

            return null;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Windows fails the next receive with error 10054 after a heartbeat reply reached a port that is already closed.
    /// </summary>
    private static void IgnoreClosedPeers(Socket socket)
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            socket.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
        }
        catch (Exception ex) when (ex is SocketException or PlatformNotSupportedException or NotSupportedException)
        {
            // The receive loop also ignores the error itself.
        }
    }

    private async Task ReceiveLoopAsync(UdpClient client, int port, CancellationToken ct)
    {
        var statistics = port == CalibrationConstants.PrimaryPort ? _primaryStatistics : _legacyStatistics;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                UdpReceiveResult result;
                try
                {
                    result = await Receive(client, ct).ConfigureAwait(false);
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.ConnectionReset)
                {
                    // Says that an earlier reply was not delivered. The socket itself is fine.
                    continue;
                }

                byte[] buffer = result.Buffer;
                double nowSec = _stopwatch.Elapsed.TotalSeconds;
                bool decoded = CalibrationProtocolDecoder.TryDecodeDatagramDetailed(port, buffer, nowSec,
                    CalibrationProtocolDecoder.SanitizeSender(result.RemoteEndPoint), _acceptCompact,
                    out CalibrationPacketRecord? rec, out DatagramRejectReason reason, out int? trackingType, out int? subType);
                statistics.Add(nowSec, reason, buffer.Length, trackingType, subType);

                if (reason == DatagramRejectReason.Heartbeat)
                {
                    try
                    {
                        await client.SendAsync(CalibrationProtocolDecoder.PoloBytes, result.RemoteEndPoint, ct)
                            .ConfigureAwait(false);
                    }
                    catch
                    {
                        // Ignore transient heartbeat send errors
                    }

                    continue;
                }

                if (decoded && rec is not null && _packetQueue.Count < 1024) _packetQueue.Enqueue(rec);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch (ObjectDisposedException)
        {
            // Normal shutdown
        }
        catch (SocketException)
        {
            // Mark port unbound so the 1s rebind timer can recover cleanly
            lock (_bindLock)
            {
                if (port == CalibrationConstants.PrimaryPort && ReferenceEquals(_client29765, client))
                {
                    _client29765 = null;
                }
                else if (port == CalibrationConstants.LegacyPort && ReferenceEquals(_client29763, client))
                {
                    _client29763 = null;
                }
            }

            client.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_bindLock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _cts.Cancel();

            try { _client29765?.Close(); } catch { }
            try { _client29765?.Dispose(); } catch { }
            try { _client29763?.Close(); } catch { }
            try { _client29763?.Dispose(); } catch { }

            _client29765 = null;
            _client29763 = null;
            _cts.Dispose();
        }
    }

    /// <summary>Counts in slots of 0.1 s, so memory stays the same however fast datagrams arrive.</summary>
    private sealed class PortStatistics(int port)
    {
        private const int SlotsPerSecond = 10;
        private const int Slots = 5 * SlotsPerSecond;
        private const long Never = long.MinValue;
        private static readonly int Reasons = Enum.GetValues<DatagramRejectReason>().Length;

        private readonly object _lock = new();
        private readonly long[] _slotTimes = Enumerable.Repeat(Never, Slots).ToArray();
        private readonly int[,] _counts = new int[Slots, Reasons];
        private (long Time, int Length) _rejected = (Never, 0);
        private (long Time, int? Type, int? Sub) _header = (Never, null, null);

        private static long SlotTime(double seconds) => (long)Math.Floor(seconds * SlotsPerSecond);

        public void Add(double seconds, DatagramRejectReason reason, int length, int? trackingType, int? subType)
        {
            long time = SlotTime(seconds);
            int slot = (int)(time % Slots);
            lock (_lock)
            {
                if (_slotTimes[slot] != time)
                {
                    _slotTimes[slot] = time;
                    for (int i = 0; i < Reasons; i++) _counts[slot, i] = 0;
                }

                _counts[slot, (int)reason]++;
                if (reason is not (DatagramRejectReason.None or DatagramRejectReason.Heartbeat)) _rejected = (time, length);
                if (trackingType is not null) _header = (time, trackingType, subType);
            }
        }

        public PortDiagnosticsSnapshot Snapshot(double nowSec)
        {
            // Slots newer than nowSec also count: they arrived after the caller read the clock.
            long expired = SlotTime(nowSec) - Slots;
            Span<int> sum = stackalloc int[Reasons];
            sum.Clear();
            lock (_lock)
            {
                for (int slot = 0; slot < Slots; slot++)
                {
                    if (_slotTimes[slot] <= expired) continue;
                    for (int i = 0; i < Reasons; i++) sum[i] += _counts[slot, i];
                }

                int raw = 0;
                foreach (int count in sum) raw += count;
                bool header = _header.Time > expired;
                return new PortDiagnosticsSnapshot(port, raw,
                    ValidPackets: sum[(int)DatagramRejectReason.None],
                    HeartbeatPackets: sum[(int)DatagramRejectReason.Heartbeat],
                    AllZeroPackets: sum[(int)DatagramRejectReason.AllZeroShapes],
                    CompactRejectedPackets: sum[(int)DatagramRejectReason.CompactRequiresP4p],
                    NonFacePackets: sum[(int)DatagramRejectReason.NonFaceTrackingType],
                    UnknownPackets: sum[(int)DatagramRejectReason.InvalidLength] + sum[(int)DatagramRejectReason.WrongPort]
                        + sum[(int)DatagramRejectReason.NonFiniteShapes],
                    LastRejectedLength: _rejected.Time > expired ? _rejected.Length : null,
                    LastTrackingType: header ? _header.Type : null,
                    LastSubType: header ? _header.Sub : null);
            }
        }
    }
}
