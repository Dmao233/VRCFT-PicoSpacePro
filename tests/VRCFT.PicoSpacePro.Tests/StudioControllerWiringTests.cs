extern alias StudioModels;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using StudioModels::VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Protocol;
using Xunit;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;

namespace VRCFT.PicoSpacePro.Tests;

/// <summary>The controller between the receiver, the guided capture and the window, over real loopback sockets on free ports.</summary>
public sealed class StudioControllerWiringTests : IDisposable
{
    private CalibrationSessionController _controller = Controller(holdSeconds: 0.25);
    private readonly UdpClient _headset = new(new IPEndPoint(IPAddress.Loopback, 0));
    private long _timestamp = 17_000_000_000L;
    private TelemetryFrame _frame;

    private static CalibrationSessionController Controller(double holdSeconds) =>
        new(new CalibrationEngine(prepDurationSec: 0.1, holdDurationSec: holdSeconds), () => false, primaryPort: 0, legacyPort: 0);

    public StudioControllerWiringTests()
    {
        _frame = _controller.Tick();
        Assert.NotNull(_controller.BoundPrimaryPort);
    }

    public void Dispose()
    {
        _headset.Dispose();
        _controller.Dispose();
    }

    private void Send(byte[] data) => _headset.Send(data, new IPEndPoint(IPAddress.Loopback, _controller.BoundPrimaryPort!.Value));

