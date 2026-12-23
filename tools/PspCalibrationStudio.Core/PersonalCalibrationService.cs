using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Protocol;
using System.Text.Json.Nodes;
using PspCalibration;

namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record CalibrationChange(string Field, float Before, float After);
public sealed record CalibrationPreview(int Frames, int Channels, IReadOnlyList<CalibrationChange> Changes)
{
    /// <summary>The jaw rests above what Auto accepts, so Auto never learns this face and the personal fit is the one to use.</summary>
    public bool HighRestJaw { get; init; }
    public float NeutralJaw { get; init; }
    public float RestJawLimit { get; init; }

    /// <summary>Any of "up", "down", "left", "right" that the eye_gaze stage never reached.</summary>
    public IReadOnlyList<string> MissingGazeDirections { get; init; } = [];

    /// <summary>How many channels need the largest gain. Many of them mean the expressions were recorded too gently.</summary>
    public int CappedGainCount { get; init; }

    internal JsonObject Patch { get; init; } = new();
    internal string Original { get; init; } = "";
}

public sealed class PersonalCalibrationService(LiveConfigService config)
{
    public CalibrationPreview Preview(IReadOnlyDictionary<string, IReadOnlyList<CalibrationPacketRecord>> stages)
    {
        var neutral = CalibrationFitter.CreateBuckets();
        var all = CalibrationFitter.CreateBuckets();
        var gaze = CalibrationFitter.CreateBuckets();
        foreach (var stage in CalibrationConstants.CanonicalStages)
        {
            if (!stages.TryGetValue(stage.Key, out var frames) || frames.Count < 10)
                throw new InvalidDataException("incomplete");
            foreach (var frame in frames)
            {
                var shapes = frame.Body.Shapes;
                if (!PicoShapeConstants.IsValid(shapes)) throw new InvalidDataException("invalid");
                for (int i = 0; i < all.Length; ++i)
                {
                    all[i].Add(shapes[i]);
                    if (stage.Key == CalibrationConstants.NeutralStage) neutral[i].Add(shapes[i]);
                    if (stage.Key == CalibrationConstants.EyeGazeStage) gaze[i].Add(shapes[i]);
                }
            }
        }
        // A disconnected or frozen sensor must not turn missing gaze into maximum gain.
        if (Enumerable.Range(0, all.Length).All(i => all[i].Max() - all[i].Min() < 0.05f))
            throw new InvalidDataException("flat");
        var fit = CalibrationFitter.Fit(neutral, all, true, config.Headset, gaze);
        var fitted = fit.Config;
        var eye = LiveConfigService.ToJson(fitted.Eye);
        string[] fields = ["GazeRestOffsetX", "GazeRestOffsetY", "BlinkOpenThreshold", "BlinkOpenThresholdL",
                           "BlinkOpenThresholdR", "BlinkClosedThreshold",
                           "OpennessBias", "GazeGainUp", "GazeGainDown"];
        var patch = new JsonObject
        {
            ["SchemaVersion"] = fitted.SchemaVersion, ["CalibrationMode"] = fitted.CalibrationMode.ToString(),
            ["AutoFace"] = false, ["AutoEye"] = false, ["SessionResponse"] = false, ["Preset"] = fitted.Preset, ["Channels"] = LiveConfigService.ToJson(fitted.Channels)
        };
        var before = config.Read();
        var current = config.Effective(before);
        var changes = new List<CalibrationChange>();
        var overrides = new JsonObject { ["AdaptiveBaseline"] = new JsonObject { ["Enabled"] = false } };
        foreach (var field in fields)
        {
            int index = field switch
            {
                "GazeGainUp" => CalibrationConstants.IdxEyeLookUpL,
                "GazeGainDown" => CalibrationConstants.IdxEyeLookDownL,
                _ => -1
            };
            if (index >= 0 && all[index].Max() - CalibrationFitter.Percentile(neutral[index], 0.5f) < 0.05f) continue;
            overrides[field] = eye[field]!.DeepClone();
            changes.Add(new(field, (current["Eye"]![field] ?? current["Eye"]!["BlinkOpenThreshold"])!.GetValue<float>(), eye[field]!.GetValue<float>()));
        }
        patch["Eye"] = overrides;
        foreach (var channel in fitted.Channels.Keys)
        {
            var old = current["Channels"]?[channel];
            var values = patch["Channels"]![channel]!.AsObject();
            // Leave custom filtering and output limits alone.
            foreach (string name in new[] { "BypassFilter", "Min", "Max" }) values.Remove(name);
            foreach (string key in new[] { "Offset", "Deadzone", "Gain", "Gamma" })
            {
                float prior = old?[key]?.GetValue<float>() ?? (key is "Offset" or "Deadzone" ? 0 : 1);
                changes.Add(new(channel + "." + key, prior, values[key]!.GetValue<float>()));
            }
        }
        return new(all[0].Count, fitted.Channels.Count, changes)
        {
            Patch = patch, Original = before.ToJsonString(),
            HighRestJaw = fit.HighRestJaw, NeutralJaw = fit.NeutralJawMedian, RestJawLimit = fit.RestJawLimit,
            MissingGazeDirections = fit.MissingGazeDirections, CappedGainCount = fit.CappedGainChannels.Count
        };
    }

    public void Apply(CalibrationPreview preview) => config.Update(doc =>
    {
        if (preview.Original != doc.ToJsonString()) throw new InvalidOperationException("changed");
        if (config.Effective(doc)["CalibrationMode"]!.GetValue<string>() == "Raw")
        {
            // An old RawNeutral file may explicitly disable every shaping stage.
            var personal = LiveConfigService.ToJson(ConfigPresets.CreatePersonal(config.Headset));
            foreach (string key in new[] { "Transport", "ExternalTongue", "ModuleDisplayName", "RecenterNonce" }) personal.Remove(key);
            AtomicJson.Merge(doc, personal);
        }
        LiveConfigService.ClearCalibration(doc, resetLimits: false);
        doc.Remove("PersonalProfile");
        AtomicJson.Merge(doc, preview.Patch);
    }, true);
}
