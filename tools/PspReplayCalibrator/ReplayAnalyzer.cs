using System.Text;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;

namespace PspReplayCalibrator;

public sealed record ChannelStats(
    PicoShape Shape,
    float RawNeutralMean,
    float RawNeutralStd,
    float RawPeak,
    float ProcessedNeutralMean,
    float ProcessedNeutralStd,
    float ProcessedPeak)
{
    public float JitterReductionPct => RawNeutralStd > 1e-5f
        ? ((RawNeutralStd - ProcessedNeutralStd) / RawNeutralStd) * 100f
        : 0f;
}

public sealed record SymmetryPairStats(
    string PairName,
    float RawMeanAbsDelta,
    float ProcessedMeanAbsDelta);

public sealed record EyeAndTongueSummary(
    float RawNeutralOpenness,
    float ProcessedNeutralOpenness,
    float RawMinBlinkOpenness,
    float ProcessedMinBlinkOpenness,
    float RawMaxGazeUp,
    float ProcessedMaxGazeUp,
    float RawMinGazeDown,
    float ProcessedMinGazeDown,
    int RawTongueTransitionFrames,
    int ProcessedTongueTransitionFrames,
    float RawNeutralGazeJitterStd = 0f,
    float ProcessedNeutralGazeJitterStd = 0f,
    float RawGazeMaxFrameJump = 0f,
    float ProcessedGazeMaxFrameJump = 0f,
    int RawMouthLrCrosstalkFrames = 0,
    int ProcessedMouthLrCrosstalkFrames = 0);

public sealed record ReplayReport(
    int TotalFrames,
    Dictionary<string, int> StageFrameCounts,
    List<ChannelStats> Channels,
    List<SymmetryPairStats> SymmetryPairs,
    EyeAndTongueSummary EyeAndTongue,
    PicoSpaceProConfig SuggestedConfig);

public static class ReplayAnalyzer
{
    private static readonly (string Name, PicoShape Left, PicoShape Right)[] ReportedPairs =
    [
        ("EyeBlink", PicoShape.EyeBlinkL, PicoShape.EyeBlinkR),
        ("EyeWide", PicoShape.EyeWideL, PicoShape.EyeWideR),
        ("EyeSquint", PicoShape.EyeSquintL, PicoShape.EyeSquintR),
        ("BrowDown", PicoShape.BrowDownL, PicoShape.BrowDownR),
        ("BrowOuterUp", PicoShape.BrowOuterUpL, PicoShape.BrowOuterUpR),
        ("MouthSmile", PicoShape.MouthSmileL, PicoShape.MouthSmileR),
        ("MouthDimple", PicoShape.MouthDimpleL, PicoShape.MouthDimpleR),
        ("MouthFrown", PicoShape.MouthFrownL, PicoShape.MouthFrownR)
    ];

