using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PspReplayCalibrator;
using VRCFT.PicoSpacePro.CalibrationStudio.Core;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Protocol;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class CalibrationStudioTests
{
    [Fact]
    public void PicoShapeNames_MatchCorePicoShapeEnumOrderExactly()
    {
        Assert.Equal(PicoShapeConstants.ShapeCount, CalibrationConstants.PicoShapeNames.Length);
        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            Assert.Equal(((PicoShape)i).ToString(), CalibrationConstants.PicoShapeNames[i]);
        }
    }

    [Fact]
    public void StreamingHeader16_912B_DecodesIdenticallyToCoreDecoder()
    {
        byte[] datagram = BuildSyntheticHeader16Datagram(length: 912, faceTs: 197_086_743_361L, transportTs: 999_888_777L);

        Assert.True(StreamingHeader16Decoder.TryDecode(datagram, out PicoTrackingFrame? coreFrame));
        Assert.NotNull(coreFrame);

        Assert.True(CalibrationProtocolDecoder.TryDecodeDatagram(
            CalibrationConstants.PrimaryPort,
            datagram,
            recvMonoSec: 12.345,
            senderTag: "loopback:54321",
            out CalibrationPacketRecord? studioRec));
        Assert.NotNull(studioRec);

        Assert.Equal("StreamingHeader16", studioRec!.Format);
        Assert.Equal(912, studioRec.Length);
        Assert.NotNull(studioRec.Header);
        Assert.Equal(coreFrame!.HeaderTrackingType, studioRec.Header!.TrackingType);
        Assert.Equal(coreFrame.HeaderVersion, studioRec.Header.Version);
        Assert.Equal(coreFrame.HeaderTimestamp, studioRec.Header.TransportTimestamp);
        Assert.Equal(coreFrame.FaceTimestamp, studioRec.Body.FaceTimestamp);
        Assert.Equal(coreFrame.LaughingProb, studioRec.Body.Laughing);

        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            Assert.Equal(coreFrame.Shapes[i], studioRec.Body.Shapes[i]);
        }

        for (int i = 0; i < PicoShapeConstants.ExtraVisemeCount; i++)
        {
            Assert.Equal(coreFrame.ExtraVisemes[i], studioRec.Body.ExtraVisemes[i]);
        }

        // Non-face trackingType must be rejected identically
        datagram[2] = 1;
        Assert.False(StreamingHeader16Decoder.TryDecode(datagram, out _));
        Assert.False(CalibrationProtocolDecoder.TryDecodeDatagram(29765, datagram, 1.0, "loopback:1", out _));
    }

    [Fact]
    public void StreamingBodyOnly_892B_DecodesIdenticallyToCoreDecoder()
    {
        byte[] body = BuildSyntheticBody(faceTs: 424_242_424_242L);

        Assert.True(StreamingBodyOnlyDecoder.TryDecode(body, out PicoTrackingFrame? coreFrame));
        Assert.NotNull(coreFrame);

        Assert.True(CalibrationProtocolDecoder.TryDecodeDatagram(
            CalibrationConstants.LegacyPort,
            body,
            recvMonoSec: 5.5,
            senderTag: "loopback:50000",
            out CalibrationPacketRecord? studioRec));
        Assert.NotNull(studioRec);

        Assert.Equal("StreamingBodyOnly", studioRec!.Format);
        Assert.Null(studioRec.Header);
        Assert.Equal(coreFrame!.FaceTimestamp, studioRec.Body.FaceTimestamp);
        Assert.Equal(coreFrame.LaughingProb, studioRec.Body.Laughing);
        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            Assert.Equal(coreFrame.Shapes[i], studioRec.Body.Shapes[i]);
        }
    }

    [Fact]
    public void MarcoHeartbeat_DetectsCleanly()
    {
        Assert.True(CalibrationProtocolDecoder.IsMarcoHeartbeat("MARCO"u8));
        Assert.True(CalibrationProtocolDecoder.IsMarcoHeartbeat("MARCO\0"u8));
        Assert.False(CalibrationProtocolDecoder.IsMarcoHeartbeat("MARCO!"u8));
        Assert.False(CalibrationProtocolDecoder.IsMarcoHeartbeat("MARC"u8));
        Assert.False(CalibrationProtocolDecoder.IsMarcoHeartbeat("POLO"u8));
        Assert.False(CalibrationProtocolDecoder.IsMarcoHeartbeat(ReadOnlySpan<byte>.Empty));
    }

    [Fact]
    public void SanitizeSender_NeverLeaksIpAddresses()
    {
        string v4Loopback = CalibrationProtocolDecoder.SanitizeSender(new IPEndPoint(IPAddress.Loopback, 51234));
        string v6Loopback = CalibrationProtocolDecoder.SanitizeSender(new IPEndPoint(IPAddress.IPv6Loopback, 51235));
        string lanPeer = CalibrationProtocolDecoder.SanitizeSender(new IPEndPoint(IPAddress.Parse("192.168.50.99"), 60001));
        string publicPeer = CalibrationProtocolDecoder.SanitizeSender(new IPEndPoint(IPAddress.Parse("203.0.113.42"), 60002));
        string nullPeer = CalibrationProtocolDecoder.SanitizeSender(null);

        Assert.Equal("loopback:51234", v4Loopback);
        Assert.Equal("loopback:51235", v6Loopback);
        Assert.Equal("peer:60001", lanPeer);
        Assert.Equal("peer:60002", publicPeer);
        Assert.Equal("peer:0", nullPeer);

        Assert.DoesNotContain("127.0.0.1", v4Loopback);
        Assert.DoesNotContain("192.168", lanPeer);
        Assert.DoesNotContain("203.0.113", publicPeer);
    }

    [Fact]
    public void CaptureEngine_AndWriter_EndToEndCompatibleWithReplayAnalyzerAndAutoZip()
    {
        var engine = new CalibrationEngine(prepDurationSec: 1.5, holdDurationSec: 3.5);
        double now = 10.0;
        long faceTs = 197_086_743_361L;

        engine.StartCapture(now);
        Assert.Equal(CaptureMode.Prep, engine.Mode);

        // Simulate all 10 stages with a redo on stage 1
        bool redidStage1 = false;
        for (int step = 0; step < 10; step++)
        {
            // Prep phase: packets ingested during Prep are NOT recorded
            now += 0.5;
            engine.Tick(now);
            engine.IngestLivePacket(MakePacket(now, faceTs, step));
            faceTs += 11_111_111L;

            // Advance into Recording
            now += 1.1;
            CalibrationTickState recStart = engine.Tick(now);
            Assert.Equal(CaptureMode.Recording, recStart.Mode);

            if (step == 1 && !redidStage1)
            {
                // Ingest 2 frames then redo step 1
                engine.IngestLivePacket(MakePacket(now, faceTs, step));
                engine.RedoCurrentStage(now);
                Assert.Equal(CaptureMode.Prep, engine.Mode);
                redidStage1 = true;
                step--;
                continue;
            }

            // Record 12 frames per stage
            for (int f = 0; f < 12; f++)
            {
                now += 0.25;
                engine.IngestLivePacket(MakePacket(now, faceTs, step));
                faceTs += 11_111_111L;
            }

            // Complete hold phase
            now += 0.6;
            CalibrationTickState doneTick = engine.Tick(now);
            if (step == 9)
            {
                Assert.True(doneTick.JustCompleted);
                Assert.Equal(CaptureMode.Completed, doneTick.Mode);
            }
        }

        Assert.Equal(120, engine.GetTotalCapturedFrames());

        string tempDir = Path.Combine(Path.GetTempPath(), $"psp_studio_test_{Guid.NewGuid():N}");
        try
        {
            CalibrationBundleResult bundle = CalibrationCaptureWriter.WriteAndPack(
                tempDir,
                engine.GetStageRecordsSnapshot(),
                userNote: "PICO Connect 20.6.7 TMP test",
                timestampLocal: new DateTimeOffset(2026, 12, 21, 23, 30, 0, TimeSpan.FromHours(8)));

            Assert.True(File.Exists(bundle.JsonlPath));
            Assert.True(File.Exists(bundle.SummaryPath));
            Assert.True(File.Exists(bundle.ReportPath));
            Assert.True(File.Exists(bundle.ZipPath));
            Assert.Equal(120, bundle.TotalFrames);

            // 1. Parse JSONL through PspReplayCalibrator's JsonlCaptureReader + ReplayAnalyzer
            List<CaptureFrameRecord> replayFrames = JsonlCaptureReader.ReadFile(bundle.JsonlPath);
            Assert.Equal(120, replayFrames.Count);

            ReplayReport report = ReplayAnalyzer.Analyze(replayFrames, ConfigPresets.CreatePspDefault());
            Assert.Equal(120, report.TotalFrames);
            foreach (CalibrationStageDefinition st in CalibrationConstants.CanonicalStages)
            {
                Assert.Equal(12, report.StageFrameCounts[st.Key]);
            }

            // 2. Verify summary JSON is valid and contains studio metadata
            using JsonDocument summaryDoc = JsonDocument.Parse(File.ReadAllText(bundle.SummaryPath, Encoding.UTF8));
            Assert.Equal(120, summaryDoc.RootElement.GetProperty("total_packets").GetInt32());
            Assert.Contains("PspCalibrationStudio", summaryDoc.RootElement.GetProperty("collector").GetString());

            // 3. Verify ZIP contains all 3 files cleanly
            using var zip = ZipFile.OpenRead(bundle.ZipPath);
            string[] entryNames = zip.Entries.Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(3, entryNames.Length);
            Assert.Contains(Path.GetFileName(bundle.JsonlPath), entryNames);
            Assert.Contains(Path.GetFileName(bundle.SummaryPath), entryNames);
            Assert.Contains(Path.GetFileName(bundle.ReportPath), entryNames);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void CaptureWriter_ThrowsOnZeroFrames()
    {
        var empty = new Dictionary<string, IReadOnlyList<CalibrationPacketRecord>>();
        Assert.Throws<InvalidOperationException>(() =>
            CalibrationCaptureWriter.WriteAndPack(Path.GetTempPath(), empty));
    }

    [Fact]
    public void EmbeddedWpfXaml_IsValidXml_AndAllReferencedNamesExist()
    {
        string repoRoot = FindRepoRoot();
        string xamlPath = Path.Combine(repoRoot, "tools", "PspCalibrationStudio", "UI", "MainWindow.xaml");
        string controllerPath = Path.Combine(repoRoot, "tools", "PspCalibrationStudio", "StudioController.cs");
        string icoPath = Path.Combine(repoRoot, "tools", "PspCalibrationStudio", "Assets", "app_icon.ico");
        string pngPath = Path.Combine(repoRoot, "tools", "PspCalibrationStudio", "Assets", "app_icon_512.png");

        Assert.True(File.Exists(xamlPath), $"Missing XAML at {xamlPath}");
        Assert.True(File.Exists(controllerPath), $"Missing StudioController at {controllerPath}");
        Assert.True(File.Exists(icoPath), $"Missing app_icon.ico at {icoPath}");
        Assert.True(File.Exists(pngPath), $"Missing app_icon_512.png at {pngPath}");

        XDocument doc = XDocument.Parse(File.ReadAllText(xamlPath, Encoding.UTF8));
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        HashSet<string> xamlNames = doc.Descendants()
            .Select(e => e.Attribute(xNs + "Name")?.Value)
            .Where(v => !string.IsNullOrEmpty(v))
            .ToHashSet(StringComparer.Ordinal)!;

        Assert.NotEmpty(xamlNames);

        string controllerCode = File.ReadAllText(controllerPath, Encoding.UTF8);
        MatchCollection matches = Regex.Matches(controllerCode, @"Require<[^>]+>\(""([^""]+)""\)");
        Assert.True(matches.Count >= 35, $"Expected >=35 Require<T> bindings, found {matches.Count}.");

        foreach (Match m in matches)
        {
            string ctrlName = m.Groups[1].Value;
            Assert.True(xamlNames.Contains(ctrlName), $"Control '{ctrlName}' referenced in StudioController.cs is missing from MainWindow.xaml.");
        }
    }

    [Fact]
    public void EyeTelemetrySnapshot_ComputesGazeAndEightChannelsAccurately()
    {
        float[] shapes = new float[CalibrationConstants.ShapeCount];
        shapes[CalibrationConstants.IdxEyeBlinkL] = 0.25f;
        shapes[CalibrationConstants.IdxEyeBlinkR] = 0.75f;
        shapes[CalibrationConstants.IdxEyeLookInL] = 0.60f;
        shapes[CalibrationConstants.IdxEyeLookOutR] = 0.50f;
        shapes[CalibrationConstants.IdxEyeLookUpL] = 0.40f;
        shapes[CalibrationConstants.IdxEyeLookUpR] = 0.30f;
        shapes[CalibrationConstants.IdxJawOpen] = 0.80f;
        shapes[CalibrationConstants.IdxMouthSmileL] = 0.50f;
        shapes[CalibrationConstants.IdxMouthSmileR] = 0.70f;
        shapes[CalibrationConstants.IdxMouthPucker] = 0.45f;
        shapes[CalibrationConstants.IdxCheekPuff] = 0.35f;
        shapes[CalibrationConstants.IdxTongueOut] = 0.90f;

        EyeTelemetrySnapshot snap = EyeTelemetrySnapshot.FromShapes(shapes);
        Assert.Equal(0.25f, snap.LeftBlink, 3);
        Assert.Equal(0.75f, snap.RightBlink, 3);
        Assert.Equal(0.50f, snap.EyeBlinkBar, 3);
        Assert.Equal(0.60f, snap.LeftGazeX, 3);
        Assert.Equal(0.50f, snap.RightGazeX, 3);
        Assert.Equal(0.35f, snap.EyeLookVerticalSigned, 3);
        Assert.Equal(0.80f, snap.JawOpen, 3);
        Assert.Equal(0.60f, snap.MouthSmile, 3);
        Assert.Equal(0.45f, snap.MouthPucker, 3);
        Assert.Equal(0.35f, snap.CheekPuff, 3);
        Assert.Equal(0.90f, snap.TongueOut, 3);
    }

    private static CalibrationPacketRecord MakePacket(double monoSec, long faceTs, int stageIndex)
    {
        float[] shapes = new float[CalibrationConstants.ShapeCount];
        shapes[CalibrationConstants.IdxEyeBlinkL] = stageIndex == 1 ? 0.85f : 0.12f;
        shapes[CalibrationConstants.IdxEyeBlinkR] = stageIndex == 1 ? 0.85f : 0.12f;
        shapes[CalibrationConstants.IdxJawOpen] = stageIndex == 6 ? 0.75f : 0.08f;
        shapes[CalibrationConstants.IdxMouthSmileL] = stageIndex == 7 ? 0.65f : 0.02f;
        shapes[CalibrationConstants.IdxMouthSmileR] = stageIndex == 7 ? 0.62f : 0.02f;
        shapes[CalibrationConstants.IdxTongueOut] = stageIndex == 9 ? 0.95f : 0.0f;

        var body = new PicoBodyData(
            FaceTimestamp: faceTs,
            Shapes: shapes,
            ExtraVisemes: new float[CalibrationConstants.ExtraVisemeCount],
            Validity: new float[CalibrationConstants.VideoInputValidCount],
            Laughing: 0f,
            Emotion: new float[CalibrationConstants.EmotionProbCount],
            ReservedNonZeroCount: 0);

        return new CalibrationPacketRecord(
            RecvMonoSec: monoSec,
            Port: CalibrationConstants.PrimaryPort,
            Length: 912,
            Sender: "loopback:51234",
            Format: "StreamingHeader16",
            Stage: string.Empty,
            Header: new Header16Info("00 33 02 01 00 01 01 00 00 00 00 00 00 00 00 00", 0, 0x33, 2, 1, 0, 1, 1, faceTs),
            TrailingHex: "00 00 00 00",
            Body: body);
    }

    private static byte[] BuildSyntheticHeader16Datagram(int length, long faceTs, long transportTs)
    {
        byte[] data = new byte[length];
        data[0] = 0x00;
        data[1] = 0x33;
        data[2] = 0x02; // Face tracking
        data[3] = 0x01;
        data[4] = 0x00;
        data[5] = 0x01;
        data[6] = 0x01;
        data[7] = 0x00;
        BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(8, 8), transportTs);

        byte[] body = BuildSyntheticBody(faceTs);
        Buffer.BlockCopy(body, 0, data, 16, body.Length);
        return data;
    }

    private static byte[] BuildSyntheticBody(long faceTs)
    {
        byte[] body = new byte[892];
        BinaryPrimitives.WriteInt64LittleEndian(body.AsSpan(0, 8), faceTs);
        for (int i = 0; i < 52; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(8 + (i * 4), 4), (i % 10) * 0.1f);
        }

        for (int i = 0; i < 20; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(216 + (i * 4), 4), i * 0.02f);
        }

        BinaryPrimitives.WriteSingleLittleEndian(body.AsSpan(336, 4), 0.25f);
        return body;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VRCFT-PicoSpacePro.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException($"Could not locate VRCFT-PicoSpacePro.sln above '{AppContext.BaseDirectory}'.");
    }
}
