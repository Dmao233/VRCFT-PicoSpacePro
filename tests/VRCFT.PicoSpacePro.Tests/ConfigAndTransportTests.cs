using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using VRCFaceTracking.Core.Params.Expressions;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;
using VRCFT.PicoSpacePro.Sdk;
using VRCFT.PicoSpacePro.Transport;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class ConfigAndTransportTests
{
    [Fact]
    public void LiveConfigManager_HotReloadsValidJson_AndKeepsLastGoodOnInvalidJson()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "psp_cfg_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string cfgPath = Path.Combine(tempDir, "PicoSpaceProConfig.json");

        try
        {
            PicoSpaceProConfig initial = ConfigPresets.CreatePspDefault();
            initial.Eye.GazeGainX = 1.2f;
            File.WriteAllText(cfgPath, JsonSerializer.Serialize(initial, PicoSpaceProConfig.SerializerOptions));

            using var mgr = new LiveConfigManager(cfgPath, debounceMs: 50);
            Assert.True(mgr.LoadOrInitialize());
            Assert.Equal(1.2f, mgr.Current.Eye.GazeGainX, precision: 4);

            // Valid reload
            initial.Eye.GazeGainX = 1.45f;
            File.WriteAllText(cfgPath, JsonSerializer.Serialize(initial, PicoSpaceProConfig.SerializerOptions));
            Assert.True(mgr.TryReloadNow());
            Assert.Equal(1.45f, mgr.Current.Eye.GazeGainX, precision: 4);

            // Corrupt JSON must fail cleanly and retain 1.45f
            File.WriteAllText(cfgPath, "{ \"Eye\": { \"GazeGainX\": NOT_VALID_JSON ");
            Assert.False(mgr.TryReloadNow());
            Assert.Equal(1.45f, mgr.Current.Eye.GazeGainX, precision: 4);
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
    public void ConfigValidation_SanitizesOutOfRangeAndUnknownChannels()
    {
        var cfg = new PicoSpaceProConfig
        {
            CalibrationMode = CalibrationMode.Personal,
            Eye = new EyeConfig { GazeGainX = 99f, OpennessGamma = float.NaN },
            Channels = new Dictionary<string, ChannelCurveConfig>
            {
                ["UnknownShapeXYZ"] = new() { Gain = 2f },
                ["JawOpen"] = new() { Gain = 10f, Min = 0.8f, Max = 0.2f }
            }
        };

        List<string> warnings = cfg.ValidateAndSanitize();

        Assert.NotEmpty(warnings);
        Assert.Equal(4.0f, cfg.Eye.GazeGainX);
        Assert.Equal(1.0f, cfg.Eye.OpennessGamma);
        Assert.False(cfg.Channels.ContainsKey("UnknownShapeXYZ"));
        Assert.Equal(5.0f, cfg.Channels["JawOpen"].Gain);
        Assert.Equal(0.2f, cfg.Channels["JawOpen"].Min);
        Assert.Equal(0.8f, cfg.Channels["JawOpen"].Max);
    }

    [Fact]
    public async Task ExternalTongueReceiver_DecodesTjr1AndTjr2_OverLoopback()
    {
        using var receiver = new ExternalTongueReceiver(port: 0, timeoutMs: 500);
        Assert.True(receiver.Start());

        using var sender = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var target = new IPEndPoint(IPAddress.Loopback, receiver.BoundPort);

        // Send TJR2 (80 bytes)
        byte[] tjr2 = new byte[ExternalTongueReceiver.Tjr2Length];
        "TJR2"u8.CopyTo(tjr2.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(tjr2.AsSpan(4, 4), 2u);
        BinaryPrimitives.WriteInt64LittleEndian(tjr2.AsSpan(8, 8), 555_000L);
        BinaryPrimitives.WriteSingleLittleEndian(tjr2.AsSpan(16, 4), 0.95f); // confidence
        BinaryPrimitives.WriteSingleLittleEndian(tjr2.AsSpan(20, 4), 0.85f); // out
        BinaryPrimitives.WriteSingleLittleEndian(tjr2.AsSpan(24, 4), 0.70f); // left
        BinaryPrimitives.WriteSingleLittleEndian(tjr2.AsSpan(28, 4), 0.00f); // right
        BinaryPrimitives.WriteSingleLittleEndian(tjr2.AsSpan(32, 4), 0.40f); // up
        BinaryPrimitives.WriteSingleLittleEndian(tjr2.AsSpan(36, 4), 0.00f); // down
        BinaryPrimitives.WriteSingleLittleEndian(tjr2.AsSpan(40, 4), 0.60f); // roll
        BinaryPrimitives.WriteSingleLittleEndian(tjr2.AsSpan(48, 4), 0.50f); // curlUp

        await sender.SendAsync(tjr2, tjr2.Length, target);

        ExternalTongueSnapshot snap = default;
        bool got = false;
        for (int i = 0; i < 40; i++)
        {
            if (receiver.TryGetFreshSnapshot(out snap))
            {
                got = true;
                break;
            }

            await Task.Delay(15);
        }

        Assert.True(got);
        Assert.True(snap.HasExtendedShapes);
        Assert.Equal(0.85f, snap.TongueOut, precision: 4);
        Assert.Equal(0.70f, snap.TongueLeft, precision: 4);
        Assert.Equal(0.60f, snap.TongueRoll, precision: 4);
        Assert.Equal(0.50f, snap.TongueCurlUp, precision: 4);

        // Verify pipeline overlays directional tongue onto UnifiedShapes
        var pipeline = new PspSignalPipeline(ConfigPresets.CreatePspDefault());
        ProcessedTrackingResult result = pipeline.Process(new float[PicoShapeConstants.ShapeCount], 1f / 90f, 6, snap);

        Assert.True(result.HasExternalTongue);
        Assert.True(result.HasExternalExtendedTongue);
        Assert.Equal(0.85f, result.UnifiedShapes[(int)UnifiedExpressions.TongueOut], precision: 4);
        Assert.Equal(0.70f, result.UnifiedShapes[(int)UnifiedExpressions.TongueLeft], precision: 4);
        Assert.Equal(0.40f, result.UnifiedShapes[(int)UnifiedExpressions.TongueUp], precision: 4);
        Assert.Equal(0.60f, result.UnifiedShapes[(int)UnifiedExpressions.TongueRoll], precision: 4);
        Assert.Equal(0.50f, result.UnifiedShapes[(int)UnifiedExpressions.TongueCurlUp], precision: 4);
    }

    [Fact]
    public void ModuleIconLoader_LoadsEmbeddedPngHeader_AndSupportsDiskOverride()
    {
        List<Stream> images = ModuleIconLoader.LoadStaticImages(HeadsetProfile.PicoSpacePro);
        Assert.Single(images);

        using Stream iconStream = images[0];
        Assert.True(iconStream.CanRead);
        Assert.Equal(0, iconStream.Position);
        Assert.True(iconStream.Length > 1000);

        byte[] header = new byte[4];
        int read = iconStream.Read(header, 0, header.Length);
        Assert.Equal(4, read);
        Assert.Equal([0x89, 0x50, 0x4E, 0x47], header);

        // Verify optional disk override under <moduleDir>/Assets/space-pro-hmd.png
        string tempDir = Path.Combine(Path.GetTempPath(), "psp_icon_test_" + Guid.NewGuid().ToString("N"));
        string assetsDir = Path.Combine(tempDir, "Assets");
        Directory.CreateDirectory(assetsDir);
        try
        {
            byte[] customPng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x42, 0x43];
            File.WriteAllBytes(Path.Combine(assetsDir, "space-pro-hmd.png"), customPng);

            using Stream? overrideStream = ModuleIconLoader.LoadIconStream(HeadsetProfile.PicoSpacePro, tempDir);
            Assert.NotNull(overrideStream);
            Assert.Equal(customPng.Length, overrideStream!.Length);
            Assert.Equal(0, overrideStream.Position);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
