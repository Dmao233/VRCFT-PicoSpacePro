extern alias StudioModels;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using StudioModels::VRCFT.PicoSpacePro.Configuration;
using Xunit;
using static VRCFT.PicoSpacePro.CalibrationStudio.Core.DatagramRejectReason;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class DiagnosticsAndConnectTests : IDisposable
{
    private const int Primary = CalibrationConstants.PrimaryPort;
    private const int Legacy = CalibrationConstants.LegacyPort;
    private static readonly HeadsetProfile Psp = HeadsetProfile.PicoSpacePro;
    private static readonly HeadsetProfile P4p = HeadsetProfile.Pico4Pro;
    private readonly string _root = Directory.CreateTempSubdirectory("diagnostics-test-").FullName;
    public void Dispose() => Directory.Delete(_root, recursive: true);

    // ---- Datagrams ----

    private static byte[] Body(int length, float value)
    {
        var bytes = new byte[length];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, 17_000_000_000L);
        for (int i = 0; i < 52; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(8 + i * 4), value);
        return bytes;
    }

    private static byte[] Header(byte type, byte sub, int body, float value)
    {
        byte[] bytes = [0, 51, type, sub, 0, 1, 1, 0, .. new byte[8], .. Body(body, value)];
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8), 17_000_000_000L);
        return bytes;
    }

    private sealed record Case(string Name, int Port, byte[] Data, DatagramRejectReason SpacePro, DatagramRejectReason Pico4Pro, string? TypeSub);

    /// <summary>Everything seen or reported so far, and what each headset profile makes of it.</summary>
    private static readonly Case[] Cases =
    [
        new("full 912", Primary, Header(2, 1, 896, 0.2f), None, None, "2:1"),
        new("full 912, sub type 4", Primary, Header(2, 4, 896, 0.2f), None, None, "2:4"),
        new("heartbeat", Primary, Encoding.ASCII.GetBytes("MARCO\0"), Heartbeat, Heartbeat, null),
        new("all zero", Primary, Header(2, 4, 896, 0), AllZeroShapes, AllZeroShapes, "2:4"),
        new("not the face", Primary, Header(1, 3, 896, 0.2f), NonFaceTrackingType, NonFaceTrackingType, "1:3"),
        new("compact 288 with header", Primary, Header(2, 4, 288, 0.2f), CompactRequiresP4p, None, "2:4"),
        new("compact 296 with header", Primary, Header(2, 4, 296, 0.2f), CompactRequiresP4p, None, "2:4"),
        new("compact 288", Legacy, Body(288, 0.2f), CompactRequiresP4p, None, null),
        new("compact 296", Legacy, Body(296, 0.2f), CompactRequiresP4p, None, null),
        new("legacy 892", Legacy, Body(892, 0.2f), None, None, null),
        new("legacy 896", Legacy, Body(896, 0.2f), InvalidLength, InvalidLength, null),
        new("header on the legacy port", Legacy, Header(2, 1, 896, 0.2f), WrongPort, WrongPort, null),
        new("legacy body on the header port", Primary, Body(892, 0.2f), WrongPort, WrongPort, null),
        // Without a header, the third byte is part of the timestamp and reads as an unknown tracking type.
        new("unknown 1200", Primary, Body(1200, 0.2f), NonFaceTrackingType, NonFaceTrackingType, "71:245"),
    ];

    public static TheoryData<string, bool> EveryDatagram()
    {
        var data = new TheoryData<string, bool>();
        foreach (var c in Cases)
        {
            data.Add(c.Name, false);
            data.Add(c.Name, true);
        }
        return data;
    }

    private static DatagramRejectReason Decode(int port, byte[] data, bool compact, out string? typeSub)
    {
        bool ok = CalibrationProtocolDecoder.TryDecodeDatagramDetailed(port, data, 1, "peer:0", compact,
            out var record, out var reason, out int? type, out int? sub);
        Assert.Equal(ok, reason == None);
        Assert.Equal(ok, record != null);
        // The older entry point answers the same.
        Assert.Equal(ok, CalibrationProtocolDecoder.TryDecodeDatagram(port, data, 1, "peer:0", out _, compact));
        typeSub = type is null ? null : $"{type}:{sub}";
        return reason;
    }

    [Theory]
    [MemberData(nameof(EveryDatagram))]
    public void EveryDatagramGetsOneReason(string name, bool pico4Pro)
    {
        var c = Cases.Single(c => c.Name == name);
        Assert.Equal(pico4Pro ? c.Pico4Pro : c.SpacePro, Decode(c.Port, c.Data, pico4Pro, out string? typeSub));
        Assert.Equal(c.TypeSub, typeSub);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void NonFiniteShapesAreNotMistakenForSilence(float value)
    {
        byte[] packet = Header(2, 4, 896, 0);
        BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(16 + 8 + 51 * 4), value);
        Assert.Equal(NonFiniteShapes, Decode(Primary, packet, compact: false, out _));
        Assert.Equal(NonFiniteShapes, Decode(Primary, packet, compact: true, out _));
    }

    [Fact]
    public void ShortAndEmptyDatagramsAreHandled()
    {
        Assert.Equal(Heartbeat, Decode(Primary, "MARCO"u8.ToArray(), false, out _));
        foreach (int port in new[] { Primary, Legacy, 0 })
            foreach (byte[] data in new[] { [], new byte[5], new byte[15] })
                Assert.Equal(InvalidLength, Decode(port, data, true, out _));
        Assert.Equal(InvalidLength, Decode(Primary, Header(2, 4, 400, 0.2f), true, out string? typeSub));
        Assert.Equal("2:4", typeSub);
        // A compact datagram without values does not prove that the other headset is in use.
        Assert.Equal(AllZeroShapes, Decode(Primary, Header(2, 4, 296, 0), false, out _));
        Assert.Equal(WrongPort, Decode(Primary, Body(296, 0.2f), false, out _));
        Assert.Equal(WrongPort, Decode(Legacy, Header(2, 4, 296, 0.2f), false, out _));
        // Without a socket, both layouts are accepted.
        Assert.Equal(None, Decode(0, Header(2, 4, 896, 0.2f), false, out _));
        Assert.Equal(None, Decode(0, Body(892, 0.2f), false, out _));
    }

    // ---- Receiver, over real loopback sockets on free ports ----

    private static async Task<PortDiagnosticsSnapshot> Until(UdpCaptureReceiver receiver, Stopwatch clock, int port, int packets)
    {
        for (var wait = Stopwatch.StartNew(); ; await Task.Delay(5))
        {
            var snapshot = receiver.GetPortDiagnostics(port, clock.Elapsed.TotalSeconds);
            if (snapshot.RawPackets >= packets) return snapshot;
            Assert.True(wait.Elapsed < TimeSpan.FromSeconds(4), $"{snapshot.RawPackets} of {packets} datagrams arrived");
        }
    }

    [Theory]
    [MemberData(nameof(EveryDatagram))]
    public async Task ReceiverCountsWhatReallyArrives(string name, bool pico4Pro)
    {
        const int sent = 5;
        var c = Cases.Single(c => c.Name == name);
        var reason = pico4Pro ? c.Pico4Pro : c.SpacePro;
        var clock = Stopwatch.StartNew();
        using var receiver = new UdpCaptureReceiver(clock, pico4Pro, primaryPort: 0, legacyPort: 0);
        receiver.TryBindMissingPorts();
        Assert.True(receiver.IsPort29765Bound && receiver.IsPort29763Bound, receiver.LastBindError);
        using var sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        int target = (c.Port == Primary ? receiver.BoundPrimaryPort : receiver.BoundLegacyPort)!.Value;
        for (int i = 0; i < sent; i++) await sender.SendAsync(c.Data, new IPEndPoint(IPAddress.Loopback, target));

        var actual = await Until(receiver, clock, c.Port, sent);
        int Count(params DatagramRejectReason[] reasons) => reasons.Contains(reason) ? sent : 0;
        Assert.Equal(new PortDiagnosticsSnapshot(c.Port, sent, Count(None), Count(Heartbeat), Count(AllZeroShapes),
            Count(CompactRequiresP4p), Count(NonFaceTrackingType), Count(InvalidLength, WrongPort, NonFiniteShapes),
            reason is None or Heartbeat ? null : c.Data.Length, actual.LastTrackingType, actual.LastSubType), actual);
        Assert.Equal(c.TypeSub, actual.LastHeaderTypeSub);
        Assert.Equal(reason switch
        {
            None => "live",
            Heartbeat => "heartbeat_only",
            AllZeroShapes => "all_zero",
            CompactRequiresP4p => "compact_needs_p4p",
            _ => "unknown"
        }, actual.DiagnosisKind);

        int other = c.Port == Primary ? Legacy : Primary;
        Assert.Equal("none", receiver.GetPortDiagnostics(other, clock.Elapsed.TotalSeconds).DiagnosisKind);
        Assert.Equal([Primary, Legacy], receiver.GetDiagnostics(clock.Elapsed.TotalSeconds).Select(d => d.Port));

        // Only usable frames reach the calibration, tagged with the protocol's own port. Counting happens just before that.
        int frames = 0;
        for (var wait = Stopwatch.StartNew(); frames < Count(None) && wait.ElapsedMilliseconds < 4000;)
        {
            if (!receiver.TryDequeue(out var record)) { await Task.Delay(5); continue; }
            Assert.Equal(c.Port, record!.Port);
            frames++;
        }
        Assert.Equal(Count(None), frames);
        Assert.False(receiver.TryDequeue(out _));

        // Five seconds later nothing of it is left.
        Assert.Equal(new PortDiagnosticsSnapshot(c.Port), receiver.GetPortDiagnostics(c.Port, clock.Elapsed.TotalSeconds + 5.2));
    }

    [Theory]
    [InlineData("none", 0, 0, 0, 0, 0)]
    [InlineData("heartbeat_only", 0, 12, 0, 0, 0)]
    [InlineData("all_zero", 0, 12, 1, 5, 5)]
    [InlineData("compact_needs_p4p", 0, 12, 0, 1, 5)]
    [InlineData("unknown", 0, 12, 0, 0, 1)]
    [InlineData("live", 1, 12, 5, 5, 5)]
    public void TheMostTellingStateWins(string expected, int valid, int heartbeat, int zero, int compact, int unknown)
    {
        int raw = valid + heartbeat + zero + compact + unknown;
        Assert.Equal(expected, new PortDiagnosticsSnapshot(Primary, raw, valid, heartbeat, zero, compact, 0, unknown).DiagnosisKind);
        Assert.Equal(expected, new PortDiagnosticsSnapshot(Primary, raw, valid, heartbeat, zero, compact, unknown, 0).DiagnosisKind);
    }

    [Fact]
    public async Task HeartbeatsAreStillAnswered()
    {
        using var receiver = new UdpCaptureReceiver(Stopwatch.StartNew(), primaryPort: 0, legacyPort: 0);
        receiver.TryBindMissingPorts();
        using var sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await sender.SendAsync("MARCO"u8.ToArray(), new IPEndPoint(IPAddress.Loopback, receiver.BoundPrimaryPort!.Value));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        Assert.Equal("POLO"u8.ToArray(), (await sender.ReceiveAsync(timeout.Token)).Buffer);
        Assert.Throws<ArgumentOutOfRangeException>(() => receiver.GetPortDiagnostics(1, 0));
    }

    [Theory]
    [InlineData(SocketError.ConnectionReset, true)]
    [InlineData(SocketError.NetworkDown, false)]
    public async Task OnlyAConnectionResetKeepsThePortBound(SocketError error, bool keeps)
    {
        var clock = Stopwatch.StartNew();
        int failures = 0;
        using var receiver = new UdpCaptureReceiver(clock, primaryPort: 0, legacyPort: 0)
        {
            Receive = async (client, ct) =>
            {
                var result = await client.ReceiveAsync(ct);
                // The first datagram stands for the error that Windows reports in its place.
                return Interlocked.Increment(ref failures) == 1 ? throw new SocketException((int)error) : result;
            }
        };
        receiver.TryBindMissingPorts();
        int port = receiver.BoundPrimaryPort!.Value;
        using var sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await sender.SendAsync(Cases[0].Data, new IPEndPoint(IPAddress.Loopback, port));
        if (keeps)
        {
            await sender.SendAsync(Cases[0].Data, new IPEndPoint(IPAddress.Loopback, port));
            Assert.Equal(1, (await Until(receiver, clock, Primary, 1)).ValidPackets);
            Assert.Equal(port, receiver.BoundPrimaryPort);
            return;
        }
        for (var wait = Stopwatch.StartNew(); receiver.IsPort29765Bound && wait.ElapsedMilliseconds < 4000;) await Task.Delay(5);
        Assert.False(receiver.IsPort29765Bound);
        Assert.Null(receiver.BoundPrimaryPort);
        receiver.TryBindMissingPorts();
        Assert.True(receiver.IsPort29765Bound);
    }

    // ---- PICO Connect ----

    private sealed class FakeConnect : IPicoConnectProcessAdapter
    {
        public readonly Dictionary<bool, PicoConnectProcessState> Clients = [];
        public readonly List<bool> Stopped = [];
        public Action? OnStop;
        public bool RefusesToStop;

        public void Start(DateTime? utc, bool tmp = false, int count = 1) => Clients[tmp] = new(true, utc, count);
        public PicoConnectProcessState Inspect(bool tmp) => Clients.GetValueOrDefault(tmp, PicoConnectProcessState.NotRunning);
        public Task StopAsync(bool tmp, CancellationToken ct = default)
        {
            Stopped.Add(tmp);
            OnStop?.Invoke();
            if (!RefusesToStop) Clients.Remove(tmp);
            return Task.CompletedTask;
        }
    }

    private readonly FakeConnect _connect = new();
    private static DateTime Ago(double minutes) => DateTime.UtcNow.AddMinutes(-minutes);
    private static DateTime Later => DateTime.UtcNow.AddMinutes(1);

    private string Settings(int mode, int protocol, bool tmp = false)
    {
        string folder = Directory.CreateDirectory(Path.Combine(_root, tmp ? "PICO Connect TMP" : "PICO Connect")).FullName;
        string path = Path.Combine(folder, "settings.json");
        File.WriteAllText(path, $$"""{"lab":{"faceTrackingMode":{{mode}},"faceTrackingTransferProtocol":{{protocol}},"keep":42},"other":true}""");
        return path;
    }

    private ConnectStatus Look(HeadsetProfile? headset = null) =>
        Assert.Single(ModuleInstallerService.InspectConnect(_root, headset: headset, processAdapter: _connect));
    private ConnectStatus Repair(bool stop) =>
        Assert.Single(ModuleInstallerService.RepairConnect(_root, Psp, stop, _connect));

    [Fact]
    public void ARunningClientIsNeverRepairedSilently()
    {
        string path = Settings(2, 1);
        string before = File.ReadAllText(path);
        _connect.Start(Ago(5));
        var error = Assert.Throws<InvalidOperationException>(() => Repair(stop: false));
        Assert.Equal("connect_running", error.Message);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.bak"));
        Assert.Empty(_connect.Stopped);
        Assert.Equal(new ConnectStatus(false, 2, 1, Running: true), Look());

        // One that does not close is not written to either.
        _connect.RefusesToStop = true;
        Assert.Equal("connect_running", Assert.Throws<InvalidOperationException>(() => Repair(stop: true)).Message);
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void StoppingFirstRepairsAndARestartedClientIsReady()
    {
        string path = Settings(2, 1);
        _connect.Start(Ago(5));
        // Some clients save their own values while they close.
        _connect.OnStop = () => Settings(0, 0);
        var repaired = Repair(stop: true);
        Assert.Equal([false], _connect.Stopped);
        Assert.Equal(new ConnectStatus(false, 1, 2), repaired);
        Assert.True(repaired.Ready);
        var json = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(42, json["lab"]!["keep"]!.GetValue<int>());
        Assert.True(json["other"]!.GetValue<bool>());

        _connect.Start(Later);
        Assert.Equal(new ConnectStatus(false, 1, 2, Running: true, NeedsRestart: false, Reverted: false), Look());
        // Nothing is left to do, so a second click disturbs nobody.
        Assert.True(Repair(stop: true).Ready);
        Assert.Single(_connect.Stopped);
    }

    [Fact]
    public void ARepairBehindARunningClientNeedsARestart()
    {
        Settings(2, 1);
        _connect.Start(Ago(5));
        // The entry point of earlier versions still writes, but no longer claims that everything is done.
        var status = Assert.Single(ModuleInstallerService.InspectConnect(_root, repair: true, processAdapter: _connect));
        Assert.Equal(new ConnectStatus(false, 1, 2, Running: true, NeedsRestart: true), status);
        Assert.True(status.Configured);
        Assert.False(status.Ready);
        Assert.True(Look().NeedsRestart);
        Assert.Equal("connect_running", Assert.Throws<InvalidOperationException>(() => Repair(stop: false)).Message);

        _connect.Clients.Clear();
        Assert.Equal(new ConnectStatus(false, 1, 2), Look());
        _connect.Start(Later);
        Assert.Equal((true, false), (Look().Ready, Look().Reverted));
    }

    [Fact]
    public void ARestartedClientThatUndoesTheRepairIsReported()
    {
        Settings(2, 1);
        Assert.Null(Look().Reverted); // wrong, but never repaired by Studio
        Assert.True(Repair(stop: false).Ready);
        Assert.Null(Look().Reverted);
        _connect.Start(Later);
        Settings(0, 2);
        Assert.Equal(new ConnectStatus(false, 0, 2, Running: true, Reverted: true), Look());
        _connect.Clients.Clear();
        Assert.True(Look().Reverted);

        // Another repair starts over.
        Assert.Equal(new ConnectStatus(false, 1, 2), Repair(stop: false));
    }

    [Fact]
    public void WithoutAStartTimeTheClientMustBeSeenClosed()
    {
        Settings(2, 1);
        _connect.Start(null);
        ModuleInstallerService.InspectConnect(_root, repair: true, processAdapter: _connect);
        Assert.True(Look().NeedsRestart);
        Assert.True(Look().NeedsRestart);
        _connect.Clients.Clear();
        Assert.False(Look().NeedsRestart);
        _connect.Start(null);
        Assert.Equal(new ConnectStatus(false, 1, 2, Running: true, Reverted: false), Look());
    }

    [Fact]
    public void EachClientIsJudgedAndStoppedOnItsOwn()
    {
        Settings(1, 2);
        Settings(2, 1, tmp: true);
        _connect.Start(Ago(9));
        _connect.Start(Ago(5), tmp: true);
        Assert.Equal(new ConnectStatus(false, 1, 2, Running: true), Look(P4p));
        var both = ModuleInstallerService.RepairConnect(_root, Psp, true, _connect);
        Assert.Equal([true], _connect.Stopped);
        Assert.All(both, s => Assert.True(s.Ready));
        Assert.True(both.Single(s => !s.Tmp).Running);
    }

    [Fact]
    public void BrokenSettingsAreReportedBeforeAnythingIsClosed()
    {
        string path = Settings(1, 2);
        File.WriteAllText(path, "{broken");
        _connect.Start(Ago(5));
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => Repair(stop: true));
        Assert.Empty(_connect.Stopped);
        Assert.Equal("{broken", File.ReadAllText(path));
        Assert.Equal(new ConnectStatus(false, null, null, Invalid: true, Running: true), Look());
    }

    [Fact]
    public async Task ServiceCombinesTheClientsOfOneHeadset()
    {
        var early = Ago(9);
        _connect.Start(Ago(5), count: 3);
        _connect.Start(early, tmp: true, count: 2);
        Assert.Equal(new(true, early, 5), new PicoConnectProcessService(Psp, _connect).InspectRunning());
        Assert.Equal(3, new PicoConnectProcessService(P4p, _connect).InspectRunning().ProcessCount);
        _connect.Start(null);
        Assert.Null(new PicoConnectProcessService(Psp, _connect).InspectRunning().EarliestStartUtc);

        Assert.True(await new PicoConnectProcessService(P4p, _connect).StopAsync());
        Assert.Equal([false], _connect.Stopped);
        Assert.True(await new PicoConnectProcessService(Psp, _connect).StopAsync());
        Assert.Equal([false, true], _connect.Stopped);
        Assert.Equal(PicoConnectProcessState.NotRunning, new PicoConnectProcessService(Psp, _connect).InspectRunning());
        _connect.RefusesToStop = true;
        _connect.Start(early);
        Assert.False(await new PicoConnectProcessService(Psp, _connect).StopAsync());
    }

    [Fact]
    public async Task RealProcessesAreFoundAndClosedByExactName()
    {
        if (OperatingSystem.IsWindows()) return; // needs a small program that can be copied under another name
        string name = "psp" + Guid.NewGuid().ToString("N")[..8];
        string program = Path.Combine(_root, name);
        File.Copy("/bin/sleep", program);
        var processes = new SystemPicoConnectProcesses([name], [name + "x"]);
        Assert.Equal(PicoConnectProcessState.NotRunning, processes.Inspect(tmp: false));
        using var child = Process.Start(new ProcessStartInfo(program, "30"))!;
        try
        {
            for (var wait = Stopwatch.StartNew(); !processes.Inspect(false).Running && wait.ElapsedMilliseconds < 4000;) await Task.Delay(20);
            var state = processes.Inspect(tmp: false);
            Assert.Equal((true, 1), (state.Running, state.ProcessCount));
            Assert.InRange(state.EarliestStartUtc!.Value, Ago(1), Later);
            Assert.False(processes.Inspect(tmp: true).Running);
            await processes.StopAsync(tmp: true);
            Assert.False(child.HasExited);
            await processes.StopAsync(tmp: false);
            Assert.False(processes.Inspect(tmp: false).Running);
            Assert.True(child.WaitForExit(4000));
        }
        finally
        {
            if (!child.HasExited) child.Kill();
        }
    }

    // ---- Report ----

    [Fact]
    public void ReportShowsCountsAndRestartStateButNothingPrivate()
    {
        Settings(2, 1);
        _connect.Start(Ago(5));
        ModuleInstallerService.InspectConnect(_root, repair: true, processAdapter: _connect);
        var status = DiagnosticsService.Inspect(new(_root, false), new HostInfo("6.0.1", "net10.0", false, _root), _root, Psp, _connect);
        Assert.True(status.ConnectRunning);
        string report = DiagnosticsService.Report(status, [new(Primary, true, 0, null)],
        [
            new(Primary, 120, 0, 12, 108, LastRejectedLength: 912, LastTrackingType: 2, LastSubType: 4),
            new(Legacy, 7, 0, 0, 0, 0, 3, 4, 1200)
        ]);
        string[] lines = report.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        Assert.Contains("PICO Connect running=True needsRestart=True", lines);
        Assert.Contains("PICO Connect TMP=False mode=1 protocol=2 invalid=False running=True needsRestart=True reverted=?", lines);
        Assert.Contains("UDP 29765 raw=120 valid=0 hb=12 zero=108 compact=0 other=0 lastLen=912 typeSub=2:4 state=all_zero", lines);
        Assert.Contains("UDP 29763 raw=7 valid=0 hb=0 zero=0 compact=0 other=7 lastLen=1200 typeSub=? state=unknown", lines);

        Assert.DoesNotContain(_root, report);
        if (Environment.UserName.Length > 3) Assert.DoesNotContain(Environment.UserName, report, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex(@"[/\\]|\b\d{1,3}(\.\d{1,3}){3}\b|loopback|peer|settings\.json", RegexOptions.IgnoreCase), report);
    }

    [Fact]
    public void ReportSaysWhetherPicoConnectRunsEvenWithoutSettings()
    {
        HealthSnapshot Inspect(HeadsetProfile headset) =>
            DiagnosticsService.Inspect(new(_root, false), new HostInfo(null, null, false, "unknown"), _root, headset, _connect);
        Assert.False(Inspect(Psp).ConnectRunning);
        _connect.Start(Ago(5), tmp: true);
        Assert.False(Inspect(P4p).ConnectRunning); // the TMP build is not for PICO 4 Pro
        var status = Inspect(Psp);
        Assert.True(status.ConnectRunning);
        Assert.Empty(status.Connect);
        string report = DiagnosticsService.Report(status, []);
        Assert.Contains("PICO Connect running=True needsRestart=False", report);
        Assert.Contains("PICO Connect ?", report);
        Assert.DoesNotContain("raw=", report);
    }
}