    public static ReplayReport Analyze(IReadOnlyList<CaptureFrameRecord> frames, PicoSpaceProConfig evaluationConfig)
    {
        var stageCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (CaptureFrameRecord f in frames)
        {
            stageCounts[f.Stage] = stageCounts.TryGetValue(f.Stage, out int c) ? c + 1 : 1;
        }

        var rawPipeline = new PspSignalPipeline(ConfigPresets.CreateRawNeutral());
        var evalPipeline = new PspSignalPipeline(evaluationConfig);
        var rawBuffer = new ProcessedTrackingResult();
        var evalBuffer = new ProcessedTrackingResult();

        var rawNeutral = CreateBuckets();
        var procNeutral = CreateBuckets();
        var rawAll = CreateBuckets();
        var procAll = CreateBuckets();

        bool hasExplicitNeutral = stageCounts.ContainsKey("neutral");

        double rawNeutralOpenSum = 0;
        double procNeutralOpenSum = 0;
        int neutralCount = 0;
        float rawMinOpen = 1f;
        float procMinOpen = 1f;
        float rawMaxGazeUp = -1f;
        float procMaxGazeUp = -1f;
        float rawMinGazeDown = 1f;
        float procMinGazeDown = 1f;
        int rawTongueMid = 0;
        int procTongueMid = 0;

        var rawNeutralGazeX = new List<float>();
        var rawNeutralGazeY = new List<float>();
        var procNeutralGazeX = new List<float>();
        var procNeutralGazeY = new List<float>();

        float rawMaxJump = 0f;
        float procMaxJump = 0f;
        bool hasPrevGaze = false;
        float prevRawGx = 0f, prevRawGy = 0f;
        float prevProcGx = 0f, prevProcGy = 0f;

        int rawMouthLrCrosstalk = 0;
        int procMouthLrCrosstalk = 0;
        bool hasExplicitEyeGaze = stageCounts.ContainsKey("eye_gaze");

        long prevTs = long.MinValue;
        foreach (CaptureFrameRecord f in frames)
        {
            float dt = ComputeDt(prevTs, f.TimestampNs);
            prevTs = f.TimestampNs;

            rawPipeline.ProcessInto(f.Shapes, dt, hostMajorVersion: 6, externalTongue: null, rawBuffer);
            evalPipeline.ProcessInto(f.Shapes, dt, hostMajorVersion: 6, externalTongue: null, evalBuffer);

            float rawGx = 0.5f * (rawBuffer.LeftEye.GazeX + rawBuffer.RightEye.GazeX);
            float rawGy = 0.5f * (rawBuffer.LeftEye.GazeY + rawBuffer.RightEye.GazeY);
            float procGx = 0.5f * (evalBuffer.LeftEye.GazeX + evalBuffer.RightEye.GazeX);
            float procGy = 0.5f * (evalBuffer.LeftEye.GazeY + evalBuffer.RightEye.GazeY);

            bool isNeutralFrame = !hasExplicitNeutral ||
                string.Equals(f.Stage, "neutral", StringComparison.OrdinalIgnoreCase);
            bool isEyeGazeFrame = !hasExplicitEyeGaze ||
                string.Equals(f.Stage, "eye_gaze", StringComparison.OrdinalIgnoreCase);

            if (isNeutralFrame)
            {
                rawNeutralOpenSum += 0.5f * (rawBuffer.LeftEye.Openness + rawBuffer.RightEye.Openness);
                procNeutralOpenSum += 0.5f * (evalBuffer.LeftEye.Openness + evalBuffer.RightEye.Openness);
                rawNeutralGazeX.Add(rawGx);
                rawNeutralGazeY.Add(rawGy);
                procNeutralGazeX.Add(procGx);
                procNeutralGazeY.Add(procGy);
                neutralCount++;
            }

            if (hasPrevGaze && isEyeGazeFrame)
            {
                float rj = MathF.Sqrt(((rawGx - prevRawGx) * (rawGx - prevRawGx)) + ((rawGy - prevRawGy) * (rawGy - prevRawGy)));
                float pj = MathF.Sqrt(((procGx - prevProcGx) * (procGx - prevProcGx)) + ((procGy - prevProcGy) * (procGy - prevProcGy)));
                if (rj > rawMaxJump) rawMaxJump = rj;
                if (pj > procMaxJump) procMaxJump = pj;
            }

            prevRawGx = rawGx;
            prevRawGy = rawGy;
            prevProcGx = procGx;
            prevProcGy = procGy;
            hasPrevGaze = true;

            rawMinOpen = MathF.Min(rawMinOpen, MathF.Min(rawBuffer.LeftEye.Openness, rawBuffer.RightEye.Openness));
            procMinOpen = MathF.Min(procMinOpen, MathF.Min(evalBuffer.LeftEye.Openness, evalBuffer.RightEye.Openness));

            rawMaxGazeUp = MathF.Max(rawMaxGazeUp, rawGy);
            procMaxGazeUp = MathF.Max(procMaxGazeUp, procGy);
            rawMinGazeDown = MathF.Min(rawMinGazeDown, rawGy);
            procMinGazeDown = MathF.Min(procMinGazeDown, procGy);

            float rawTongue = f.Shapes[(int)PicoShape.TongueOut];
            float procTongue = evalBuffer.ProcessedPicoShapes[(int)PicoShape.TongueOut];
            if (rawTongue is >= 0.2f and < 0.8f) rawTongueMid++;
            if (procTongue is >= 0.2f and < 0.8f) procTongueMid++;

            if (f.Shapes[(int)PicoShape.MouthLeft] >= 0.05f && f.Shapes[(int)PicoShape.MouthRight] >= 0.05f)
            {
                rawMouthLrCrosstalk++;
            }

            if (evalBuffer.ProcessedPicoShapes[(int)PicoShape.MouthLeft] >= 0.05f &&
                evalBuffer.ProcessedPicoShapes[(int)PicoShape.MouthRight] >= 0.05f)
            {
                procMouthLrCrosstalk++;
            }

            for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
            {
                float rv = f.Shapes[i];
                float pv = evalBuffer.ProcessedPicoShapes[i];
                rawAll[i].Add(rv);
                procAll[i].Add(pv);

                if (isNeutralFrame)
                {
                    rawNeutral[i].Add(rv);
                    procNeutral[i].Add(pv);
                }
            }
        }

        var channelStats = new List<ChannelStats>(PicoShapeConstants.ShapeCount);
        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            (float rMean, float rStd) = MeanAndStd(rawNeutral[i]);
            (float pMean, float pStd) = MeanAndStd(procNeutral[i]);
            float rPeak = rawAll[i].Count > 0 ? rawAll[i].Max() : 0f;
            float pPeak = procAll[i].Count > 0 ? procAll[i].Max() : 0f;

            channelStats.Add(new ChannelStats(
                (PicoShape)i,
                rMean,
                rStd,
                rPeak,
                pMean,
                pStd,
                pPeak));
        }

