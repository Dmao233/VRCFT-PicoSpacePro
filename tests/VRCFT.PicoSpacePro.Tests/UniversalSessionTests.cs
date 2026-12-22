using System.Numerics;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class UniversalSessionTests
{
    private const float Dt = 1f / 90f;
    private readonly PspSignalPipeline _pipeline = new();
    private readonly ProcessedTrackingResult _result = new();
    private SessionCalibration Session => _pipeline.Session;
    private float[] Output => _result.ProcessedPicoShapes;

    private static float[] Rest(float blink = 0.3f, float down = 0)
    {
        var s = new float[52];
        s[(int)EyeBlinkL] = s[(int)EyeBlinkR] = blink;
        s[(int)EyeLookDownL] = s[(int)EyeLookDownR] = down;
        s[(int)MouthSmileL] = s[(int)MouthSmileR] = 0.12f;
        s[(int)MouthRollLower] = 0.49f;
        s[(int)JawOpen] = 0.15f;
        return s;
    }

    private void Feed(float[] shapes, int count = 1, float dt = Dt)
    {
        for (int i = 0; i < count; i++)
            _pipeline.ProcessInto(shapes, dt, 6, null, _result);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(0.12f)]
    [InlineData(0.30f)]
    [InlineData(0.36f)]
    [InlineData(0.40f)]
    [InlineData(0.42f)]
    public void StepHeldPlateausConvergeAndHighFloorsRequireTwentyBlocks(float blink)
    {
        var s = Rest(blink);
        Feed(s, 165);
        if (blink > 0.36f)
        {
            Assert.False(Session.BlinkLocked);
            Assert.Equal(0.12f, Session.BlinkFloor.X);
        }
        Feed(s, 185);
        Assert.True(Session.BlinkLocked);
        Assert.Equal(Math.Min(blink + 0.008f, 0.42f), Session.BlinkFloor.X, 4);
        Assert.Equal(1f, _result.LeftEye.Openness, 5);
        Assert.Equal(1f, _result.RightEye.Openness, 5);
        Feed(Rest(0.96f));
        Assert.Equal(0, _result.LeftEye.Openness);
        Assert.Equal(0, _result.RightEye.Openness);
    }

    [Fact]
    public void NoExcursionKeepsDeskGazeUncenteredUntilExplicitRecenter()
    {
        var s = Rest(down: 0.19f);
        Feed(s, 340);
        Assert.True(Session.CenterLocked);
        Assert.Equal(0, Session.Center.Y);
        Assert.True(_result.LeftEye.GazeY < -0.25f);
        var config = ConfigPresets.CreatePspDefault();
        config.RecenterNonce++;
        _pipeline.ApplyConfig(config);
        Feed(s, 140);
        Assert.True(Session.CenterLocked);
        Assert.Equal(-0.19f, Session.Center.Y, 3);
        Assert.Equal(0f, _result.LeftEye.GazeY, 3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LargeCenterRequiresOpenExcursionAndStableReturn(bool open)
    {
        var home = Rest(down: 0.19f);
        Feed(home, 70);
        Assert.False(Session.CenterLocked);
        var away = Rest(open ? 0.3f : 0.95f);
        away[(int)EyeLookUpL] = away[(int)EyeLookUpR] = 0.31f;
        Feed(away, 25);
        Assert.Equal(0, Session.Center.Y);
        Feed(home, 265);
        Assert.True(Session.CenterLocked);
        Assert.Equal(open ? -0.19f : 0, Session.Center.Y, 4);
    }

    [Fact]
    public void StartupBlinksDoNotBlockFaceAndAnAmplifiedResidualCannotVetoRawRest()
    {
        Feed(Rest(0.99f), 220);
        Assert.True(Session.FaceLocked);
        Assert.False(Session.BlinkLocked);
        Assert.Equal(0.49f, Session.RestFloor(MouthRollLower), 4);
        Assert.Equal(0.015f, Session.NoiseBand(MouthRollLower), 4);
        Feed(Rest(), 225);
        Assert.True(Session.CenterLocked && Session.BlinkLocked);
    }

    [Theory]
    [InlineData(MouthSmileL, 0.84f)]
    [InlineData(MouthSmileL, 0.20f)]
    [InlineData(EyeSquintL, 0.61f)]
    [InlineData(EyeLookDownL, 0.33f)]
    [InlineData(JawOpen, 0.75f)]
    public void TenSecondsOfExpressionOrThreeHertzSpeechCannotMoveLockedAnchors(PicoShape channel, float value)
    {
        var s = Rest();
        Feed(s, 360);
        Assert.True(Session.BlinkLocked && Session.CenterLocked && Session.FaceLocked);
        var c = Session.Center;
        var b = Session.BlinkFloor;
        var floors = Enum.GetValues<PicoShape>().Select(Session.RestFloor).ToArray();
        var bands = Enum.GetValues<PicoShape>().Select(Session.NoiseBand).ToArray();
        float early = 0, late = 0;
        for (int i = 0; i < 900; i++)
        {
            s[(int)channel] = channel == JawOpen && i % 30 >= 15 ? 0.15f : value;
            if (channel == MouthSmileL) s[(int)MouthSmileR] = value;
            if (channel == EyeLookDownL) s[(int)EyeLookDownR] = value;
            Feed(s);
            float observed = channel == EyeLookDownL ? -_result.LeftEye.GazeY : Output[(int)channel];
            if (i is >= 180 and < 270) early = MathF.Max(early, observed);
            if (i >= 810) late = MathF.Max(late, observed);
        }
        Assert.True(early > 0.05f);
        Assert.Equal(early, late, 5);
        Assert.Equal(c, Session.Center);
        Assert.Equal(b, Session.BlinkFloor);
        Assert.Equal(floors, Enum.GetValues<PicoShape>().Select(Session.RestFloor));
        Assert.Equal(bands, Enum.GetValues<PicoShape>().Select(Session.NoiseBand));
    }

    [Fact]
    public void BlinkDriftNeedsConsecutiveCalmBlocksAndIsBounded()
    {
        Feed(Rest(), 360);
        var b = Session.BlinkFloor;
        Feed(Rest(0.95f), 18); // break the previous calm run
        Feed(Rest(0.277f), 70);
        Assert.Equal(b, Session.BlinkFloor);
        Feed(Rest(0.277f), 600);
        Assert.InRange(Session.BlinkFloor.X, 0.288f, 0.289f);
        Feed(Rest(0.34f), 300);
        Assert.InRange(Session.BlinkFloor.X, 0.288f, 0.295f);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SmileGuardDoesNotMaskGenuineBilateralBlink(bool enabled)
    {
        var config = ConfigPresets.CreatePspDefault();
        config.SmileBlinkCompensation = enabled;
        _pipeline.ApplyConfig(config);
        Feed(Rest(0.42f), 360);
        var smile = Rest(0.70f);
        smile[(int)MouthSmileL] = smile[(int)MouthSmileR] = 0.9f;
        Feed(smile, 45);
        Assert.Equal(enabled, _result.LeftEye.Openness > 0.9f);
        smile[(int)EyeBlinkL] = smile[(int)EyeBlinkR] = 0.95f;
        Feed(smile);
        Assert.Equal(0, _result.LeftEye.Openness);
        Assert.Equal(0, _result.RightEye.Openness);
    }

    [Fact]
    public void RelativeWinkCollapseWorksAtHighBaselineAndReleasesOnGap()
    {
        Feed(Rest(0.4f), 320);
        var wink = Rest(0.4f);
        wink[(int)EyeBlinkL] = 0.97f;
        Feed(wink);
        var mid = Rest(0.61f);
        Feed(mid, 5);
        Assert.Equal(0, _result.LeftEye.Openness);
        Assert.Equal(1, _result.RightEye.Openness);
        Feed(mid, dt: 0.151f);
        Assert.InRange(_result.LeftEye.Openness, 0.5f, 0.6f);
        Assert.Equal(_result.LeftEye.Openness, _result.RightEye.Openness);
    }

    [Fact]
    public void ClosedEyesHoldScaledTargetFor120MsThenDecayAndResumeWithHysteresis()
    {
        var cfg = ConfigPresets.CreatePspDefault();
        cfg.Eye.EnableGazeFilter = false;
        _pipeline.ApplyConfig(cfg);
        var glance = Rest(down: 0.31f);
        Feed(glance);
        float y = _result.LeftEye.GazeY;
        Assert.True(y < -0.45f);
        var closed = Rest(0.95f);
        closed[(int)EyeLookUpL] = closed[(int)EyeLookUpR] = 0.28f;
        Feed(closed, 12, 0.01f);
        Assert.Equal(y, _result.LeftEye.GazeY, 5);
        closed[(int)EyeBlinkL] = closed[(int)EyeBlinkR] = 0.74f;
        Feed(closed, 12, 0.01f);
        Assert.Equal(y / MathF.E, _result.LeftEye.GazeY, 5);
        closed[(int)EyeBlinkL] = 0.3f;
        Feed(closed);
        Assert.True(_result.LeftEye.GazeY > 0.6f);
    }

    [Fact]
    public void OneEuroDirectionReversalsAndOccludedSmileNeverLeak()
    {
        var s = Rest();
        Feed(s, 360);
        s[(int)MouthSmileL] = 0.26f;
        bool left = false, right = false;
        for (int i = 0; i < 240; ++i)
        {
            s[(int)MouthLeft] = i % 16 < 8 ? 0.9f : 0;
            s[(int)MouthRight] = i % 16 >= 8 ? 0.9f : 0;
            Feed(s);
            left |= Output[(int)MouthLeft] > 0.4f;
            right |= Output[(int)MouthRight] > 0.4f;
            Assert.Equal(0, Math.Min(Output[(int)MouthLeft], Output[(int)MouthRight]));
            Assert.Equal(0, Output[(int)MouthSmileR], 6);
        }
        Assert.True(left && right && Output[(int)MouthSmileL] > 0.16f);
    }

    [Fact]
    public void AutoFaceCanBeDisabledWithoutDisablingEyes()
    {
        Feed(Rest(), 360);
        Assert.True(Session.CenterLocked && Session.FaceLocked);
        var cfg = ConfigPresets.CreatePspDefault();
        cfg.AutoFace = false;
        _pipeline.ApplyConfig(cfg);
        Assert.True(Session.CenterLocked && Session.BlinkLocked);
        Feed(Rest(), 360);
        Assert.True(Session.BlinkLocked);
        Assert.False(Session.FaceLocked);
        Assert.Equal(0.15f, Output[(int)JawOpen], 5);
    }

    [Fact]
    public void SessionCalibrationAndProcessingAreAllocationFreeIncludingLockAcquisition()
    {
        var s = Rest();
        Feed(s, 450);
        _pipeline.Reset();
        long before = GC.GetAllocatedBytesForCurrentThread();
        Feed(s, 900);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bytes);
    }

    [Theory]
    [InlineData(150_000_001L, false)]
    [InlineData(3_000_000_000L, false)]
    [InlineData(4_999_999_999L, false)]
    [InlineData(5_000_000_000L, true)]
    [InlineData(12_000_000_000L, true)]
    public void WireGapPreservesTimeAndOnlyDisconnectForgetsAnchors(long gap, bool reset)
    {
        long ts = 10_000_000_000L;
        bool Send(float[] raw) => _pipeline.ProcessFrame(new PicoTrackingFrame { FaceTimestamp = ts, Shapes = raw }, 6, null, _result);
        var rest = Rest();
        for (int i = 0; i < 320; ++i)
        {
            ts += 11_111_111;
            Assert.True(Send(rest));
        }
        Assert.True(Session.BlinkLocked && Session.FaceLocked && Session.CenterLocked);
        var tongue = Rest();
        tongue[(int)TongueOut] = 1;
        ts += 11_111_111;
        Assert.True(Send(tongue));
        Assert.True(Output[(int)TongueOut] > 0);
        ts += gap;
        Assert.True(Send(rest));
        Assert.Equal((float)(gap * 1e-9), _pipeline.LastDeltaSeconds);
        Assert.Equal(0, Output[(int)TongueOut]);
        Assert.Equal(!reset, Session.FaceLocked);
        Assert.Equal(!reset, Session.BlinkLocked);
        Assert.Equal(!reset, Session.CenterLocked);
    }

    [Fact]
    public void ShortGapDropsUnconfirmedRestAndKeepsConfirmedEyeAnchor()
    {
        Feed(Rest(), 120);
        Assert.True(Session.BlinkLocked);
        Assert.False(Session.FaceLocked);
        var b = Session.BlinkFloor;
        Feed(Rest(), dt: 3);
        Feed(Rest(), 50);
        Assert.False(Session.FaceLocked);
        Assert.True(Session.CenterLocked);
        Assert.Equal(b.X, Session.BlinkFloor.X, 4);
    }

    [Fact]
    public void InvalidOrDuplicatePacketsNeverSeedRestAndSourceOrClockChangeRestartsLearning()
    {
        const long start = 12_000_000_000L;
        bool Send(long ts, float[] s, WireProtocolKind source = WireProtocolKind.StreamingHeader16) =>
            _pipeline.ProcessFrame(new PicoTrackingFrame { FaceTimestamp = ts, Shapes = s, Protocol = source }, 6, null, _result);
        var rest = Rest();
        Assert.True(Send(start, rest));
        Assert.Equal(Dt, _pipeline.LastDeltaSeconds);
        var corrupt = Rest();
        corrupt[(int)JawOpen] = float.PositiveInfinity;
        for (int i = 1; i <= 300; ++i)
        {
            Assert.False(Send(start, rest));
            Assert.False(Send(start - i, rest));
            Assert.False(Send(start + i, corrupt));
            Assert.False(Send(start + i, new float[52]));
        }
        Assert.Equal(new Vector2(0.12f), Session.BlinkFloor);
        Assert.Equal(0f, Session.RestFloor(JawOpen));
        for (int i = 1; i <= 300; ++i) Assert.True(Send(start + i * 11_111_111L, rest));
        Assert.True(Session.FaceLocked);
        Assert.False(Send(1, rest));
        Assert.False(Session.FaceLocked || Session.BlinkLocked);
        for (int i = 1; i <= 300; ++i) Assert.True(Send(i * 11_111_111L, rest));
        Assert.True(Session.FaceLocked);
        Assert.True(Send(1, rest, WireProtocolKind.StreamingBodyOnly));
        Assert.False(Session.FaceLocked || Session.CenterLocked);
    }
}
