using System.Text.Json;
using VRCFT.PicoSpacePro.Protocol;

namespace PspReplayCalibrator;

public sealed record CaptureFrameRecord(
    long TimestampNs,
    string Stage,
    float[] Shapes,
    int LineNumber,
    WireProtocolKind Protocol = WireProtocolKind.Unknown,
    string? Headset = null);

/// <summary>
/// Parses .jsonl captures produced by psp_face_probe.py (both continuous probe logs and 10-stage sample files).
/// Supports nested body.shapes / body.face_ts as well as top-level shapes arrays and name-keyed shape maps.
/// </summary>
public static class JsonlCaptureReader
{
    public static List<CaptureFrameRecord> ReadFile(string path)
    {
        using var stream = File.OpenRead(path);
        return ReadStream(stream);
    }

    public static List<CaptureFrameRecord> ReadStream(Stream stream)
    {
        var records = new List<CaptureFrameRecord>();
        using var reader = new StreamReader(stream);

        int lineNo = 0;
        long syntheticTsNs = 0;

        while (reader.ReadLine() is { } line)
        {
            lineNo++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using JsonDocument doc = JsonDocument.Parse(line);
                JsonElement root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                // Prefer nested "body" object if present (psp_face_probe.py format), else fall back to root.
                JsonElement body = TryGetPropertyIgnoreCase(root, "body", out JsonElement b) && b.ValueKind == JsonValueKind.Object
                    ? b
                    : root;

                if (!TryExtractShapes(body, out float[]? shapes) && !TryExtractShapes(root, out shapes))
                {
                    continue;
                }

                if (shapes == null || !PicoShapeConstants.IsValid(shapes))
                {
                    continue;
                }

                long tsNs = ExtractTimestampNs(body, root, ref syntheticTsNs);
                if (tsNs <= 0) continue;
                string stage = ExtractStage(root);
                Enum.TryParse<WireProtocolKind>(root.TryGetProperty("format", out var format) ? format.ToString() : null, out var protocol);
                records.Add(new CaptureFrameRecord(tsNs, stage, shapes, lineNo, protocol,
                    root.TryGetProperty("headset", out var headset) ? headset.ToString() : null));
            }
            catch (JsonException)
            {
                // Skip non-JSON or truncated tail lines cleanly.
            }
        }

        return records;
    }

    private static bool TryExtractShapes(JsonElement obj, out float[]? shapes)
    {
        shapes = null;
        string[] candidateKeys = ["shapes", "blendshapes", "blend_shapes", "blendShapeWeight", "weights"];

        foreach (string key in candidateKeys)
        {
            if (!TryGetPropertyIgnoreCase(obj, key, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Array)
            {
                int count = prop.GetArrayLength();
                if (count < PicoShapeConstants.ShapeCount)
                {
                    continue;
                }

                var arr = new float[PicoShapeConstants.ShapeCount];
                int idx = 0;
                foreach (JsonElement elem in prop.EnumerateArray())
                {
                    if (idx >= PicoShapeConstants.ShapeCount)
                    {
                        break;
                    }

                    arr[idx++] = elem.ValueKind == JsonValueKind.Number && elem.TryGetSingle(out float v) && float.IsFinite(v)
                        ? v
                        : float.NaN;
                }

                shapes = arr;
                return true;
            }

            if (prop.ValueKind == JsonValueKind.Object)
            {
                var arr = new float[PicoShapeConstants.ShapeCount];
                int matched = 0;
                foreach (JsonProperty entry in prop.EnumerateObject())
                {
                    if (Enum.TryParse<PicoShape>(entry.Name, ignoreCase: true, out PicoShape shape) && Enum.IsDefined(shape))
                    {
                        if (entry.Value.ValueKind != JsonValueKind.Number || !entry.Value.TryGetSingle(out float v) ||
                            !float.IsFinite(v)) return false;
                        arr[(int)shape] = v;
                        matched++;
                    }
                }

                if (matched > 0)
                {
                    shapes = arr;
                    return true;
                }
            }
        }

        return false;
    }

    private static long ExtractTimestampNs(JsonElement body, JsonElement root, ref long syntheticTsNs)
    {
        string[] tsKeys = ["face_ts", "face_timestamp", "faceTimestamp", "timestamp_ns", "timestamp_us", "ts_us", "ts", "timestamp", "t"];

        foreach (JsonElement container in new[] { body, root })
        {
            foreach (string key in tsKeys)
            {
                if (!TryGetPropertyIgnoreCase(container, key, out JsonElement prop) || prop.ValueKind != JsonValueKind.Number)
                {
                    continue;
                }

                if (key is "face_ts" or "timestamp_ns" or "faceTimestamp")
                    return prop.TryGetInt64(out long ns) && ns > 0 ? ns : 0;
                if (prop.TryGetInt64(out long intVal) && intVal > 0)
                {
                    if (key is "timestamp_us" or "ts_us") return intVal * 1_000L;
                    if (key == "t") return intVal * 1_000_000_000L;
                    // Compatibility with older untyped exports.
                    return intVal > 10_000_000_000L ? intVal : intVal * 1_000L;
                }

                if (prop.TryGetDouble(out double dblVal) && double.IsFinite(dblVal) && dblVal > 0)
                {
                    // Seconds (e.g., "t": 17367.5047954) -> nanoseconds
                    return (long)(dblVal * 1_000_000_000.0);
                }
            }
        }

        syntheticTsNs += 11_111_111L; // 90 Hz fallback
        return syntheticTsNs;
    }

    private static string ExtractStage(JsonElement root)
    {
        string[] stageKeys = ["stage", "label", "phase", "segment"];
        foreach (string key in stageKeys)
        {
            if (TryGetPropertyIgnoreCase(root, key, out JsonElement prop) && prop.ValueKind == JsonValueKind.String)
            {
                string? val = prop.GetString();
                if (!string.IsNullOrWhiteSpace(val))
                {
                    return val.Trim();
                }
            }
        }

        return "probe";
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }
}
