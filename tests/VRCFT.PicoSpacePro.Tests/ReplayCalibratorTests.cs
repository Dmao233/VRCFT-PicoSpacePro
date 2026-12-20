using System.Text;
using System.Text.Json;
using PspReplayCalibrator;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Protocol;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class ReplayCalibratorTests
{
    [Fact]
    public void SyntheticTenStageJsonlReplay_ProducesStatsAndSuggestedCalibration()
    {
        var sb = new StringBuilder();
        long ts = 1_000_000L;

        void EmitStage(string stage, int count, Action<float[], int> fill)
        {
            for (int i = 0; i < count; i++)
            {
                float[] shapes = new float[PicoShapeConstants.ShapeCount];
                // Simulated PSP baseline + jitter on JawOpen and EyeBlink
                shapes[(int)PicoShape.JawOpen] = 0.05f + ((i % 2 == 0 ? 1 : -1) * 0.015f);
                shapes[(int)PicoShape.EyeBlinkL] = 0.10f;
                shapes[(int)PicoShape.EyeBlinkR] = 0.10f;
                fill(shapes, i);

                string line = JsonSerializer.Serialize(new
                {
                    face_timestamp = ts,
                    stage,
                    shapes
                });
                sb.AppendLine(line);
                ts += 11_111L;
            }
        }

        EmitStage("neutral", 40, (_, _) => { });
        EmitStage("blink_squint", 20, (s, _) =>
        {
            s[(int)PicoShape.EyeBlinkL] = 0.84f;
            s[(int)PicoShape.EyeBlinkR] = 0.84f;
        });
        EmitStage("jaw_open", 20, (s, _) => s[(int)PicoShape.JawOpen] = 0.55f);
        EmitStage("smile", 20, (s, _) =>
        {
            s[(int)PicoShape.MouthSmileL] = 0.58f;
            s[(int)PicoShape.MouthSmileR] = 0.50f;
        });
        EmitStage("tongue_misc", 20, (s, i) => s[(int)PicoShape.TongueOut] = (i % 5 == 2) ? 0f : 1f);

        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(sb.ToString()));
        List<CaptureFrameRecord> frames = JsonlCaptureReader.ReadStream(ms);

        Assert.Equal(120, frames.Count);

        ReplayReport report = ReplayAnalyzer.Analyze(frames, ConfigPresets.CreatePspDefault());
        Assert.Equal(120, report.TotalFrames);
        Assert.Equal(40, report.StageFrameCounts["neutral"]);

        ChannelStats jawStats = report.Channels.Single(c => c.Shape == PicoShape.JawOpen);
        Assert.True(jawStats.ProcessedPeak > jawStats.RawPeak, "PspDefault should boost muted JawOpen peak");

        // Auto-calibrator should suggest neutral offset + boost for JawOpen and eye openness bias for rest blink
        Assert.True(report.SuggestedConfig.Channels.ContainsKey(nameof(PicoShape.JawOpen)));
        ChannelCurveConfig suggestedJaw = report.SuggestedConfig.Channels[nameof(PicoShape.JawOpen)];
        Assert.True(suggestedJaw.Offset >= 0.04f);
        Assert.True(suggestedJaw.Gain > 1.1f);
        Assert.True(report.SuggestedConfig.Eye.BlinkOpenThreshold >= 0.10f);
        Assert.True(report.SuggestedConfig.Eye.BlinkClosedThreshold < 0.85f);

        string md = ReplayAnalyzer.FormatMarkdownSummary(report);
        Assert.Contains("JawOpen", md);
        Assert.Contains("MouthSmile", md);
    }
}
