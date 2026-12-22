using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record CalibrationBundleResult(
    string JsonlPath,
    string SummaryPath,
    string ReportPath,
    string ZipPath,
    int TotalFrames,
    double DurationSec,
    double AvgHz);

public static class CalibrationCaptureWriter
{
    /// <summary>Layout of the exported files. Version 2 adds the headset and version fields.</summary>
    public const int CaptureSchema = 2;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static CalibrationBundleResult WriteAndPack(
        string outputDirectory,
        IReadOnlyDictionary<string, IReadOnlyList<CalibrationPacketRecord>> stageRecords,
        string? userNote = null,
        DateTimeOffset? timestampLocal = null,
        HeadsetProfile? headset = null)
    {
        headset ??= HeadsetProfile.PicoSpacePro;
        var allRecords = new List<CalibrationPacketRecord>();
        foreach (CalibrationStageDefinition st in CalibrationConstants.CanonicalStages)
        {
            if (stageRecords.TryGetValue(st.Key, out IReadOnlyList<CalibrationPacketRecord>? recs))
            {
                allRecords.AddRange(recs);
            }
        }

        // Include any non-canonical stage keys in deterministic order if passed by tests
        foreach (KeyValuePair<string, IReadOnlyList<CalibrationPacketRecord>> kv in stageRecords)
        {
            if (!CalibrationConstants.CanonicalStages.Any(s => string.Equals(s.Key, kv.Key, StringComparison.Ordinal)))
            {
                allRecords.AddRange(kv.Value);
            }
        }

        if (allRecords.Count == 0)
        {
            throw new InvalidOperationException("No calibration frames were captured.");
        }

        Directory.CreateDirectory(outputDirectory);
        DateTimeOffset ts = timestampLocal ?? DateTimeOffset.Now;
        string stamp = ts.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);

        string jsonlPath = Path.Combine(outputDirectory, $"sample_{stamp}.jsonl");
        string summaryPath = Path.Combine(outputDirectory, $"sample_{stamp}.summary.json");
        string reportPath = Path.Combine(outputDirectory, $"sample_{stamp}.report.md");
        string zipPath = Path.Combine(outputDirectory, $"{headset.CapturePrefix}_{stamp}.zip");

        WriteJsonl(jsonlPath, allRecords, headset);

        SummaryStats stats = ComputeSummary(allRecords, stageRecords, userNote, headset);
        File.WriteAllText(summaryPath, JsonSerializer.Serialize(stats.JsonObject, PrettyJsonOptions) + "\n", Utf8NoBom);
        File.WriteAllText(reportPath, BuildMarkdownReport(stats, userNote, headset), Utf8NoBom);

        if (File.Exists(zipPath))
        {
            File.Delete(zipPath);
        }