    /// <summary>A full packet, one 90 Hz frame after the previous one whatever the real time.</summary>
    private void SendFace(params (PicoShape Shape, float Value)[] shapes)
    {
        var data = new byte[912];
        (data[1], data[2], data[3], data[5], data[6]) = (51, 2, 1, 1, 1);
        _timestamp += 1_000_000_000L / 90;
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(8), _timestamp);
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(16), _timestamp);
        foreach (var (shape, value) in shapes.Prepend((EyeBlinkL, 0.12f)).Prepend((EyeBlinkR, 0.12f)))
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(24 + (int)shape * 4), value);
        Send(data);
    }

    private async Task Until(Func<bool> done, Action? send = null)
    {
        for (var wait = Stopwatch.StartNew(); !done(); await Task.Delay(5))
        {
            Assert.True(wait.Elapsed < TimeSpan.FromSeconds(8), $"Still {_frame.Tick.Mode} at stage {_frame.Tick.StageIndex}");
            send?.Invoke();
            _frame = _controller.Tick();
        }
    }

    private Task Silence(double seconds)
    {
        var clock = Stopwatch.StartNew();
        return Until(() => clock.Elapsed.TotalSeconds > seconds);
    }

    private void LookDown() => SendFace((EyeLookDownL, 0.191f), (EyeLookDownR, 0.191f));

    private async Task RecordOffCenter()
    {
        await Until(() => _frame.Active, LookDown);
        _controller.Start();
        await Until(() => _frame.Tick.Mode == CaptureMode.ConfirmNeutral, LookDown);
    }

    [Fact]
    public async Task WaitingForAnAnswerCountsAsRecording()
    {
        await RecordOffCenter();
        Assert.Equal((0, 1, "off_center"), (_frame.Tick.StageIndex, _frame.Tick.NeutralRetryCount, _frame.Tick.NeutralWarning));
        Assert.True(_controller.Recording);
        Assert.Equal("recording", Assert.Throws<InvalidOperationException>(() => _controller.SelectHeadset(HeadsetProfile.Pico4Pro)).Message);
        Assert.Throws<InvalidOperationException>(_controller.Start);

        // Leaving the page keeps the ports. Taking the headset off to click the button keeps the recorded stage.
        int port = _controller.BoundPrimaryPort!.Value, frames = _frame.Tick.TotalCapturedFrames;
        Assert.True(frames > 0);
        _controller.Listen(false);
        await Silence(1.2);
        Assert.False(_frame.Active);
        Assert.Equal(port, _controller.BoundPrimaryPort);
        Assert.Equal((CaptureMode.ConfirmNeutral, frames), (_frame.Tick.Mode, _frame.Tick.TotalCapturedFrames));

        _controller.Cancel();
        Assert.False(_controller.Recording);
        _controller.SelectHeadset(HeadsetProfile.Pico4Pro);
        Assert.Null(_controller.BoundPrimaryPort);
    }

    [Fact]
    public async Task ConfirmingNeutralKeepsItAndGoesOn()
    {
        _controller.ConfirmNeutral(); // nothing to confirm yet
        Assert.Equal(CaptureMode.Idle, _controller.Tick().Tick.Mode);
        await RecordOffCenter();
        int frames = _frame.Tick.TotalCapturedFrames;
        _controller.ConfirmNeutral();
        _frame = _controller.Tick();
        Assert.Equal((CaptureMode.Prep, 1, null, frames),
            (_frame.Tick.Mode, _frame.Tick.StageIndex, _frame.Tick.NeutralWarning, _frame.Tick.TotalCapturedFrames));

        await Until(() => _frame.Tick.Mode == CaptureMode.Completed, LookDown);
        Assert.Equal(frames, _controller.Snapshot()["neutral"].Count);
    }

    [Fact]
    public async Task LosingTheStreamStillRestartsAStage()
    {
        _controller.Dispose();
        _controller = Controller(holdSeconds: 2); // longer than the 0.5 seconds after which a stream counts as lost
        _frame = _controller.Tick();
        await Until(() => _frame.Active, () => SendFace());
        _controller.Start();
        await Until(() => _frame.Tick.Mode == CaptureMode.Recording, () => SendFace());
        await Silence(0.8);
        Assert.Equal((CaptureMode.Prep, 0, 0), (_frame.Tick.Mode, _frame.Tick.StageIndex, _frame.Tick.TotalCapturedFrames));
    }

    [Fact]
    public async Task PortDiagnosticsReachTheWindow()
    {
        Assert.All(_frame.Diagnostics, d => Assert.Equal("none", d.DiagnosisKind));
        Send("MARCO"u8.ToArray());
        await Until(() => _frame.Diagnostics[0].HeartbeatPackets == 1);
        Assert.Equal([29765, 29763], _frame.Diagnostics.Select(d => d.Port));
        Assert.Equal("heartbeat_only", _controller.GetPortDiagnostics()[0].DiagnosisKind);

        await Until(() => _frame.Active, () => SendFace());
        await Silence(0.8);
        // The five-second counts lag behind, so the window must not use them for its live light.
        Assert.Equal((false, "live"), (_frame.Active, _frame.Diagnostics[0].DiagnosisKind));

        // The page reads these names.
        var json = JsonSerializer.SerializeToElement(_frame, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("live", json.GetProperty("diagnostics")[0].GetProperty("diagnosisKind").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("observedRestJaw").ValueKind);
        Assert.Equal(0.28f, json.GetProperty("restJawLimit").GetSingle());

        _controller.Listen(false);
        Assert.Empty(_controller.GetPortDiagnostics());
        Assert.Empty(_controller.Tick().Diagnostics);
    }

    [Fact]
    public async Task AHighRestingJawReachesTheWindow()
    {
        Assert.Equal((null, false, 0.28f), (_frame.ObservedRestJaw, _frame.HighRestJawBlockingAuto, _frame.RestJawLimit));
        await Until(() => _frame.HighRestJawBlockingAuto, () => SendFace((JawOpen, 0.31f)));
        Assert.Equal(0.31f, _frame.ObservedRestJaw!.Value, 0.001f);
        _controller.ResetSession();
        Assert.False(_controller.Tick().HighRestJawBlockingAuto);

        _controller.SelectHeadset(HeadsetProfile.Pico4Pro);
        Assert.Equal(0.32f, _controller.Tick().RestJawLimit, 0.001f);
    }
}
