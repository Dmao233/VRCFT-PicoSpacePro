using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace VRCFT.PicoSpacePro.Transport;

public readonly record struct ExternalTongueSnapshot(
    bool HasData,
    long TimestampUs,
    long ReceivedStopwatchTicks,
    float Confidence,
    float TongueOut,
    float TongueLeft,
    float TongueRight,
    float TongueUp,
    float TongueDown,
    float TongueRoll,
    bool HasExtendedShapes,
    float TongueBendDown,
    float TongueCurlUp,
    float TongueSquish,
    float TongueFlat,
    float TongueTwistRight,
    float TongueTwistLeft);

/// <summary>
/// Opt-in loopback UDP receiver for external directional tongue tracking extensions.
/// Disabled by default; binds strictly to 127.0.0.1 (default port 45682).
/// Supports TJR1 (64-byte) and TJR2 (80-byte) little-endian packets.
/// </summary>
public sealed class ExternalTongueReceiver : IDisposable
{
    public const int DefaultPort = 45682;
    public const int Tjr1Length = 64;
    public const int Tjr2Length = 80;

    private static readonly byte[] MagicTjr1 = "TJR1"u8.ToArray();
    private static readonly byte[] MagicTjr2 = "TJR2"u8.ToArray();

    private readonly int _port;
    private readonly int _timeoutMs;
    private readonly ILogger? _logger;
    private UdpClient? _client;
    private CancellationTokenSource? _cts;
    private Task? _task;

    private readonly object _snapshotLock = new();
    private ExternalTongueSnapshot _latest;
    private int _disposed;

    public ExternalTongueReceiver(int port = DefaultPort, int timeoutMs = 500, ILogger? logger = null)
    {
        _port = port;
        _timeoutMs = Math.Max(50, timeoutMs);
        _logger = logger;
    }

    public int BoundPort { get; private set; }

    public bool Start()
    {
        if (_cts != null)
        {
            return true;
        }

        try
        {
            _cts = new CancellationTokenSource();
            _client = new UdpClient(new IPEndPoint(IPAddress.Loopback, _port));
            BoundPort = ((IPEndPoint)_client.Client.LocalEndPoint!).Port;
            _task = Task.Run(() => ReceiveLoopAsync(_client, _cts.Token));
            _logger?.LogInformation("External tongue loopback listener started on 127.0.0.1:{Port}", BoundPort);
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to start external tongue listener on 127.0.0.1:{Port}", _port);
            Stop();
            return false;
        }
    }

    public bool TryGetFreshSnapshot(out ExternalTongueSnapshot snapshot)
    {
        lock (_snapshotLock)
        {
            snapshot = _latest;
        }

        if (!snapshot.HasData)
        {
            return false;
        }

        double ageMs = (Stopwatch.GetTimestamp() - snapshot.ReceivedStopwatchTicks) * 1000.0 / Stopwatch.Frequency;
        return ageMs <= _timeoutMs;
    }

    public static bool TryDecodePacket(ReadOnlySpan<byte> payload, out ExternalTongueSnapshot snapshot)
    {
        if (payload.Length == Tjr1Length && payload.Slice(0, 4).SequenceEqual(MagicTjr1))
        {
            snapshot = new ExternalTongueSnapshot(
                HasData: true,
                TimestampUs: BinaryPrimitives.ReadInt64LittleEndian(payload.Slice(8, 8)),
                ReceivedStopwatchTicks: Stopwatch.GetTimestamp(),
                Confidence: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(16, 4))),
                TongueOut: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(20, 4))),
                TongueLeft: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(24, 4))),
                TongueRight: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(28, 4))),
                TongueUp: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(32, 4))),
                TongueDown: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(36, 4))),
                TongueRoll: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(40, 4))),
                HasExtendedShapes: false,
                TongueBendDown: 0f,
                TongueCurlUp: 0f,
                TongueSquish: 0f,
                TongueFlat: 0f,
                TongueTwistRight: 0f,
                TongueTwistLeft: 0f);
            return true;
        }

        if (payload.Length == Tjr2Length && payload.Slice(0, 4).SequenceEqual(MagicTjr2))
        {
            snapshot = new ExternalTongueSnapshot(
                HasData: true,
                TimestampUs: BinaryPrimitives.ReadInt64LittleEndian(payload.Slice(8, 8)),
                ReceivedStopwatchTicks: Stopwatch.GetTimestamp(),
                Confidence: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(16, 4))),
                TongueOut: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(20, 4))),
                TongueLeft: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(24, 4))),
                TongueRight: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(28, 4))),
                TongueUp: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(32, 4))),
                TongueDown: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(36, 4))),
                TongueRoll: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(40, 4))),
                HasExtendedShapes: true,
                TongueBendDown: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(44, 4))),
                TongueCurlUp: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(48, 4))),
                TongueSquish: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(52, 4))),
                TongueFlat: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(56, 4))),
                TongueTwistRight: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(60, 4))),
                TongueTwistLeft: Clamp01(BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(64, 4))));
            return true;
        }

        snapshot = default;
        return false;
    }

    public void Stop()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _cts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }

        UdpClient? client = Interlocked.Exchange(ref _client, null);
        if (client != null)
        {
            try { client.Close(); } catch { }
            try { client.Dispose(); } catch { }
        }

        if (_task != null)
        {
            try { _task.Wait(TimeSpan.FromMilliseconds(300)); } catch { }
            _task = null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Stop();
        }
    }

    private async Task ReceiveLoopAsync(UdpClient client, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await client.ReceiveAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException ex) when (ex.SocketErrorCode == SocketError.Interrupted || ex.SocketErrorCode == SocketError.OperationAborted)
            {
                break;
            }
            catch
            {
                continue;
            }

            if (!IPAddress.IsLoopback(result.RemoteEndPoint.Address))
            {
                continue;
            }

            if (TryDecodePacket(result.Buffer, out ExternalTongueSnapshot snapshot))
            {
                lock (_snapshotLock)
                {
                    _latest = snapshot;
                }
            }
        }
    }

    private static float Clamp01(float value)
    {
        if (!float.IsFinite(value))
        {
            return 0f;
        }

        return Math.Clamp(value, 0f, 1f);
    }
}
