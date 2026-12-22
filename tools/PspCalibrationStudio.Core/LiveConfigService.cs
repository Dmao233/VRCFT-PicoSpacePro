using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using VRCFT.PicoSpacePro.Configuration;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

internal static class AtomicJson
{
    internal static readonly JsonNodeOptions CaseInsensitive = new() { PropertyNameCaseInsensitive = true };
    internal static JsonObject Read(string path) =>
        JsonNode.Parse(File.ReadAllText(path), CaseInsensitive,
            new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip })
        as JsonObject ?? throw new JsonException();

    internal static void Write(string path, JsonObject value, bool backup = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, value.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n",
                new UTF8Encoding(false));
            if (File.Exists(path))
                File.Replace(temp, path, backup ? $"{path}.{DateTime.UtcNow:yyyyMMddHHmmssfffffff}.bak" : null);
            else
                File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    internal static void Merge(JsonObject target, JsonObject source)
    {
        foreach (var (key, node) in source)
        {
            if (node is JsonObject child && target[key] is JsonObject existing)
                Merge(existing, child);
            else
                target[key] = node?.DeepClone();
        }
    }
}

public sealed class LiveConfigService(string dataRoot, HeadsetProfile? headset = null)
{
    public HeadsetProfile Headset { get; } = headset ?? HeadsetProfile.PicoSpacePro;
    private static readonly object Sync = new();
    public string ConfigPath => Path.Combine(dataRoot, Headset.ConfigFileName);
    public bool CanRestore => Backups().Any();
    private IEnumerable<string> Backups() => Directory.Exists(dataRoot)
        ? Directory.EnumerateFiles(dataRoot, Headset.ConfigFileName + ".*.bak").OrderDescending(StringComparer.Ordinal)
        : [];

    internal static JsonObject ToJson(object config) =>
        JsonNode.Parse(JsonSerializer.Serialize(config, PicoSpaceProConfig.SerializerOptions), AtomicJson.CaseInsensitive)!.AsObject();

    public JsonObject Read()
    {
        var obj = File.Exists(ConfigPath) ? AtomicJson.Read(ConfigPath) :
            JsonNode.Parse(Headset.MinimalAutoJson, AtomicJson.CaseInsensitive)!.AsObject();
        var resolved = Parse(obj);
        if (Headset.HasLegacySchema && (obj["SchemaVersion"]?.GetValue<int>() ?? 1) < 2 && resolved.CalibrationMode == CalibrationMode.Auto)
        {
            // Normalize a shipped v1 document in memory before its first explicit edit.
            ClearCalibration(obj, resetLimits: true);
            var preset = ToJson(resolved);
            foreach (var key in Routing) preset.Remove(key);
            AtomicJson.Merge(obj, preset);
        }
        return obj;
    }

    internal PicoSpaceProConfig Parse(JsonObject obj) => ConfigPresets.Load(obj.ToJsonString(), Headset);

    internal JsonObject Effective(JsonObject source) => ToJson(Parse(source));
    public JsonObject Effective() => Effective(Read());

    internal void Update(Action<JsonObject> change, bool backup)
    {
        lock (Sync)
        {
            JsonObject doc = Read();
            change(doc);
            _ = Parse(doc);
            // On first apply there is no prior file. Keep a restorable copy of the in-memory defaults.
            if (backup && !File.Exists(ConfigPath))
                AtomicJson.Write($"{ConfigPath}.{DateTime.UtcNow:yyyyMMddHHmmssfffffff}.bak", ToJson(Headset.CreateDefault()));
            AtomicJson.Write(ConfigPath, doc, backup);
        }
    }

    public void EnsureCreated()
    {
        lock (Sync)
        {
            if (!File.Exists(ConfigPath)) AtomicJson.Write(ConfigPath, Read());
        }
    }

    public void Restore()
    {
        lock (Sync)
        {
            var backup = Backups().FirstOrDefault() ?? throw new InvalidOperationException();
            JsonObject doc = AtomicJson.Read(backup);
            _ = Parse(doc);
            AtomicJson.Write(ConfigPath, doc, true);
        }
    }

