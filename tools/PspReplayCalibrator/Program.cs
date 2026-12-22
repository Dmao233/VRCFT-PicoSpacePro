using System.Text.Json;
using PspReplayCalibrator;
using VRCFT.PicoSpacePro.Configuration;

if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("Usage: PspReplayCalibrator <capture.jsonl> [--headset PicoSpacePro|Pico4Pro] [--config <path.json>] [--preset Auto|Personal|Raw|Legacy] [--out-config <suggested.json>] [--out-report <report.md>]");
    return 0;
}

string inputPath = args[0];
string? configPath = null;
string presetName = "Auto";
string? headsetName = null;
string? outConfigPath = null;
string? outReportPath = null;

for (int i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--config" when i + 1 < args.Length:
            configPath = args[++i];
            break;
        case "--headset" when i + 1 < args.Length:
            headsetName = args[++i];
            break;
        case "--preset" when i + 1 < args.Length:
            presetName = args[++i];
            break;
        case "--out-config" when i + 1 < args.Length:
            outConfigPath = args[++i];
            break;
        case "--out-report" when i + 1 < args.Length:
            outReportPath = args[++i];
            break;
    }
}

if (!File.Exists(inputPath))
{
    Console.Error.WriteLine($"Error: Capture file not found: {inputPath}");
    return 1;
}

List<CaptureFrameRecord> frames = JsonlCaptureReader.ReadFile(inputPath);
if (frames.Count == 0)
{
    Console.Error.WriteLine($"Error: No valid tracking frames found in {inputPath}");
    return 1;
}

// Captures from Studio 1.5 name their headset. Older ones are all from Space Pro.
headsetName ??= frames.FirstOrDefault(f => f.Headset != null)?.Headset ?? HeadsetProfile.PicoSpacePro.Id;
var headset = HeadsetProfile.All.FirstOrDefault(p => p.Id.Equals(headsetName, StringComparison.OrdinalIgnoreCase));
if (headset == null)
{
    Console.Error.WriteLine($"Error: Unknown headset: {headsetName}");
    return 1;
}

PicoSpaceProConfig evalConfig;
if (!string.IsNullOrWhiteSpace(configPath))
{
    if (!File.Exists(configPath))
    {
        Console.Error.WriteLine($"Error: Config file not found: {configPath}");
        return 1;
    }

    string cfgJson = File.ReadAllText(configPath);
    try { evalConfig = ConfigPresets.Load(cfgJson, headset); }
    catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
    {
        Console.Error.WriteLine($"Invalid configuration: {ex.Message}");
        return 1;
    }
}
else
{
    evalConfig = ConfigPresets.CreatePreset(presetName, headset);
}

ReplayReport report = ReplayAnalyzer.Analyze(frames, evalConfig, headset);
string markdown = ReplayAnalyzer.FormatMarkdownSummary(report);
Console.WriteLine(markdown);

if (!string.IsNullOrWhiteSpace(outReportPath))
{
    string? dir = Path.GetDirectoryName(Path.GetFullPath(outReportPath));
    if (!string.IsNullOrWhiteSpace(dir))
    {
        Directory.CreateDirectory(dir);
    }

    File.WriteAllText(outReportPath, markdown);
    Console.WriteLine($"Wrote report: {outReportPath}");
}

if (!string.IsNullOrWhiteSpace(outConfigPath))
{
    string? dir = Path.GetDirectoryName(Path.GetFullPath(outConfigPath));
    if (!string.IsNullOrWhiteSpace(dir))
    {
        Directory.CreateDirectory(dir);
    }

    string suggestedJson = JsonSerializer.Serialize(report.SuggestedConfig, PicoSpaceProConfig.SerializerOptions);
    File.WriteAllText(outConfigPath, suggestedJson);
    Console.WriteLine($"Wrote suggested config: {outConfigPath}");
}

return 0;
