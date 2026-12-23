extern alias StudioModels;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using VRCFT.PicoSpacePro.Transport;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;
using StudioProfile = StudioModels::VRCFT.PicoSpacePro.Configuration.HeadsetProfile;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

/// <summary>PICO 4 Pro packets and defaults. Signals are simulated: they check behavior, not measured accuracy.</summary>
public sealed class Pico4ProSignalTests
{
    private const float Dt = 1f / 90f;
    private static readonly HeadsetProfile P4p = HeadsetProfile.Pico4Pro, Psp = HeadsetProfile.PicoSpacePro;

    private sealed class Rig(HeadsetProfile headset, PicoSpaceProConfig? config = null)
    {
        public readonly PspSignalPipeline Pipeline = new(config, headset);
        public readonly ProcessedTrackingResult Out = new();
        public ResolvedEyeState L => Out.LeftEye;
        public ResolvedEyeState R => Out.RightEye;
        public float this[PicoShape shape] => Out.ProcessedPicoShapes[(int)shape];
        public Rig Feed(float[] shapes, int count = 1, float dt = Dt)
        {
            for (int i = 0; i < count; i++) Pipeline.ProcessInto(shapes, dt, 6, null, Out);
            return this;
        }
        public Rig Settle(float[]? rest = null) => Feed(rest ?? Rest(), 400);
    }

    private static float[] With(float[] source, params (PicoShape Shape, float Value)[] changes)
    {
        var s = (float[])source.Clone();
        foreach (var (shape, value) in changes) s[(int)shape] = value;
        return s;
    }

    /// <summary>A relaxed face as the lower camera sees it: jaw and mouth read well above zero, and the lids differ a little.</summary>
    private static float[] Rest() => With(new float[52], (EyeBlinkL, 0.10f), (EyeBlinkR, 0.18f), (JawOpen, 0.27f), (MouthSmileL, 0.10f),
        (MouthSmileR, 0.12f), (MouthPucker, 0.20f), (MouthRollLower, 0.30f), (MouthClose, 0.22f), (MouthLeft, 0.05f));

    // ---- Packets ----