        using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(jsonlPath, Path.GetFileName(jsonlPath), CompressionLevel.Optimal);
            zip.CreateEntryFromFile(summaryPath, Path.GetFileName(summaryPath), CompressionLevel.Optimal);
            zip.CreateEntryFromFile(reportPath, Path.GetFileName(reportPath), CompressionLevel.Optimal);
        }

        return new CalibrationBundleResult(
            JsonlPath: jsonlPath,
            SummaryPath: summaryPath,
            ReportPath: reportPath,
            ZipPath: zipPath,
            TotalFrames: allRecords.Count,
            DurationSec: stats.DurationSec,
            AvgHz: stats.AvgHz);
    }

    public static string SerializeJsonlLine(CalibrationPacketRecord r, HeadsetProfile? headset = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(1400);
        sb.Append("{\"t\":").Append(r.RecvMonoSec.ToString("0.######", inv));
        sb.Append(",\"headset\":\"").Append((headset ?? HeadsetProfile.PicoSpacePro).Id).Append('"');
        sb.Append(",\"port\":").Append(r.Port.ToString(inv));
        sb.Append(",\"len\":").Append(r.Length.ToString(inv));
        sb.Append(",\"sender\":\"").Append(EscapeJsonString(r.Sender)).Append('"');
        sb.Append(",\"format\":\"").Append(EscapeJsonString(r.Format)).Append('"');
        sb.Append(",\"stage\":\"").Append(EscapeJsonString(r.Stage)).Append('"');

        if (r.Header is not null)
        {
            sb.Append(",\"header\":{\"hex16\":\"").Append(r.Header.Hex16).Append('"');
            sb.Append(",\"startCode1\":").Append(r.Header.StartCode1.ToString(inv));
            sb.Append(",\"startCode2\":").Append(r.Header.StartCode2.ToString(inv));
            sb.Append(",\"trackingType\":").Append(r.Header.TrackingType.ToString(inv));
            sb.Append(",\"subType\":").Append(r.Header.SubType.ToString(inv));
            sb.Append(",\"multiPack\":").Append(r.Header.MultiPack.ToString(inv));
            sb.Append(",\"currentIndex\":").Append(r.Header.CurrentIndex.ToString(inv));
            sb.Append(",\"version\":").Append(r.Header.Version.ToString(inv));
            sb.Append(",\"transportTs\":").Append(r.Header.TransportTimestamp.ToString(inv)).Append('}');
        }

        if (!string.IsNullOrEmpty(r.TrailingHex))
        {
            sb.Append(",\"trailing_hex\":\"").Append(r.TrailingHex).Append('"');
        }

        sb.Append(",\"body\":{\"face_ts\":").Append(r.Body.FaceTimestamp.ToString(inv));
        sb.Append(",\"shapes\":");
        AppendFloatArray(sb, r.Body.Shapes);
        sb.Append(",\"extra_visemes\":");
        AppendFloatArray(sb, r.Body.ExtraVisemes);
        sb.Append(",\"validity\":");
        AppendFloatArray(sb, r.Body.Validity);
        sb.Append(",\"laughing\":").Append(r.Body.Laughing.ToString("0.######", inv));
        sb.Append(",\"emotion\":");
        AppendFloatArray(sb, r.Body.Emotion);
        sb.Append(",\"reserved_nonzero_count\":").Append(r.Body.ReservedNonZeroCount.ToString(inv));
        sb.Append("}}");
        return sb.ToString();
    }

    private static void WriteJsonl(string path, List<CalibrationPacketRecord> records, HeadsetProfile headset)
    {
        using var writer = new StreamWriter(path, append: false, encoding: Utf8NoBom);
        writer.NewLine = "\n";
        foreach (CalibrationPacketRecord r in records)
        {
            writer.WriteLine(SerializeJsonlLine(r, headset));
        }
    }

    private static void AppendFloatArray(StringBuilder sb, float[] values)
    {
        var inv = CultureInfo.InvariantCulture;
        sb.Append('[');
        for (int i = 0; i < values.Length; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            float v = float.IsFinite(values[i]) ? values[i] : 0f;
            sb.Append(v.ToString("0.######", inv));
        }

        sb.Append(']');
    }

    private static string EscapeJsonString(string value)
    {
        return value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);
    }

    private sealed record SummaryStats(
        Dictionary<string, object?> JsonObject,
        int TotalPackets,
        double DurationSec,
        double AvgHz,
        Dictionary<string, int> StageCounts,
        List<(string Channel, double Mean, double Max)> NeutralDrift,
        List<(string Pair, double LeftMax, double RightMax, double AbsDiff)> Asymmetry,
        List<string> DeadChannels,
        List<string> WeakChannels);

    private static SummaryStats ComputeSummary(
        List<CalibrationPacketRecord> allRecords,
        IReadOnlyDictionary<string, IReadOnlyList<CalibrationPacketRecord>> stageRecords,
        string? userNote,
        HeadsetProfile headset)
    {
        int total = allRecords.Count;
        double t0 = allRecords[0].RecvMonoSec;
        double t1 = allRecords[^1].RecvMonoSec;
        double duration = Math.Max(t1 - t0, 0.000001);
        double avgHz = total > 1 ? Math.Round((total - 1) / duration, 2) : 0.0;

        var dts = new List<double>(Math.Max(0, total - 1));
        for (int i = 1; i < total; i++)
        {
            dts.Add((allRecords[i].RecvMonoSec - allRecords[i - 1].RecvMonoSec) * 1000.0);
        }

        dts.Sort();

        var ports = new Dictionary<string, int>();
        var formats = new Dictionary<string, int>();
        var lengths = new Dictionary<string, int>();

        var shapeMin = new double[CalibrationConstants.ShapeCount];
        var shapeMax = new double[CalibrationConstants.ShapeCount];
        var shapeSum = new double[CalibrationConstants.ShapeCount];
        var shapeSqSum = new double[CalibrationConstants.ShapeCount];
        for (int i = 0; i < CalibrationConstants.ShapeCount; i++)
        {
            shapeMin[i] = double.PositiveInfinity;
            shapeMax[i] = double.NegativeInfinity;
        }

        int reservedNonZeroFrames = 0;
        long faceTsMin = long.MaxValue;
        long faceTsMax = long.MinValue;
        long faceTsPrev = long.MinValue;
        int faceTsDup = 0;
        int faceTsBreak = 0;

        foreach (CalibrationPacketRecord r in allRecords)
        {
            string pk = r.Port.ToString(CultureInfo.InvariantCulture);
            ports[pk] = ports.TryGetValue(pk, out int pc) ? pc + 1 : 1;
            formats[r.Format] = formats.TryGetValue(r.Format, out int fc) ? fc + 1 : 1;
            string lk = r.Length.ToString(CultureInfo.InvariantCulture);
            lengths[lk] = lengths.TryGetValue(lk, out int lc) ? lc + 1 : 1;

            long fts = r.Body.FaceTimestamp;
            if (faceTsPrev != long.MinValue)
            {
                if (fts < faceTsPrev) faceTsBreak++;
                else if (fts == faceTsPrev) faceTsDup++;
            }

            faceTsPrev = fts;
            if (fts < faceTsMin) faceTsMin = fts;
            if (fts > faceTsMax) faceTsMax = fts;
            if (r.Body.ReservedNonZeroCount > 0) reservedNonZeroFrames++;

            for (int i = 0; i < CalibrationConstants.ShapeCount; i++)
            {
                double v = r.Body.Shapes[i];
                if (v < shapeMin[i]) shapeMin[i] = v;
                if (v > shapeMax[i]) shapeMax[i] = v;
                shapeSum[i] += v;
                shapeSqSum[i] += v * v;
            }
        }

        var channelStats = new Dictionary<string, object>();
        var maxByName = new Dictionary<string, double>(StringComparer.Ordinal);
        var deadChannels = new List<string>();
        var weakChannels = new List<string>();

        for (int i = 0; i < CalibrationConstants.ShapeCount; i++)
        {
            string name = CalibrationConstants.PicoShapeNames[i];
            double mean = shapeSum[i] / total;
            double variance = Math.Max(0.0, (shapeSqSum[i] / total) - (mean * mean));
            double std = Math.Sqrt(variance);
            double minV = shapeMin[i];
            double maxV = shapeMax[i];
            maxByName[name] = maxV;

            channelStats[name] = new Dictionary<string, double>
            {
                ["min"] = Math.Round(minV, 5),
                ["max"] = Math.Round(maxV, 5),
                ["mean"] = Math.Round(mean, 5),
                ["std"] = Math.Round(std, 5),
                ["range"] = Math.Round(maxV - minV, 5)
            };

            if (maxV <= 0.00001) deadChannels.Add(name);
            else if (maxV < 0.15) weakChannels.Add(name);
        }

        var stageSummary = new Dictionary<string, object>();
        var stageCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        var neutralDrift = new List<(string Channel, double Mean, double Max)>();

        foreach (CalibrationStageDefinition st in CalibrationConstants.CanonicalStages)
        {
            if (!stageRecords.TryGetValue(st.Key, out IReadOnlyList<CalibrationPacketRecord>? recs) || recs.Count == 0)
            {
                stageCounts[st.Key] = 0;
                stageSummary[st.Key] = new Dictionary<string, object> { ["packets"] = 0, ["top10"] = Array.Empty<object>() };
                continue;
            }

            stageCounts[st.Key] = recs.Count;
            var sSum = new double[CalibrationConstants.ShapeCount];
            var sMax = new double[CalibrationConstants.ShapeCount];
            var sMin = new double[CalibrationConstants.ShapeCount];
            Array.Fill(sMin, double.PositiveInfinity);
            Array.Fill(sMax, double.NegativeInfinity);

            foreach (CalibrationPacketRecord r in recs)
            {
                for (int i = 0; i < CalibrationConstants.ShapeCount; i++)
                {
                    double v = r.Body.Shapes[i];
                    if (v < sMin[i]) sMin[i] = v;
                    if (v > sMax[i]) sMax[i] = v;
                    sSum[i] += v;
                }
            }

            var items = new List<Dictionary<string, object>>(CalibrationConstants.ShapeCount);
            for (int i = 0; i < CalibrationConstants.ShapeCount; i++)
            {
                double meanV = Math.Round(sSum[i] / recs.Count, 4);
                double maxV = Math.Round(sMax[i], 4);
                double minV = Math.Round(sMin[i], 4);
                string chName = CalibrationConstants.PicoShapeNames[i];
                items.Add(new Dictionary<string, object>
                {
                    ["channel"] = chName,
                    ["mean"] = meanV,
                    ["max"] = maxV,
                    ["min"] = minV
                });

                if (string.Equals(st.Key, "neutral", StringComparison.Ordinal) && meanV >= 0.03)
                {
                    neutralDrift.Add((chName, meanV, maxV));
                }
            }

            var top10 = items
                .OrderByDescending(x => (double)x["max"])
                .Take(10)
                .ToList();

            stageSummary[st.Key] = new Dictionary<string, object>
            {
                ["packets"] = recs.Count,
                ["top10"] = top10
            };
        }

        neutralDrift = [.. neutralDrift.OrderByDescending(x => x.Mean)];

        var asymmetry = new List<(string Pair, double LeftMax, double RightMax, double AbsDiff)>();
        foreach ((string lName, string rName) in CalibrationConstants.SymmetryPairs)
        {
            double lm = maxByName[lName];
            double rm = maxByName[rName];
            double diff = Math.Abs(lm - rm);
            if (Math.Max(lm, rm) > 0.05 && diff >= 0.12)
            {
                asymmetry.Add(($"{lName} / {rName}", Math.Round(lm, 4), Math.Round(rm, 4), Math.Round(diff, 4)));
            }
        }

        asymmetry = [.. asymmetry.OrderByDescending(x => x.AbsDiff)];

        var jsonObj = new Dictionary<string, object?>
        {
            ["capture_schema"] = CaptureSchema,
            ["headset"] = headset.Id,
            ["app_version"] = CalibrationConstants.StudioVersion,
            ["config_schema"] = PicoSpaceProConfig.CurrentSchema,
            ["packet_format"] = formats.MaxBy(p => p.Value).Key,
            ["collector"] = $"PspCalibrationStudio v{CalibrationConstants.StudioVersion}",
            ["note"] = string.IsNullOrWhiteSpace(userNote) ? null : userNote.Trim(),
            ["total_packets"] = total,
            ["duration_sec"] = Math.Round(duration, 2),
            ["avg_hz"] = avgHz,
            ["dt_ms"] = new Dictionary<string, double>
            {
                ["p50"] = GetPercentile(dts, 0.50),
                ["p95"] = GetPercentile(dts, 0.95),
                ["p99"] = GetPercentile(dts, 0.99),
                ["max"] = dts.Count > 0 ? Math.Round(dts[^1], 2) : 0.0
            },
            ["ports"] = ports,
            ["formats"] = formats,
            ["lengths"] = lengths,
            ["face_ts"] = new Dictionary<string, long>
            {
                ["min"] = faceTsMin,
                ["max"] = faceTsMax,
                ["duplicates"] = faceTsDup,
                ["non_monotonic"] = faceTsBreak
            },
            ["reserved_nonzero_frames"] = reservedNonZeroFrames,
            ["dead_channels"] = deadChannels,
            ["weak_channels"] = weakChannels,
            ["neutral_drift"] = neutralDrift.Select(x => new Dictionary<string, object>
            {
                ["channel"] = x.Channel,
                ["mean"] = x.Mean,
                ["max"] = x.Max
            }).ToList(),
            ["asymmetry"] = asymmetry.Select(x => new Dictionary<string, object>
            {
                ["pair"] = x.Pair,
                ["left_max"] = x.LeftMax,
                ["right_max"] = x.RightMax,
                ["abs_diff"] = x.AbsDiff
            }).ToList(),
            ["stages"] = stageSummary,
            ["channel_stats"] = channelStats
        };

        return new SummaryStats(
            jsonObj,
            total,
            Math.Round(duration, 2),
            avgHz,
            stageCounts,
            neutralDrift,
            asymmetry,
            deadChannels,
            weakChannels);
    }

    private static string BuildMarkdownReport(SummaryStats stats, string? userNote, HeadsetProfile headset)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine($"# {headset.DisplayName} Calibration Capture Report (Studio v{CalibrationConstants.StudioVersion})");
        sb.AppendLine();
        sb.AppendLine($"- Headset: **{headset.Id}**");
        sb.AppendLine($"- Packet Format: **{stats.JsonObject["packet_format"]}**");
        sb.AppendLine($"- Total Packets: **{stats.TotalPackets}**");
        sb.AppendLine($"- Capture Duration: **{stats.DurationSec.ToString("F2", inv)} s**");
        sb.AppendLine($"- Average Rate: **{stats.AvgHz.ToString("F2", inv)} Hz**");
        if (!string.IsNullOrWhiteSpace(userNote))
        {
            sb.AppendLine($"- User Note: `{userNote.Trim()}`");
        }

        sb.AppendLine("- Privacy: Numeric 52+20 blendshape weights & sanitized timing metadata only (no images, video, audio, IP, or machine info).");
        sb.AppendLine();
        sb.AppendLine("## Stage Frame Counts");
        sb.AppendLine("| Stage | Packets |");
        sb.AppendLine("| :--- | ---: |");
        foreach (CalibrationStageDefinition st in CalibrationConstants.CanonicalStages)
        {
            int cnt = stats.StageCounts.TryGetValue(st.Key, out int c) ? c : 0;
            sb.AppendLine($"| `{st.Key}` ({st.TitleEn}) | {cnt} |");
        }

        sb.AppendLine();
        sb.AppendLine("## Neutral Baseline Drift (mean >= 0.03)");
        if (stats.NeutralDrift.Count == 0)
        {
            sb.AppendLine("- None detected.");
        }
        else
        {
            sb.AppendLine("| Channel | Neutral Mean | Neutral Max |");
            sb.AppendLine("| :--- | ---: | ---: |");
            foreach ((string ch, double mean, double max) in stats.NeutralDrift.Take(15))
            {
                sb.AppendLine($"| {ch} | {mean.ToString("F4", inv)} | {max.ToString("F4", inv)} |");
            }
        }

        sb.AppendLine();
        sb.AppendLine("## Left / Right Peak Asymmetry (|L - R| >= 0.12)");
        if (stats.Asymmetry.Count == 0)
        {
            sb.AppendLine("- None detected.");
        }
        else
        {
            sb.AppendLine("| Pair | Left Max | Right Max | |Delta| |");
            sb.AppendLine("| :--- | ---: | ---: | ---: |");
            foreach ((string pair, double lMax, double rMax, double diff) in stats.Asymmetry)
            {
                sb.AppendLine($"| {pair} | {lMax.ToString("F4", inv)} | {rMax.ToString("F4", inv)} | {diff.ToString("F4", inv)} |");
            }
        }

        return sb.ToString();
    }

    private static double GetPercentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0)
        {
            return 0.0;
        }

        int idx = Math.Clamp((int)Math.Floor(p * (sorted.Count - 1)), 0, sorted.Count - 1);
        return Math.Round(sorted[idx], 2);
    }
}
