using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PspReplayCalibrator;
using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Protocol;
using Xunit;

namespace VRCFT.PicoSpacePro.Tests;

public sealed class CalibrationCollectorAuditTests
{
    private static readonly string[] CanonicalStages =
    [
        "neutral", "blink_squint", "eye_wide", "brow_up", "brow_down",
        "eye_gaze", "jaw_open", "smile", "pucker_puff", "tongue_misc"
    ];

    [Fact]
    public void GuiCollectorJsonlSchema_IsFullyCompatibleWithPspReplayCalibrator()
    {
        var sb = new StringBuilder();
        long faceTs = 197_086_743_361L;
        double recvMono = 10.0;

        void EmitGuiCollectorStage(string stage, int count, Action<float[], int> fill)
        {
            for (int i = 0; i < count; i++)
            {
                float[] shapes = new float[PicoShapeConstants.ShapeCount];
                shapes[(int)PicoShape.JawOpen] = 0.06f + ((i % 2 == 0 ? 1 : -1) * 0.01f);
                shapes[(int)PicoShape.EyeBlinkL] = 0.12f;
                shapes[(int)PicoShape.EyeBlinkR] = 0.12f;
                fill(shapes, i);

                string line = FormatLikeGuiCollector(
                    recvMono: recvMono,
                    port: 29765,
                    len: 912,
                    sender: "loopback:50123",
                    format: "StreamingHeader16",
                    stage: stage,
                    faceTs: faceTs,
                    shapes: shapes);

                sb.AppendLine(line);
                faceTs += 11_111_111L;
                recvMono += 0.011111;
            }
        }

        EmitGuiCollectorStage("neutral", 30, (_, _) => { });
        EmitGuiCollectorStage("blink_squint", 15, (s, _) =>
        {
            s[(int)PicoShape.EyeBlinkL] = 0.85f;
            s[(int)PicoShape.EyeBlinkR] = 0.85f;
        });
        EmitGuiCollectorStage("eye_wide", 10, (s, _) =>
        {
            s[(int)PicoShape.EyeWideL] = 0.72f;
            s[(int)PicoShape.EyeWideR] = 0.68f;
        });
        EmitGuiCollectorStage("brow_up", 10, (s, _) => s[(int)PicoShape.BrowInnerUp] = 0.60f);
        EmitGuiCollectorStage("brow_down", 10, (s, _) =>
        {
            s[(int)PicoShape.BrowDownL] = 0.55f;
            s[(int)PicoShape.BrowDownR] = 0.55f;
        });
        EmitGuiCollectorStage("eye_gaze", 10, (s, _) =>
        {
            s[(int)PicoShape.EyeLookUpL] = 0.35f;
            s[(int)PicoShape.EyeLookUpR] = 0.35f;
        });
        EmitGuiCollectorStage("jaw_open", 15, (s, _) => s[(int)PicoShape.JawOpen] = 0.62f);
        EmitGuiCollectorStage("smile", 15, (s, _) =>
        {
            s[(int)PicoShape.MouthSmileL] = 0.58f;
            s[(int)PicoShape.MouthSmileR] = 0.62f;
        });
        EmitGuiCollectorStage("pucker_puff", 10, (s, _) =>
        {
            s[(int)PicoShape.MouthPucker] = 0.65f;
            s[(int)PicoShape.CheekPuff] = 0.50f;
        });
        EmitGuiCollectorStage("tongue_misc", 15, (s, idx) => s[(int)PicoShape.TongueOut] = (idx % 4 == 2) ? 0f : 1f);

        using var ms = new MemoryStream(Encoding.UTF8.GetBytes(sb.ToString()));
        List<CaptureFrameRecord> frames = JsonlCaptureReader.ReadStream(ms);

        Assert.Equal(140, frames.Count);
        Assert.Equal(197_086_743_361L, frames[0].TimestampNs);

        ReplayReport report = ReplayAnalyzer.Analyze(frames, ConfigPresets.CreatePspDefault());
        Assert.Equal(140, report.TotalFrames);
        foreach (string stage in CanonicalStages)
        {
            Assert.True(report.StageFrameCounts.ContainsKey(stage), $"Expected stage '{stage}' in ReplayReport.");
        }

        Assert.True(report.SuggestedConfig.Channels.ContainsKey(nameof(PicoShape.JawOpen)));
        Assert.True(report.SuggestedConfig.Eye.BlinkOpenThreshold >= 0.12f);
    }

