using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;

namespace VRCFT.PicoSpacePro.CalibrationStudio;

internal sealed class UdpTelemetryListener : IDisposable
{
    private readonly Stopwatch _stopwatch;
    private readonly ConcurrentQueue<CalibrationPacketRecord> _packetQueue = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly object _bindLock = new();

    private UdpClient? _client29765;
    private UdpClient? _client29763;
    private bool _disposed;

    public UdpTelemetryListener(Stopwatch stopwatch)
    {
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
        try
        {
            var client = new UdpClient();
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            client.Client.Bind(new IPEndPoint(IPAddress.Any, port));
            _ = Task.Run(() => ReceiveLoopAsync(client, port, _cts.Token));
            if (port == CalibrationConstants.PrimaryPort)
            {
                LastBindError = string.Empty;
            }

            return client;
        }
        catch (SocketException ex)
        {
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
                if (CalibrationProtocolDecoder.TryDecodeDatagram(port, buffer, nowSec, senderTag, out CalibrationPacketRecord? rec) &&
                    rec is not null)
                {
                    _packetQueue.Enqueue(rec);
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
