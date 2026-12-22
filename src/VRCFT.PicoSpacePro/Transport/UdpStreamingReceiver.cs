using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using VRCFT.PicoSpacePro.Protocol;

namespace VRCFT.PicoSpacePro.Transport;

public enum StreamConnectionState
{
    Stopped = 0,
    Searching = 1,
    Receiving = 2,
    MissingFrames = 3
}

public sealed record UdpReceiverOptions
{
    public int Header16Port { get; init; } = 29765;
    public int BodyOnlyPort { get; init; } = 29763;
    public bool EnableHeader16 { get; init; } = true;
    public bool EnableBodyOnly { get; init; } = true;
    public bool LocalOnly { get; init; } = true;
    public int StaleTimeoutMs { get; init; } = 1500;
    public bool DeduplicateTimestamps { get; init; } = true;
}

/// <summary>
/// Non-blocking UDP receiver for PICO Connect StreamingHeader16 (29765) and StreamingBodyOnly (29763).
/// Delivers latest snapshots lock-free to the VRCFT Update() loop and replies to MARCO\0 heartbeats with POLO.
/// </summary>
public sealed class UdpStreamingReceiver : IDisposable
{
    private static readonly byte[] MarcoPayload = "MARCO\0"u8.ToArray();
    private static readonly byte[] MarcoShortPayload = "MARCO"u8.ToArray();
    private static readonly byte[] PoloPayload = Encoding.ASCII.GetBytes("POLO");

    private readonly UdpReceiverOptions _options;
    private readonly ILogger? _logger;
    private readonly List<UdpClient> _clients = [];
    private readonly List<Task> _tasks = [];
    private CancellationTokenSource? _cts;

    private PicoTrackingFrame? _latestFrame;
    private readonly object _acceptLock = new();
    private long _lastAcceptedSourceTimestamp;
    private int _lastSource;
    private WireProtocolKind _lastProtocol;
    private long _lastReceivedStopwatchTicks;
    private long _receivedFrames;
    private long _droppedDuplicateFrames;
    private long _rejectedNonLocalPackets;
    private long _heartbeatReplies;
    private int _disposed;

    public UdpStreamingReceiver(UdpReceiverOptions? options = null, ILogger? logger = null)
    {
        _options = options ?? new UdpReceiverOptions();
        _logger = logger;
    }

    public int BoundHeader16Port { get; private set; }
    public int BoundBodyOnlyPort { get; private set; }

    public long ReceivedFrames => Volatile.Read(ref _receivedFrames);
    public long DroppedDuplicateFrames => Volatile.Read(ref _droppedDuplicateFrames);
    public long RejectedNonLocalPackets => Volatile.Read(ref _rejectedNonLocalPackets);
    public long HeartbeatReplies => Volatile.Read(ref _heartbeatReplies);

    public StreamConnectionState GetConnectionState()
    {
        if (_cts == null || _cts.IsCancellationRequested)
        {
            return StreamConnectionState.Stopped;
        }

        long lastTicks = Volatile.Read(ref _lastReceivedStopwatchTicks);
        if (lastTicks == 0)
        {
            return StreamConnectionState.Searching;
        }

        double elapsedMs = (Stopwatch.GetTimestamp() - lastTicks) * 1000.0 / Stopwatch.Frequency;
        return elapsedMs > Math.Max(100, _options.StaleTimeoutMs)
            ? StreamConnectionState.MissingFrames
            : StreamConnectionState.Receiving;
    }

    public bool Start()
    {
        if (_cts != null)
        {
            return true;
        }

        _cts = new CancellationTokenSource();
        IPAddress bindAddr = _options.LocalOnly ? IPAddress.Loopback : IPAddress.Any;
        bool anyStarted = false;

        if (_options.EnableHeader16)
        {
            if (TryStartListener(bindAddr, _options.Header16Port, WireProtocolKind.StreamingHeader16, out int boundPort))
            {
                BoundHeader16Port = boundPort;
                anyStarted = true;
            }
        }

        if (_options.EnableBodyOnly)
        {
            if (TryStartListener(bindAddr, _options.BodyOnlyPort, WireProtocolKind.StreamingBodyOnly, out int boundPort))
            {
                BoundBodyOnlyPort = boundPort;
                anyStarted = true;
            }
        }

        if (!anyStarted)
        {
            Stop();
            return false;
        }

        return true;
    }

    public bool TryGetLatestFrame(out PicoTrackingFrame? frame)
    {
        frame = Volatile.Read(ref _latestFrame);
        return frame != null;
    }