    private static readonly string[] Routing = ["Transport", "ExternalTongue", "ModuleDisplayName", "RecenterNonce"];

    internal static void ClearCalibration(JsonObject doc, bool resetLimits)
    {
        if (doc["Eye"] is JsonObject eye)
        {
            eye.Remove("BlinkOpenThresholdL");
            eye.Remove("BlinkOpenThresholdR");
        }
        if (doc["Channels"] is not JsonObject channels) return;
        foreach (var shape in CalibrationConstants.PicoShapeNames)
        {
            if (channels[shape] is not JsonObject curve) continue;
            foreach (string key in new[] { "Offset", "Deadzone", "Gamma", "Gain" }) curve.Remove(key);
            if (resetLimits)
            {
                curve.Remove("Min");
                curve.Remove("Max");
            }
            if (curve.Count == 0) channels.Remove(shape);
        }
    }

    public void SelectPreset(string name)
    {
        if (name is not ("RawNeutral" or ConfigPresets.PspDefaultName or "Auto" or "Raw" or "Personal"))
            throw new ArgumentException(nameof(name));
        Update(doc =>
        {
            var current = Parse(doc);
            if (current.CalibrationMode == CalibrationMode.Personal && name != "Personal")
            {
                // Only explicit Personal fits are saved. The module ignores this inactive copy.
                doc["PersonalProfile"] = new JsonObject
                {
                    ["Eye"] = ToJson(current.Eye),
                    ["Channels"] = ToJson(current.Channels),
                    ["SessionResponse"] = current.SessionResponse
                };
            }
            var preset = ToJson(ConfigPresets.CreatePreset(name, Headset));
            foreach (string key in Routing) preset.Remove(key);
            if (name == "Personal")
            {
                if (current.CalibrationMode == CalibrationMode.Personal) return;
                if (doc["PersonalProfile"] is not JsonObject saved) throw new InvalidOperationException("profile");
                AtomicJson.Merge(preset, saved);
                doc.Remove("PersonalProfile");
            }
            ClearCalibration(doc, resetLimits: true);
            AtomicJson.Merge(doc, preset);
        }, true);
    }

    public void Recenter() => Update(doc =>
    {
        var cfg = Parse(doc);
        // Recentering relearns the gaze center, which static eye values do not use.
        if (cfg is not { CalibrationMode: CalibrationMode.Auto, AutoEye: true }) throw new InvalidOperationException("mode");
        doc["RecenterNonce"] = unchecked(cfg.RecenterNonce + 1);
    }, false);

    public void Tune(string path, JsonElement value)
    {
        string[] parts = path.Split('.');
        if (path is not ("AutoFace" or "AutoEye" or "SmileBlinkCompensation") &&
            (parts.Length is < 2 or > 3 || parts[0] is not ("Eye" or "Tongue")))
            throw new ArgumentException(nameof(path));
        Update(doc =>
        {
            var schema = ToJson(Parse(doc));
            var current = doc;
            foreach (string key in parts[..^1])
            {
                schema = schema[key]?.AsObject() ?? throw new ArgumentException(nameof(path));
                current[key] ??= new JsonObject(AtomicJson.CaseInsensitive);
                current = current[key]!.AsObject();
            }
            string field = parts[^1];
            var kind = schema[field]?.GetValueKind();
            if (kind == JsonValueKind.Number && value.ValueKind == JsonValueKind.Number && float.IsFinite(value.GetSingle()))
                current[field] = value.GetSingle();
            else if (kind is JsonValueKind.True or JsonValueKind.False && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                current[field] = value.GetBoolean();
            else throw new ArgumentException(nameof(value));

            // Learned centers replace hand-written offsets, and the schema rejects having both.
            if (path == "AutoEye" && value.ValueKind == JsonValueKind.True && doc["Eye"] is JsonObject eye)
            {
                eye.Remove("GazeRestOffsetX");
                eye.Remove("GazeRestOffsetY");
            }

            JsonNode validated = ToJson(Parse(doc));
            foreach (string part in parts) validated = validated[part]!;
            if (!JsonNode.DeepEquals(current[field], validated)) throw new ArgumentOutOfRangeException(nameof(value));
        }, false);
    }
}