        var symStats = new List<SymmetryPairStats>();
        foreach ((string name, PicoShape l, PicoShape r) in ReportedPairs)
        {
            int li = (int)l;
            int ri = (int)r;
            int n = rawAll[li].Count;
            if (n == 0)
            {
                symStats.Add(new SymmetryPairStats(name, 0f, 0f));
                continue;
            }

            double rawSum = 0;
            double procSum = 0;
            for (int k = 0; k < n; k++)
            {
                rawSum += Math.Abs(rawAll[li][k] - rawAll[ri][k]);
                procSum += Math.Abs(procAll[li][k] - procAll[ri][k]);
            }

            symStats.Add(new SymmetryPairStats(name, (float)(rawSum / n), (float)(procSum / n)));
        }

        (_, float rGxStd) = MeanAndStd(rawNeutralGazeX);
        (_, float rGyStd) = MeanAndStd(rawNeutralGazeY);
        (_, float pGxStd) = MeanAndStd(procNeutralGazeX);
        (_, float pGyStd) = MeanAndStd(procNeutralGazeY);

        var eyeTongue = new EyeAndTongueSummary(
            RawNeutralOpenness: neutralCount > 0 ? (float)(rawNeutralOpenSum / neutralCount) : 1f,
            ProcessedNeutralOpenness: neutralCount > 0 ? (float)(procNeutralOpenSum / neutralCount) : 1f,
            RawMinBlinkOpenness: rawMinOpen,
            ProcessedMinBlinkOpenness: procMinOpen,
            RawMaxGazeUp: rawMaxGazeUp,
            ProcessedMaxGazeUp: procMaxGazeUp,
            RawMinGazeDown: rawMinGazeDown,
            ProcessedMinGazeDown: procMinGazeDown,
            RawTongueTransitionFrames: rawTongueMid,
            ProcessedTongueTransitionFrames: procTongueMid,
            RawNeutralGazeJitterStd: MathF.Sqrt((rGxStd * rGxStd) + (rGyStd * rGyStd)),
            ProcessedNeutralGazeJitterStd: MathF.Sqrt((pGxStd * pGxStd) + (pGyStd * pGyStd)),
            RawGazeMaxFrameJump: rawMaxJump,
            ProcessedGazeMaxFrameJump: procMaxJump,
            RawMouthLrCrosstalkFrames: rawMouthLrCrosstalk,
            ProcessedMouthLrCrosstalkFrames: procMouthLrCrosstalk);