    public bool TryTakeLatestFrame(out PicoTrackingFrame? frame)
    {
        frame = Interlocked.Exchange(ref _latestFrame, null);
        return frame != null;
    }

    public void Stop()
    {
        CancellationTokenSource? cts = Interlocked.Exchange(ref _cts, null);
        if (cts != null)
        {
            try { cts.Cancel(); } catch { }
            cts.Dispose();
        }

        foreach (UdpClient client in _clients)
        {
            try { client.Close(); } catch { }
            try { client.Dispose(); } catch { }
        }

        _clients.Clear();

        if (_tasks.Count > 0)
        {
            try
            {
                Task.WaitAll(_tasks.ToArray(), TimeSpan.FromMilliseconds(500));
            }
            catch
            {
                // Ignore cancellation/timeout during teardown.
            }

            _tasks.Clear();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            Stop();
        }
    }

    private bool TryStartListener(IPAddress bindAddr, int port, WireProtocolKind protocol, out int boundPort)
    {
        boundPort = 0;
        try
        {
            var client = new UdpClient();
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            client.Client.Bind(new IPEndPoint(bindAddr, port));
            boundPort = ((IPEndPoint)client.Client.LocalEndPoint!).Port;
            _clients.Add(client);
            _tasks.Add(Task.Run(() => ReceiveLoopAsync(client, protocol, _cts!.Token)));
            _logger?.LogInformation("Listening for PICO {Protocol} on {Address}:{Port}", protocol, bindAddr, boundPort);
            return true;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to bind UDP listener for {Protocol} on {Address}:{Port}", protocol, bindAddr, port);
            return false;
        }
    }

    private async Task ReceiveLoopAsync(UdpClient client, WireProtocolKind protocol, CancellationToken ct)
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
            catch (Exception ex)
            {
                _logger?.LogDebug(ex, "UDP receive error on {Protocol} listener", protocol);
                continue;
            }

            if (_options.LocalOnly && !IPAddress.IsLoopback(result.RemoteEndPoint.Address))
            {
                Interlocked.Increment(ref _rejectedNonLocalPackets);
                continue;
            }

            ReadOnlySpan<byte> buffer = result.Buffer;
            if (IsMarcoHeartbeat(buffer))
            {
                try
                {
                    await client.SendAsync(PoloPayload, PoloPayload.Length, result.RemoteEndPoint).ConfigureAwait(false);
                    Interlocked.Increment(ref _heartbeatReplies);
                }
                catch
                {
                    // Ignore transient send failure on heartbeat reply.
                }

                continue;
            }

            bool decoded = protocol switch
            {
                WireProtocolKind.StreamingHeader16 => StreamingHeader16Decoder.TryDecode(buffer, out PicoTrackingFrame? f) && TryAcceptFrame(f!, result.RemoteEndPoint),
                WireProtocolKind.StreamingBodyOnly => StreamingBodyOnlyDecoder.TryDecode(buffer, out PicoTrackingFrame? f) && TryAcceptFrame(f!, result.RemoteEndPoint),
                _ => false
            };

            if (decoded)
            {
                Interlocked.Increment(ref _receivedFrames);
            }
        }
    }

    private bool TryAcceptFrame(PicoTrackingFrame frame, IPEndPoint sender)
    {
        if (!frame.HasValidShapes || frame.FaceTimestamp <= 0) return false;
        frame.SourceId = sender.GetHashCode();
        lock (_acceptLock)
        {
            if (_options.DeduplicateTimestamps && _lastSource == frame.SourceId && _lastProtocol == frame.Protocol
                && frame.FaceTimestamp <= _lastAcceptedSourceTimestamp && !frame.IsClockResetFrom(_lastAcceptedSourceTimestamp))
            {
                Interlocked.Increment(ref _droppedDuplicateFrames);
                return false;
            }
            _lastSource = frame.SourceId;
            _lastProtocol = frame.Protocol;
            _lastAcceptedSourceTimestamp = frame.FaceTimestamp;
            Volatile.Write(ref _lastReceivedStopwatchTicks, frame.ReceivedStopwatchTicks);
            Volatile.Write(ref _latestFrame, frame);
            return true;
        }
    }

    private static bool IsMarcoHeartbeat(ReadOnlySpan<byte> payload)
    {
        return payload.SequenceEqual(MarcoPayload) || payload.SequenceEqual(MarcoShortPayload);
    }
}
