using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed class UdpCaptureReceiver : IDisposable
{
    private readonly Stopwatch _stopwatch;
    private readonly bool _acceptCompact;
    private readonly ConcurrentQueue<CalibrationPacketRecord> _packetQueue = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly object _bindLock = new();

    private UdpClient? _client29765;
    private UdpClient? _client29763;
    private bool _disposed;

    public UdpCaptureReceiver(Stopwatch stopwatch, bool acceptCompact = false)
    {
        _acceptCompact = acceptCompact;
        _stopwatch = stopwatch;
    }

    public bool IsPort29765Bound
    {
        get { lock (_bindLock) return _client29765 is not null; }
    }

    public bool IsPort29763Bound
    {
        get { lock (_bindLock) return _client29763 is not null; }
    }

    public string LastBindError { get; private set; } = string.Empty;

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

    private UdpClient? TryCreateAndStart(int port)
    {
        var client = new UdpClient();
        try
        {
            client.ExclusiveAddressUse = true;
            client.Client.Bind(new IPEndPoint(IPAddress.Loopback, port));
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

    private async Task ReceiveLoopAsync(UdpClient client, int port, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                UdpReceiveResult result = await client.ReceiveAsync(ct).ConfigureAwait(false);
                byte[] buffer = result.Buffer;

                if (CalibrationProtocolDecoder.IsMarcoHeartbeat(buffer))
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

                double nowSec = _stopwatch.Elapsed.TotalSeconds;
                string senderTag = CalibrationProtocolDecoder.SanitizeSender(result.RemoteEndPoint);
                if (CalibrationProtocolDecoder.TryDecodeDatagram(port, buffer, nowSec, senderTag, out CalibrationPacketRecord? rec, _acceptCompact) &&
                    rec is not null)
                {
                    if (_packetQueue.Count < 1024) _packetQueue.Enqueue(rec);
                }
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
            client.Dispose();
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
}