        PicoSpaceProConfig suggested = BuildSuggestedConfig(rawNeutral, rawAll, hasExplicitNeutral);
        return new ReplayReport(frames.Count, stageCounts, channelStats, symStats, eyeTongue, suggested);
    }

    public static string FormatMarkdownSummary(ReplayReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# PICO Space Pro Offline Replay Report");
        sb.AppendLine();
        sb.AppendLine($"- Total Frames: **{report.TotalFrames}**");
        sb.AppendLine($"- Stages: {string.Join(", ", report.StageFrameCounts.Select(kv => $"`{kv.Key}` ({kv.Value})"))}");
        sb.AppendLine();
        sb.AppendLine("## Eye & Tongue Key Metrics (Raw vs Processed)");
        sb.AppendLine("| Metric | Raw | Processed |");
        sb.AppendLine("| :--- | ---: | ---: |");
        sb.AppendLine($"| Neutral Eye Openness | {report.EyeAndTongue.RawNeutralOpenness:F3} | {report.EyeAndTongue.ProcessedNeutralOpenness:F3} |");
        sb.AppendLine($"| Closed Blink Openness (Min) | {report.EyeAndTongue.RawMinBlinkOpenness:F3} | {report.EyeAndTongue.ProcessedMinBlinkOpenness:F3} |");
        sb.AppendLine($"| Peak Upward Gaze (+Y) | {report.EyeAndTongue.RawMaxGazeUp:F3} | {report.EyeAndTongue.ProcessedMaxGazeUp:F3} |");
        sb.AppendLine($"| Peak Downward Gaze (-Y) | {report.EyeAndTongue.RawMinGazeDown:F3} | {report.EyeAndTongue.ProcessedMinGazeDown:F3} |");
        sb.AppendLine($"| Neutral Gaze Jitter Std-Dev | {report.EyeAndTongue.RawNeutralGazeJitterStd:F4} | {report.EyeAndTongue.ProcessedNeutralGazeJitterStd:F4} |");
        sb.AppendLine($"| Gaze Max Per-Frame Jump | {report.EyeAndTongue.RawGazeMaxFrameJump:F4} | {report.EyeAndTongue.ProcessedGazeMaxFrameJump:F4} |");
        sb.AppendLine($"| MouthLeft/MouthRight Crosstalk Frames (>=0.05 both) | {report.EyeAndTongue.RawMouthLrCrosstalkFrames} | {report.EyeAndTongue.ProcessedMouthLrCrosstalkFrames} |");
        sb.AppendLine($"| TongueOut Continuous Transition Frames [0.2, 0.8) | {report.EyeAndTongue.RawTongueTransitionFrames} | {report.EyeAndTongue.ProcessedTongueTransitionFrames} |");
        sb.AppendLine();
        sb.AppendLine("## Channel Summary (Active / Drifting Channels)");
        sb.AppendLine("| Channel | Raw Neutral Mean | Raw Neutral Std | Raw Peak | Proc Neutral Mean | Proc Neutral Std | Proc Peak | Jitter Reduction |");
        sb.AppendLine("| :--- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");

        foreach (ChannelStats ch in report.Channels.Where(c => c.RawPeak >= 0.05f || c.RawNeutralMean >= 0.02f))
        {
            sb.AppendLine(
                $"| {ch.Shape} | {ch.RawNeutralMean:F3} | {ch.RawNeutralStd:F4} | {ch.RawPeak:F3} | {ch.ProcessedNeutralMean:F3} | {ch.ProcessedNeutralStd:F4} | {ch.ProcessedPeak:F3} | {ch.JitterReductionPct:F1}% |");
        }

        sb.AppendLine();
        sb.AppendLine("## Left/Right Asymmetry (Mean |L - R|)");
        sb.AppendLine("| Pair | Raw | Processed |");
        sb.AppendLine("| :--- | ---: | ---: |");
        foreach (SymmetryPairStats sym in report.SymmetryPairs)
        {
            sb.AppendLine($"| {sym.PairName} | {sym.RawMeanAbsDelta:F4} | {sym.ProcessedMeanAbsDelta:F4} |");
        }

        return sb.ToString();
    }

    private static PicoSpaceProConfig BuildSuggestedConfig(
        List<float>[] rawNeutral,
        List<float>[] rawAll,
        bool hasExplicitNeutral)
    {
        PicoSpaceProConfig suggested = ConfigPresets.CreatePspDefault();
        suggested.Preset = "PspCalibrated";
        suggested.Channels.Clear();

        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            var shape = (PicoShape)i;
            (float nMean, float nStd) = MeanAndStd(rawNeutral[i]);
            float peak = Percentile(rawAll[i], 0.98f);

            bool isEyeBlink = shape is PicoShape.EyeBlinkL or PicoShape.EyeBlinkR;
            bool isGaze = shape is PicoShape.EyeLookDownL or PicoShape.EyeLookDownR
                or PicoShape.EyeLookUpL or PicoShape.EyeLookUpR
                or PicoShape.EyeLookInL or PicoShape.EyeLookInR
                or PicoShape.EyeLookOutL or PicoShape.EyeLookOutR;

            if (isEyeBlink || isGaze)
            {
                // EyeBlink and EyeLook* are handled inside EyeResolver without Stage-1 clipping
                continue;
            }

            float offset = hasExplicitNeutral && nMean > 0.015f
                ? MathF.Round(Math.Clamp(nMean, 0f, 0.45f), 3)
                : 0f;

            float deadzone = MathF.Round(Math.Clamp(MathF.Max(0.015f, nStd * 2.5f), 0.01f, 0.12f), 3);
            float usablePeak = MathF.Max(0f, peak - offset - deadzone);
            float gain = 1.0f;
            float gamma = 1.0f;

            if (usablePeak >= 0.12f && usablePeak < 0.88f)
            {
                float normalizedPeak = usablePeak / MathF.Max(1e-4f, 1f - offset - deadzone);
                gamma = normalizedPeak < 0.55f ? 0.85f : 0.92f;
                float curvedPeak = MathF.Pow(Math.Clamp(normalizedPeak, 0.01f, 1f), gamma);
                gain = MathF.Round(Math.Clamp(0.95f / MathF.Max(0.15f, curvedPeak), 1.0f, 2.5f), 2);
            }

            if (offset > 0f || deadzone > 0.02f || MathF.Abs(gain - 1f) > 0.02f || MathF.Abs(gamma - 1f) > 0.02f)
            {
                suggested.Channels[shape.ToString()] = new ChannelCurveConfig
                {
                    Offset = offset,
                    Deadzone = deadzone,
                    Gain = gain,
                    Gamma = gamma,
                    Min = 0f,
                    Max = 1f
                };
            }
        }

        if (hasExplicitNeutral)
        {
            float restBlink = 0.5f * (MeanAndStd(rawNeutral[(int)PicoShape.EyeBlinkL]).mean +
                                      MeanAndStd(rawNeutral[(int)PicoShape.EyeBlinkR]).mean);
            if (restBlink > 0.04f)
            {
                suggested.Eye.BlinkOpenThreshold = MathF.Round(Math.Clamp(restBlink + 0.003f, 0.05f, 0.35f), 3);
                suggested.Eye.OpennessBias = 0.0f;
            }

            // Estimate differential rest offset & vertical gaze gains without per-channel clipping
            float restX = 0.5f * (
                (MeanAndStd(rawNeutral[(int)PicoShape.EyeLookInL]).mean - MeanAndStd(rawNeutral[(int)PicoShape.EyeLookOutL]).mean) +
                (MeanAndStd(rawNeutral[(int)PicoShape.EyeLookOutR]).mean - MeanAndStd(rawNeutral[(int)PicoShape.EyeLookInR]).mean));
            float restY = 0.5f * (
                (MeanAndStd(rawNeutral[(int)PicoShape.EyeLookUpL]).mean - MeanAndStd(rawNeutral[(int)PicoShape.EyeLookDownL]).mean) +
                (MeanAndStd(rawNeutral[(int)PicoShape.EyeLookUpR]).mean - MeanAndStd(rawNeutral[(int)PicoShape.EyeLookDownR]).mean));

            suggested.Eye.GazeRestOffsetX = MathF.Abs(restX) > 0.005f
                ? MathF.Round(Math.Clamp(restX, -0.15f, 0.15f), 4)
                : 0f;
            suggested.Eye.GazeRestOffsetY = MathF.Abs(restY) > 0.005f
                ? MathF.Round(Math.Clamp(restY, -0.15f, 0.15f), 4)
                : 0f;

            float upFloor = MeanAndStd(rawNeutral[(int)PicoShape.EyeLookUpL]).mean;
            float downFloor = MeanAndStd(rawNeutral[(int)PicoShape.EyeLookDownL]).mean;
            float upNet = MathF.Max(0.05f, Percentile(rawAll[(int)PicoShape.EyeLookUpL], 0.99f) - upFloor);
            float downNet = MathF.Max(0.05f, Percentile(rawAll[(int)PicoShape.EyeLookDownL], 0.99f) - downFloor);
            if (upNet < 0.65f)
            {
                suggested.Eye.GazeGainUp = MathF.Round(Math.Clamp(0.80f / upNet, 1.0f, 3.0f), 2);
            }

            if (downNet < 0.65f)
            {
                suggested.Eye.GazeGainDown = MathF.Round(Math.Clamp(0.80f / downNet, 1.0f, 2.5f), 2);
            }
        }

        float maxBlink = MathF.Max(
            Percentile(rawAll[(int)PicoShape.EyeBlinkL], 0.98f),
            Percentile(rawAll[(int)PicoShape.EyeBlinkR], 0.98f));
        if (maxBlink >= 0.55f && maxBlink < 0.98f)
        {
            suggested.Eye.BlinkClosedThreshold = MathF.Round(Math.Clamp(maxBlink * 0.92f, 0.55f, 0.92f), 3);
        }

        suggested.ValidateAndSanitize();
        return suggested;
    }

    private static List<float>[] CreateBuckets()
    {
        var arr = new List<float>[PicoShapeConstants.ShapeCount];
        for (int i = 0; i < arr.Length; i++)
        {
            arr[i] = [];
        }

        return arr;
    }

    private static (float mean, float std) MeanAndStd(List<float> values)
    {
        if (values.Count == 0)
        {
            return (0f, 0f);
        }

        double sum = 0;
        for (int i = 0; i < values.Count; i++)
        {
            sum += values[i];
        }

        double mean = sum / values.Count;
        double varSum = 0;
        for (int i = 0; i < values.Count; i++)
        {
            double d = values[i] - mean;
            varSum += d * d;
        }

        double std = Math.Sqrt(varSum / values.Count);
        return ((float)mean, (float)std);
    }

    private static float Percentile(List<float> values, float p)
    {
        if (values.Count == 0)
        {
            return 0f;
        }

        float[] sorted = [.. values];
        Array.Sort(sorted);
        int idx = Math.Clamp((int)MathF.Floor(p * (sorted.Length - 1)), 0, sorted.Length - 1);
        return sorted[idx];
    }

    private static float ComputeDt(long prevTsNs, long currentTsNs)
    {
        if (prevTsNs == long.MinValue || currentTsNs <= prevTsNs)
        {
            return 1f / 90f;
        }

        long diff = currentTsNs - prevTsNs;
        float dt = diff / 1_000_000_000f;
        if (dt <= 0f || dt > 1.0f)
        {
            return 1f / 90f;
        }

        return Math.Clamp(dt, 1f / 1000f, 0.25f);
    }
}