    [Fact]
    public void GuiCollectorPs1_StaticAudit_EncodingXamlPs51AndOrder()
    {
        string repoRoot = FindRepoRoot();
        string ps1Path = Path.Combine(repoRoot, "tools", "calibration", "Sample_For_Calibration.ps1");
        string batPath = Path.Combine(repoRoot, "tools", "installer", "Sample_For_Calibration.bat");

        Assert.True(File.Exists(ps1Path), $"Missing GUI collector script at '{ps1Path}'.");
        Assert.True(File.Exists(batPath), $"Missing launcher batch file at '{batPath}'.");

        // 1. UTF-8 BOM + CRLF check on Sample_For_Calibration.ps1
        byte[] rawBytes = File.ReadAllBytes(ps1Path);
        Assert.True(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF,
            "Sample_For_Calibration.ps1 must be saved as UTF-8 with BOM for Windows PowerShell 5.1.");

        string content = Encoding.UTF8.GetString(rawBytes, 3, rawBytes.Length - 3);
        Assert.Contains("\r\n", content);
        string withoutCrlf = content.Replace("\r\n", string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", withoutCrlf);

        // 2. Embedded XAML well-formed XML + every FindName() exists in XAML
        Match xamlMatch = Regex.Match(
            content,
            @"\[xml\]\$Xaml\s*=\s*@""\r\n(?<xaml>.*?)\r\n""@",
            RegexOptions.Singleline);
        Assert.True(xamlMatch.Success, "Could not locate embedded [xml]$Xaml here-string.");

        string xamlText = xamlMatch.Groups["xaml"].Value;
        XDocument doc = XDocument.Parse(xamlText);
        XNamespace xNs = "http://schemas.microsoft.com/winfx/2006/xaml";
        HashSet<string> xamlNames = doc.Descendants()
            .Select(e => e.Attribute(xNs + "Name")?.Value)
            .Where(v => !string.IsNullOrEmpty(v))
            .ToHashSet(StringComparer.Ordinal)!;

        Assert.NotEmpty(xamlNames);

        MatchCollection findNameMatches = Regex.Matches(content, @"\$Window\.FindName\(""([^""]+)""\)");
        Assert.True(findNameMatches.Count >= 20, "Expected FindName bindings for WPF controls.");
        foreach (Match m in findNameMatches)
        {
            string ctrlName = m.Groups[1].Value;
            Assert.True(xamlNames.Contains(ctrlName), $"Control '{ctrlName}' referenced via FindName() is missing from XAML.");
        }

        // 3. No PowerShell 7-only syntax outside XAML
        string codeOnly = content.Replace(xamlMatch.Value, string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("??=", codeOnly);
        Assert.DoesNotContain("??", codeOnly);
        Assert.DoesNotContain("&&", codeOnly);
        Assert.DoesNotContain("||", codeOnly);
        Assert.DoesNotContain("-Parallel", codeOnly);
        Assert.DoesNotContain("-AsHashtable", codeOnly);

        // 4. All 10 canonical stages present
        foreach (string stage in CanonicalStages)
        {
            Assert.Contains($"Key = \"{stage}\"", codeOnly);
        }

        // 5. All 52 PicoShapes match PicoShape enum order
        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            string enumName = ((PicoShape)i).ToString();
            Assert.Contains($"\"{enumName}\"", codeOnly);
        }

        // 6. Launcher BAT uses -STA and invokes Sample_For_Calibration.ps1
        string batContent = File.ReadAllText(batPath, Encoding.UTF8);
        Assert.Contains("-STA", batContent);
        Assert.Contains("-NoProfile", batContent);
        Assert.Contains("-ExecutionPolicy Bypass", batContent);
        Assert.Contains("Sample_For_Calibration.ps1", batContent);
    }

    private static string FormatLikeGuiCollector(
        double recvMono,
        int port,
        int len,
        string sender,
        string format,
        string stage,
        long faceTs,
        float[] shapes)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(1024);
        sb.Append("{\"t\":").Append(recvMono.ToString("0.######", inv));
        sb.Append(",\"port\":").Append(port);
        sb.Append(",\"len\":").Append(len);
        sb.Append(",\"sender\":\"").Append(sender).Append('"');
        sb.Append(",\"format\":\"").Append(format).Append('"');
        sb.Append(",\"stage\":\"").Append(stage).Append('"');
        sb.Append(",\"header\":{\"hex16\":\"00 33 02 01 00 01 01 00 00 00 00 00 00 00 00 00\",\"startCode1\":0,\"startCode2\":51,\"trackingType\":2,\"subType\":1,\"multiPack\":0,\"currentIndex\":1,\"version\":1,\"transportTs\":1000}");
        sb.Append(",\"trailing_hex\":\"00 00 00 00\"");
        sb.Append(",\"body\":{\"face_ts\":").Append(faceTs.ToString(inv));
        sb.Append(",\"shapes\":[");
        for (int i = 0; i < shapes.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(shapes[i].ToString("0.######", inv));
        }

        sb.Append("],\"extra_visemes\":[0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0]");
        sb.Append(",\"validity\":[0,0,0,0,0,0,0,0,0,0]");
        sb.Append(",\"laughing\":0");
        sb.Append(",\"emotion\":[0,0,0,0,0,0,0,0,0,0]");
        sb.Append(",\"reserved_nonzero_count\":0}}");
        return sb.ToString();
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