    private static byte[] Packet(bool header, int body, long faceTs = 5_000_000_000, long headerTs = 7_000_000_000, int padding = 0)
    {
        int start = header ? 16 : 0;
        var bytes = new byte[start + body + padding];
        if (header)
        {
            bytes[1] = 0x33;
            bytes[2] = 2;
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(8), headerTs);
        }
        int weights = start;
        if (body != 288)
        {
            BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(start), faceTs);
            weights += 8;
        }
        for (int i = 0; i < 72; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(weights + i * 4), (i + 1) / 100f);
        return bytes;
    }

    [Theory]
    [InlineData(true, 892, 4, 5_000_000_000)]
    [InlineData(true, 892, 0, 5_000_000_000)]
    [InlineData(false, 892, 0, 5_000_000_000)]
    [InlineData(true, 296, 0, 5_000_000_000)]
    [InlineData(true, 296, 4, 5_000_000_000)]
    [InlineData(false, 296, 0, 5_000_000_000)]
    [InlineData(true, 288, 0, 7_000_000_000)]
    [InlineData(true, 288, 4, 7_000_000_000)]
    [InlineData(false, 288, 0, 0)]
    public void AllSeventyTwoWeightsAreDecodedFromEveryLayout(bool header, int body, int padding, long expectedTimestamp)
    {
        var protocol = header ? WireProtocolKind.StreamingHeader16 : WireProtocolKind.StreamingBodyOnly;
        byte[] packet = Packet(header, body, padding: padding);
        var frame = new PicoTrackingFrame();
        frame.EmotionProb[3] = frame.LaughingProb = 9; // left over from an earlier frame
        Assert.True(PicoPacketDecoder.TryDecode(protocol, packet, frame, acceptCompact: true));
        Assert.Equal(Enumerable.Range(1, 52).Select(i => i / 100f), frame.Shapes);
        Assert.Equal(Enumerable.Range(53, 20).Select(i => i / 100f), frame.ExtraVisemes);
        Assert.Equal((0f, 0f), (frame.LaughingProb, frame.EmotionProb[3]));
        // Without any clock in the packet, the time of arrival is used.
        if (expectedTimestamp == 0) Assert.InRange(frame.FaceTimestamp, 1, long.MaxValue);
        else Assert.Equal(expectedTimestamp, frame.FaceTimestamp);

        // Space Pro keeps accepting only what v1.4.1 accepted.
        Assert.Equal(body == 892, PicoPacketDecoder.TryDecode(protocol, packet, new PicoTrackingFrame()));

        // Studio reads the same packets.
        Assert.True(CalibrationProtocolDecoder.TryDecodeDatagram(header ? 29765 : 29763, packet, 1, "peer:0", out var record, acceptCompact: true));
        Assert.Equal(frame.Shapes, record!.Body.Shapes);
        Assert.Equal(frame.ExtraVisemes, record.Body.ExtraVisemes);
    }

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(1, 2, 513)]
    [InlineData(255, 255, 65535)]
    public void HeaderVersionIsALittleEndian16BitNumber(byte low, byte high, int expected)
    {
        byte[] packet = Packet(true, 892, padding: 4);
        (packet[6], packet[7]) = (low, high);
        foreach (bool pico4Pro in new[] { true, false })
        {
            var frame = new PicoTrackingFrame();
            Assert.True(PicoPacketDecoder.TryDecode(WireProtocolKind.StreamingHeader16, packet, frame, acceptCompact: pico4Pro));
            Assert.Equal(expected, frame.HeaderVersion);
            Assert.Equal((5_000_000_000, 7_000_000_000), (frame.FaceTimestamp, frame.HeaderTimestamp));
            Assert.True(CalibrationProtocolDecoder.TryDecodeDatagram(29765, packet, 1, "peer:0", out var record, acceptCompact: pico4Pro));
            Assert.Equal(expected, record!.Header!.Version);
        }

        // Diagnostics only: the tracked face is the same whatever the version says.
        byte[] v1 = Packet(true, 892, padding: 4);
        v1[6] = 1;
        Assert.True(StreamingHeader16Decoder.TryDecode(packet, out var changed) && StreamingHeader16Decoder.TryDecode(v1, out var plain)
            && changed!.Shapes.SequenceEqual(plain!.Shapes));
        Assert.Equal(0, Decode(Packet(false, 892)).HeaderVersion);

        static PicoTrackingFrame Decode(byte[] body)
        {
            Assert.True(StreamingBodyOnlyDecoder.TryDecode(body, out var frame));
            return frame!;
        }
    }

    [Fact]
    public void NoLengthReadsOutOfBounds()
    {
        var frame = new PicoTrackingFrame();
        var accepted = new List<int>();
        foreach (var protocol in new[] { WireProtocolKind.StreamingHeader16, WireProtocolKind.StreamingBodyOnly })
            for (int length = 0; length <= 1000; length++)
            {
                var bytes = new byte[length];
                if (length > 2 && protocol == WireProtocolKind.StreamingHeader16) bytes[2] = 2;
                if (PicoPacketDecoder.TryDecode(protocol, bytes, frame, acceptCompact: true) && length < 908)
                    accepted.Add(length);
                Assert.False(frame.HasValidShapes); // All zero is "no face", not a neutral one.
            }
        Assert.Equal([304, 308, 312, 316, 288, 296, 892], accepted);
        byte[] wrongType = Packet(true, 892);
        wrongType[2] = 1;
        Assert.False(PicoPacketDecoder.TryDecode(WireProtocolKind.StreamingHeader16, wrongType, frame, acceptCompact: true));
        byte[] broken = Packet(true, 892);
        BinaryPrimitives.WriteSingleLittleEndian(broken.AsSpan(24), float.NaN);
        Assert.True(PicoPacketDecoder.TryDecode(WireProtocolKind.StreamingHeader16, broken, frame, acceptCompact: true));
        Assert.False(frame.HasValidShapes);
    }

    [Theory]
    [InlineData(892)]
    [InlineData(288)]
    public void DecodingAndProcessingAStreamAllocatesNothing(int body)
    {
        var rig = new Rig(P4p);
        byte[] packet = Packet(true, body);
        int clock = body == 288 ? 8 : 16;
        var frame = new PicoTrackingFrame();
        long timestamp = 1_000_000_000;
        void Run(int frames)
        {
            for (int i = 0; i < frames; i++)
            {
                BinaryPrimitives.WriteInt64LittleEndian(packet.AsSpan(clock), timestamp += 11_111_111);
                if (!PicoPacketDecoder.TryDecode(WireProtocolKind.StreamingHeader16, packet, frame, acceptCompact: true)
                    || !rig.Pipeline.ProcessFrame(frame, 6, null, rig.Out)) throw new InvalidOperationException();
            }
        }
        Run(600);
        long before = GC.GetAllocatedBytesForCurrentThread();
        Run(1800);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public async Task ReceiverReusesItsFramesAndAcceptsCompactPackets()
    {
        using var receiver = new UdpStreamingReceiver(new UdpReceiverOptions { Header16Port = 0, EnableBodyOnly = false, AcceptCompactPackets = true });
        Assert.True(receiver.Start());
        using var sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var target = new IPEndPoint(IPAddress.Loopback, receiver.BoundHeader16Port);
        var seen = new HashSet<PicoTrackingFrame>(ReferenceEqualityComparer.Instance);
        for (int i = 1; i <= 60; i++)
        {
            byte[] packet = Packet(true, i % 2 == 0 ? 288 : 892, faceTs: i * 11_000_000L, headerTs: i * 11_000_000L);
            await sender.SendAsync(packet, packet.Length, target);
            PicoTrackingFrame? frame = null;
            var wait = Stopwatch.StartNew();
            while (!receiver.TryTakeLatestFrame(out frame) && wait.ElapsedMilliseconds < 2000) await Task.Delay(1);
            Assert.Equal(i * 11_000_000L, frame!.FaceTimestamp);
            seen.Add(frame);
            receiver.Recycle(frame);
        }
        Assert.InRange(seen.Count, 1, 3);
    }

    // ---- Session ----

    [Theory]
    [InlineData(72, 1)]
    [InlineData(90, 1)]
    [InlineData(90, 1000)]
    public void SessionLocksWithinThreeSecondsAtEitherCadence(int hz, int unit)
    {
        // The last case counts in microseconds. The frame clock must notice that instead of freezing.
        var rig = new Rig(P4p);
        long step = 1_000_000_000L / hz, source = 100_000_000_000L, ticks = 1;
        double locked = -1;
        for (int i = 0; i < hz * 3; i++)
        {
            var frame = new PicoTrackingFrame
            {
                Protocol = WireProtocolKind.StreamingHeader16, FaceTimestamp = (source += step) / unit,
                ReceivedStopwatchTicks = ticks += Stopwatch.Frequency / hz, Shapes = Rest()
            };
            Assert.True(rig.Pipeline.ProcessFrame(frame, 6, null, rig.Out));
            Assert.Equal(1.0 / hz, rig.Pipeline.LastDeltaSeconds, i == 0 ? 0.003 : 1e-4);
            var session = rig.Pipeline.Session;
            if (locked < 0 && session is { FaceLocked: true, BlinkLocked: true, CenterLocked: true }) locked = (i + 1) / (double)hz;
        }
        Assert.InRange(locked, 1.0, 3.0);
    }

    [Fact]
    public void SpaceProTrustsItsVerifiedClock()
    {
        // The unit check belongs to PICO 4 Pro. Space Pro frames that arrive bunched up keep their v1.4 timing.
        Assert.Equal(0.0002, PicoTrackingFrame.SecondsBetween(200_000, 0.011, Psp.SourceClockIsNanoseconds), 9);
        Assert.Equal(0.011, PicoTrackingFrame.SecondsBetween(11_000, 0.011, P4p.SourceClockIsNanoseconds), 9);
        Assert.Equal(0.4, PicoTrackingFrame.SecondsBetween(11_000_000, 0.4, true), 9);
    }

    [Fact]
    public void RestingJawMouthAndUnevenLidsReadAsNeutral()
    {
        var p4p = new Rig(P4p).Settle();
        foreach (var shape in new[] { JawOpen, MouthSmileL, MouthSmileR, MouthPucker, MouthRollLower, MouthClose, MouthLeft })
            Assert.Equal(0f, p4p[shape], 0.001f);
        Assert.Equal(1f, p4p.L.Openness, 0.001f);
        Assert.Equal(1f, p4p.R.Openness, 0.001f);
        // The Space Pro gates treat a jaw this high as speech and these lids as a wink, so they never learn it.
        var psp = new Rig(Psp).Settle(With(Rest(), (JawOpen, 0.30f)));
        Assert.False(psp.Pipeline.Session.FaceLocked || psp.Pipeline.Session.BlinkLocked);
    }

    // ---- Eyes ----

    [Fact]
    public void AWinkKeepsTheOtherEyeOpenAndOnTarget()
    {
        foreach (bool left in new[] { true, false })
        {
            var rig = new Rig(P4p).Settle();
            // The closing eye loses its pupil and reports a hard look down and outward.
            var wink = left
                ? With(Rest(), (EyeBlinkL, 0.95f), (EyeLookDownL, 0.8f), (EyeLookOutL, 0.7f))
                : With(Rest(), (EyeBlinkR, 0.95f), (EyeLookDownR, 0.8f), (EyeLookOutR, 0.7f));
            rig.Feed(wink, 30);
            var (closed, open) = left ? (rig.L, rig.R) : (rig.R, rig.L);
            Assert.Equal(0f, closed.Openness, 0.01f);
            Assert.Equal(1f, open.Openness, 0.01f);
            Assert.Equal(0f, open.GazeX, 0.02f);
            Assert.Equal(0f, open.GazeY, 0.02f);
            Assert.Equal(open.GazeX, closed.GazeX, 0.02f);
        }
    }

    [Fact]
    public void HandoverDependsOnTheDifferenceBetweenTheLids()
    {
        (float, float) Follow(float leftOpen, float rightOpen)
        {
            float lx = 0.2f, ly = 0, rx = -0.2f, ry = 0;
            EyeResolver.FollowOpenEye(ref lx, ref ly, ref rx, ref ry, leftOpen, rightOpen);
            return (lx, rx);
        }
        Assert.Equal((0.2f, -0.2f), Follow(1, 1));
        Assert.Equal((0.2f, -0.2f), Follow(0, 0));
        Assert.Equal((0.2f, -0.2f), Follow(0.5f, 1)); // half closed is still visible
        Assert.Equal((-0.2f, -0.2f), Follow(0, 1));
        Assert.Equal((0.2f, 0.2f), Follow(1, 0));
        var (l, r) = Follow(0.275f, 1);
        Assert.Equal(0f, l, 4);
        Assert.Equal(-0.2f, r);
    }

    [Fact]
    public void LidsMoveIndependentlyAndHalfOpenEyesAreNotHeldAsAWink()
    {
        var rig = new Rig(P4p).Settle();
        rig.Feed(With(Rest(), (EyeBlinkL, 0.50f)), 30);
        Assert.InRange(rig.L.Openness, 0.35f, 0.60f);
        Assert.Equal(1f, rig.R.Openness, 0.01f);

        // Wink, then rest both eyes half closed for a second.
        static float AfterWink(HeadsetProfile headset)
        {
            var rest = With(Rest(), (EyeBlinkL, 0.12f), (EyeBlinkR, 0.12f), (JawOpen, 0.1f));
            var r = new Rig(headset).Settle(rest);
            r.Feed(With(rest, (EyeBlinkL, 0.95f)), 20);
            r.Feed(With(rest, (EyeBlinkL, 0.52f), (EyeBlinkR, 0.52f)), 90);
            return MathF.Abs(r.L.Openness - r.R.Openness);
        }
        Assert.Equal(0f, AfterWink(P4p), 0.02f);
        Assert.True(AfterWink(Psp) > 0.9f); // Space Pro has to assume its known collapse here.
    }

    [Fact]
    public void ABriefCollapseDuringAWinkIsStillBridged()
    {
        var rest = With(Rest(), (EyeBlinkL, 0.12f), (EyeBlinkR, 0.12f));
        var rig = new Rig(P4p).Settle(rest).Feed(With(rest, (EyeBlinkL, 0.95f)), 20);
        rig.Feed(With(rest, (EyeBlinkL, 0.52f), (EyeBlinkR, 0.52f)), 12);
        Assert.True(rig.L.Openness < 0.05f && rig.R.Openness > 0.95f);
    }

    private static float Vergence(HeadsetProfile headset)
    {
        var rest = With(Rest(), (EyeBlinkL, 0.12f), (EyeBlinkR, 0.12f), (JawOpen, 0.1f));
        var rig = new Rig(headset).Settle(rest);
        rig.Feed(With(rest, (EyeLookInL, 0.2f), (EyeLookInR, 0.2f)), 60);
        return (rig.L.GazeX - rig.R.GazeX) / (0.4f * rig.Pipeline.Config.Eye.GazeGainX);
    }

    [Fact]
    public void NaturalConvergenceSurvives()
    {
        Assert.InRange(Vergence(P4p), 0.85f, 0.95f);
        Assert.InRange(Vergence(Psp), 0.2f, 0.5f);
    }

    private static (int Frames, float Peak) Saccade(HeadsetProfile headset)
    {
        var rest = With(Rest(), (EyeBlinkL, 0.12f), (EyeBlinkR, 0.12f), (JawOpen, 0.1f));
        var rig = new Rig(headset).Settle(rest);
        var look = With(rest, (EyeLookInL, 0.4f), (EyeLookOutR, 0.4f));
        float target = 0.4f * rig.Pipeline.Config.Eye.GazeGainX, peak = 0;
        int frames = 0;
        for (int i = 1; i <= 60; i++)
        {
            float x = rig.Feed(look).L.GazeX;
            peak = MathF.Max(peak, x);
            if (frames == 0 && x >= 0.9f * target) frames = i;
        }
        return (frames, peak / target);
    }

    [Fact]
    public void GazeIsFasterThanOnSpaceProAndNeverOvershoots()
    {
        var (p4p, psp) = (Saccade(P4p), Saccade(Psp));
        Assert.True(p4p.Frames < psp.Frames, $"{p4p.Frames} vs {psp.Frames} frames");
        Assert.InRange(p4p.Peak, 0.98f, 1.0001f);
    }

    [Fact]
    public void ABigSmileIsCorrectedGentlyAndARealBlinkStillCloses()
    {
        float Gain(HeadsetProfile headset)
        {
            var rest = With(Rest(), (EyeBlinkL, 0.12f), (EyeBlinkR, 0.12f), (JawOpen, 0.1f));
            var smile = With(rest, (MouthSmileL, 0.9f), (MouthSmileR, 0.9f), (EyeBlinkL, 0.42f), (EyeBlinkR, 0.42f));
            var plain = headset.CreateDefault();
            plain.SmileBlinkCompensation = false;
            var on = new Rig(headset).Settle(rest).Feed(smile, 60);
            var off = new Rig(headset, plain).Settle(rest).Feed(smile, 60);
            float gain = on.L.Openness - off.L.Openness;
            Assert.Equal(0f, on.Feed(With(smile, (EyeBlinkL, 0.95f), (EyeBlinkR, 0.95f)), 10).L.Openness, 0.001f);
            Assert.Equal(0f, on[EyeWideL]);
            return gain;
        }
        float p4p = Gain(P4p), psp = Gain(Psp);
        Assert.InRange(p4p, 0.03f, 0.15f);
        Assert.True(psp > 2 * p4p);
    }

    // ---- Lower face ----

    [Fact]
    public void ExpressionsReachFullRangeEvenlyAndSidewaysMouthNeverShowsBothSides()
    {
        var rig = new Rig(P4p).Settle();
        void Peak(float min, params (PicoShape Shape, float Value)[] pose)
        {
            rig.Feed(With(Rest(), pose), 45);
            foreach (var (shape, _) in pose) Assert.InRange(rig[shape], min, 1f);
            rig.Feed(Rest(), 60);
            foreach (var (shape, _) in pose) Assert.Equal(0f, rig[shape], 0.01f);
        }
        Peak(0.85f, (MouthSmileL, 0.75f), (MouthSmileR, 0.75f));
        Peak(0.75f, (JawOpen, 0.85f));
        Peak(0.75f, (MouthPucker, 0.75f));
        Peak(0.80f, (CheekPuff, 0.65f));
        Peak(0.70f, (MouthFunnel, 0.65f));

        rig.Feed(With(Rest(), (MouthSmileL, 0.6f), (MouthSmileR, 0.6f)), 45);
        Assert.Equal(rig[MouthSmileL], rig[MouthSmileR], 0.03f);
        for (int i = 0; i < 120; i++)
        {
            float side = MathF.Sin(i * 0.15f);
            rig.Feed(With(Rest(), (MouthLeft, 0.05f + 0.5f * MathF.Max(0, side) + 0.1f), (MouthRight, 0.5f * MathF.Max(0, -side) + 0.1f)));
            Assert.True(rig[MouthLeft] == 0 || rig[MouthRight] == 0);
        }
    }

    [Fact]
    public void AFlickeringTongueBecomesContinuous()
    {
        var rig = new Rig(P4p).Settle();
        float previous = 0, step = 0, low = 1;
        for (int i = 0; i < 90; i++)
        {
            float value = rig.Feed(With(Rest(), (TongueOut, i % 15 < 3 && i > 15 ? 0f : 1f)))[TongueOut];
            step = MathF.Max(step, MathF.Abs(value - previous));
            if (i > 20) low = MathF.Min(low, value);
            previous = value;
        }
        Assert.InRange(step, 0f, 0.3f);
        Assert.True(low > 0.9f);
    }

    // ---- Save and lock ----

    [Fact]
    public void LockedPersonalProfileMatchesTheAutoSession()
    {
        string root = Directory.CreateTempSubdirectory("p4p-lock-").FullName;
        try
        {
            var auto = new Rig(P4p).Feed(Rest(), 700);
            new SessionSnapshotWriter(root, P4p).Observe(auto.Pipeline.Session, CalibrationMode.Auto, 0);
            var config = new LiveConfigService(root, StudioProfile.Pico4Pro);
            var locker = new CalibrationLockService(config, root);
            Assert.Equal(new LockResult(true, true, "vrcft"), locker.Lock(locker.Choose(null, false, true, DateTime.UtcNow)));
            Assert.False(File.Exists(Path.Combine(root, "PicoSpaceProConfig.json")));

            var saved = ConfigPresets.Load(File.ReadAllText(Path.Combine(root, "Pico4ProConfig.json")), out var warnings, P4p);
            Assert.Empty(warnings);
            Assert.Equal((CalibrationMode.Personal, "P4pCalibrated", false, false), (saved.CalibrationMode, saved.Preset, saved.AutoEye, saved.AutoFace));
            Assert.Equal((0.12f, true), (saved.Eye.Conjugate.ConjugateWeightX, saved.Eye.Conjugate.FollowOpenEye));
            var personal = new Rig(P4p, saved).Feed(Rest(), 60);
            for (int i = 0; i < 360; i++)
            {
                float wave = 0.5f - 0.5f * MathF.Cos(i * 0.07f);
                var pose = With(Rest(), (MouthSmileL, 0.10f + 0.7f * wave), (MouthSmileR, 0.12f + 0.5f * wave), (JawOpen, 0.27f + 0.5f * wave),
                    (MouthFunnel, 0.6f * wave), (CheekPuff, 0.5f * wave), (EyeSquintL, 0.3f * wave), (BrowInnerUp, 0.4f * wave),
                    (EyeLookUpL, i < 180 ? 0.4f * wave : 0), (EyeLookUpR, i < 180 ? 0.4f * wave : 0),
                    (EyeLookDownL, i < 180 ? 0 : 0.4f * wave), (EyeLookDownR, i < 180 ? 0 : 0.4f * wave),
                    (EyeBlinkL, 0.10f + 0.8f * wave), (TongueOut, i > 250 ? 0.9f : 0));
                auto.Feed(pose);
                personal.Feed(pose);
                for (int c = 0; c < 52; c++) Assert.Equal(auto.Out.ProcessedPicoShapes[c], personal.Out.ProcessedPicoShapes[c], 0.002f);
                foreach (var (a, b) in new[] { (auto.L, personal.L), (auto.R, personal.R) })
                {
                    Assert.Equal(a.GazeX, b.GazeX, 0.002f);
                    Assert.Equal(a.GazeY, b.GazeY, 0.002f);
                    Assert.Equal(a.Openness, b.Openness, 0.002f);
                }
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void AutoEyeAndAutoFaceSwitchIndependently()
    {
        var rig = new Rig(P4p).Settle();
        var config = P4p.CreateDefault();
        config.AutoEye = false;
        rig.Pipeline.ApplyConfig(config);
        Assert.True(rig.Pipeline.Session.FaceLocked);
        Assert.False(rig.Pipeline.Session.BlinkLocked);
        config = P4p.CreateDefault();
        config.AutoFace = false;
        rig.Pipeline.ApplyConfig(config);
        rig.Settle();
        Assert.False(rig.Pipeline.Session.FaceLocked);
        Assert.True(rig.Pipeline.Session.BlinkLocked && rig.Pipeline.Session.CenterLocked);
    }
}
