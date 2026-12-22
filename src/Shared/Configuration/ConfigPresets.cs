using System.Text.Json;
using System.Text.Json.Nodes;
using VRCFT.PicoSpacePro.Protocol;

namespace VRCFT.PicoSpacePro.Configuration;

public static class ConfigPresets
{
    public const string RawNeutralName = "RawNeutral";
    public const string PspDefaultName = "PspDefault";

    public const string PersonalName = "PspCalibrated";
    public const string P4pDefaultName = "P4pDefault";
    public const string P4pPersonalName = "P4pCalibrated";

    public static PicoSpaceProConfig CreatePreset(string? name, HeadsetProfile? headset = null)
    {
        headset ??= HeadsetProfile.PicoSpacePro;
        return name?.ToUpperInvariant() switch
        {
            "RAWNEUTRAL" or "RAW" => CreateRawNeutral(),
            "PSPCALIBRATED" or "P4PCALIBRATED" or "PERSONAL" => CreatePersonal(headset),
            "LEGACY" when headset.HasLegacySchema => CreateLegacy(),
            _ => headset.CreateDefault()
        };
    }

    public static PicoSpaceProConfig CreatePspDefault() => new()
    {
        Eye = new EyeConfig { GazeGainY = 2f, GazeGainUp = 2.5f, GazeGainDown = 1.9f },
        Coupling = new CouplingConfig { SquintBlinkProtection = 0.45f },
        Tongue = new TongueConfig
        {
            ActivationFloor = 0.05f, Gain = 1f, Gamma = 0.90f, RiseTimeMs = 55f, FallTimeMs = 130f
        }
    };

    /// <summary>
    /// PICO 4 Pro has one eye camera per eye, a faster eye signal and a wider native range than Space Pro.
    /// These defaults keep each eye's own lid and gaze, and correct less everywhere.
    /// </summary>
    public static PicoSpaceProConfig CreateP4pDefault() => new()
    {
        Preset = P4pDefaultName,
        SmileBlinkSlope = 0.28f,
        SmileBlinkCap = 0.12f,
        Eye = new EyeConfig
        {
            GazeGainX = 1.15f, GazeGainY = 1.30f, GazeGainUp = 1.45f, GazeGainDown = 1.25f,
            BlinkOpenThreshold = 0.10f,
            Dynamics = new EyeGazeDynamicsConfig
            {
                SaccadeSpeedThreshold = 0.60f, SaccadeStepThreshold = 0.012f,
                SaccadeFrequencyHz = 32f, FixationFrequencyHz = 10f, StateBlendTimeMs = 30f
            },
            // Vertical disparity is never natural, so it is damped more than convergence.
            Conjugate = new EyeConjugateConfig
            {
                ConjugateWeightX = 0.12f, ConjugateWeightY = 0.35f, MaxVergenceDelta = 0.35f, FollowOpenEye = true
            },
            // The lids are measured per eye. Following the gaze as well would count the same motion twice.
            EyelidGazeCoupling = new EyeEyelidGazeCouplingConfig
            {
                Enabled = false, DownwardDroopWeight = 0.08f, UpwardLiftWeight = 0.03f
            },
            // Bridge a brief dropout only. Two eyes resting half closed after a wink are real here.
            WinkLatch = new EyeWinkLatchConfig
            {
                TriggerHigh = 0.75f, TriggerLow = 0.25f, CollapseLow = 0.40f, SymmetryBand = 0.06f, MaxHoldSeconds = 0.25f
            }
        },
        Filter = new FilterConfig { MinCutoff = 2.4f, Beta = 10f },
        Symmetry = new SymmetryConfig { BlendFactor = 0.12f, MaxDeltaForBlend = 0.25f },
        Coupling = new CouplingConfig { FrownJawAttenuation = 0.35f, SmileRollSuppression = 0.40f, SquintBlinkProtection = 0.45f },
        Tongue = new TongueConfig
        {
            ActivationFloor = 0.04f, Gain = 1.05f, Gamma = 0.85f, RiseTimeMs = 40f, FallTimeMs = 110f, HoldMs = 70f
        }
    };

    public static PicoSpaceProConfig CreatePersonal(HeadsetProfile? headset = null)
    {
        headset ??= HeadsetProfile.PicoSpacePro;
        var cfg = headset.CreateDefault();
        cfg.CalibrationMode = CalibrationMode.Personal;
        cfg.Preset = headset.PersonalPreset;
        cfg.AutoFace = cfg.AutoEye = false;
        cfg.Eye.AdaptiveBaseline.Enabled = false;
        return cfg;
    }

    /// <summary>
    /// Unboosted, unfiltered pass-through baseline for A/B comparison against tuned PSP presets.
    /// </summary>
    public static PicoSpaceProConfig CreateRawNeutral()
    {
        return new PicoSpaceProConfig
        {
            Preset = RawNeutralName,
            CalibrationMode = CalibrationMode.Raw, AutoFace = false, AutoEye = false,
            SmileBlinkCompensation = false,
            Eye = new EyeConfig
            {
                GazeGainX = 1.0f,
                GazeGainY = 1.0f,
                GazeGainUp = 0f,
                GazeGainDown = 0f,
                GazeRestOffsetX = 0f,
                GazeRestOffsetY = 0f,
                GazeDeadzone = 0.0f,
                EnableGazeFilter = false,
                OpennessBias = 0.0f,
                OpennessGamma = 1.0f,
                BlinkOpenThreshold = 0.0f,
                BlinkClosedThreshold = 1.0f,
                Vrcft5NeutralPupilMm = 3.5f,
                Dynamics = new EyeGazeDynamicsConfig { Enabled = false },
                Conjugate = new EyeConjugateConfig { Enabled = false },
                EyelidGazeCoupling = new EyeEyelidGazeCouplingConfig { Enabled = false, DownwardDroopWeight = 0f, UpwardLiftWeight = 0f },
                AdaptiveBaseline = new EyeAdaptiveBaselineConfig { Enabled = false },
                WinkLatch = new EyeWinkLatchConfig { Enabled = false }
            },
            Filter = new FilterConfig
            {
                Enabled = false,
                BypassChannels = []
            },
            Symmetry = new SymmetryConfig
            {
                Enabled = false,
                BlendFactor = 0f
            },
            Coupling = new CouplingConfig
            {
                Enabled = false,
                FrownJawAttenuation = 0f,
                SmileRollSuppression = 0f,
                SquintBlinkProtection = 0f,
                BrowInnerDownSeparation = 0f,
                MouthLeftRightDifferential = false,
                MouthLeftRightDifferentialStrength = 0f
            },
            Tongue = new TongueConfig
            {
                Enabled = false,
                ActivationFloor = 0f,
                Gain = 1.0f,
                Gamma = 1.0f,
                RiseTimeMs = 0f,
                FallTimeMs = 0f,
                HoldMs = 0f
            },
            Channels = new Dictionary<string, ChannelCurveConfig>(StringComparer.OrdinalIgnoreCase)
        };
    }

    // Frozen v1.1.1 template for migration and explicit Legacy replay only.
    public static PicoSpaceProConfig CreateLegacy()
    {
        var cfg = new PicoSpaceProConfig
        {
            Preset = PspDefaultName,
            CalibrationMode = CalibrationMode.Legacy, AutoFace = false, AutoEye = false,
            SmileBlinkCompensation = false,
            Eye = new EyeConfig
            {
                GazeGainX = 1.35f,
                GazeGainY = 2.00f,
                GazeGainUp = 2.50f,
                GazeGainDown = 1.90f,
                GazeRestOffsetX = 0.0f,
                GazeRestOffsetY = 0.0f,
                GazeDeadzone = 0.003f,
                EnableGazeFilter = true,
                GazeFilterMinCutoff = 7.0f,
                GazeFilterBeta = 40.0f,
                GazeFilterDCutoff = 3.5f,
                OpennessBias = 0.0f,
                OpennessGamma = 1.00f,
                BlinkOpenThreshold = 0.125f,
                BlinkClosedThreshold = 0.85f,
                Vrcft5NeutralPupilMm = 3.5f,
                Dynamics = new EyeGazeDynamicsConfig
                {
                    Enabled = true,
                    SaccadeSpeedThreshold = 0.80f,
                    SaccadeStepThreshold = 0.015f,
                    SaccadeFrequencyHz = 22.0f,
                    FixationFrequencyHz = 6.5f,
                    StateBlendTimeMs = 45.0f,
                    GapResetMs = 150.0f
                },
                Conjugate = new EyeConjugateConfig
                {
                    Enabled = true,
                    ConjugateWeightX = 0.55f,
                    ConjugateWeightY = 0.80f,
                    MaxVergenceDelta = 0.15f
                },
                EyelidGazeCoupling = new EyeEyelidGazeCouplingConfig
                {
                    Enabled = true,
                    DownwardDroopWeight = 0.12f,
                    UpwardLiftWeight = 0.05f,
                    MaxDownwardDroop = 0.18f
                },
                AdaptiveBaseline = new EyeAdaptiveBaselineConfig
                {
                    Enabled = true,
                    SettleSeconds = 1.5f,
                    CenterRadius = 0.12f,
                    MaxGazeSpeed = 0.15f,
                    MaxBlinkForRest = 0.28f,
                    MaxFaceActivity = 0.18f,
                    TimeConstantSeconds = 25.0f,
                    MaxGazeDriftCorrection = 0.06f,
                    MaxBlinkFloorCorrection = 0.04f
                },
                WinkLatch = new EyeWinkLatchConfig
                {
                    Enabled = true,
                    TriggerHigh = 0.65f,
                    TriggerLow = 0.30f,
                    CollapseLow = 0.35f,
                    SymmetryBand = 0.10f,
                    MaxHoldSeconds = 4.0f
                }
            },
            Filter = new FilterConfig
            {
                Enabled = true,
                MinCutoff = 1.8f,
                Beta = 8.0f,
                DCutoff = 1.0f,
                BypassChannels =
                [
                    "EyeBlinkL", "EyeBlinkR",
                    "EyeLookUpL", "EyeLookUpR", "EyeLookDownL", "EyeLookDownR",
                    "EyeLookInL", "EyeLookInR", "EyeLookOutL", "EyeLookOutR",
                    "TongueOut"
                ]
            },
            Symmetry = new SymmetryConfig
            {
                Enabled = true,
                BlendFactor = 0.20f,
                MaxDeltaForBlend = 0.35f
            },
            Coupling = new CouplingConfig
            {
                Enabled = true,
                FrownJawAttenuation = 0.45f,
                SmileRollSuppression = 0.50f,
                SquintBlinkProtection = 0.45f,
                BrowInnerDownSeparation = 0.60f,
                MouthLeftRightDifferential = true,
                MouthLeftRightDifferentialStrength = 1.0f
            },
            Tongue = new TongueConfig
            {
                Enabled = true,
                ActivationFloor = 0.05f,
                Gain = 1.0f,
                Gamma = 0.90f,
                RiseTimeMs = 55f,
                FallTimeMs = 130f,
                HoldMs = 90f,
                HoldReleaseThreshold = 0.12f
            },
            Channels = new Dictionary<string, ChannelCurveConfig>(StringComparer.OrdinalIgnoreCase)
            {
                // Eyes & Brows (EyeLook* channels bypass Stage 1 offset/deadzone so opposing pairs
                // naturally cancel common-mode sensor floor inside EyeResolver without clipping small glances)
                [nameof(PicoShape.EyeWideL)] = new() { Offset = 0.060f, Deadzone = 0.006f, Gain = 1.15f, Gamma = 0.92f },
                [nameof(PicoShape.EyeWideR)] = new() { Offset = 0.064f, Deadzone = 0.006f, Gain = 1.55f, Gamma = 0.88f },
                [nameof(PicoShape.EyeSquintL)] = new() { Offset = 0.030f, Deadzone = 0.006f, Gain = 2.20f, Gamma = 0.85f },
                [nameof(PicoShape.EyeSquintR)] = new() { Offset = 0.044f, Deadzone = 0.006f, Gain = 2.00f, Gamma = 0.85f },
                [nameof(PicoShape.BrowInnerUp)] = new() { Offset = 0.079f, Deadzone = 0.015f, Gain = 1.45f, Gamma = 0.90f },
                [nameof(PicoShape.BrowOuterUpL)] = new() { Offset = 0.103f, Deadzone = 0.015f, Gain = 1.20f, Gamma = 0.92f },
                [nameof(PicoShape.BrowOuterUpR)] = new() { Offset = 0.095f, Deadzone = 0.015f, Gain = 1.60f, Gamma = 0.88f },
                [nameof(PicoShape.BrowDownL)] = new() { Offset = 0.025f, Deadzone = 0.015f, Gain = 1.65f, Gamma = 0.88f },
                [nameof(PicoShape.BrowDownR)] = new() { Offset = 0.046f, Deadzone = 0.015f, Gain = 1.60f, Gamma = 0.88f },

                // Cheeks & Nose
                [nameof(PicoShape.CheekSquintL)] = new() { Offset = 0.062f, Deadzone = 0.015f, Gain = 1.45f, Gamma = 0.90f },
                [nameof(PicoShape.CheekSquintR)] = new() { Offset = 0.111f, Deadzone = 0.015f, Gain = 1.30f, Gamma = 0.90f },
                [nameof(PicoShape.CheekPuff)] = new() { Offset = 0.036f, Deadzone = 0.015f, Gain = 1.60f, Gamma = 0.85f },
                [nameof(PicoShape.NoseSneerL)] = new() { Offset = 0.069f, Deadzone = 0.015f, Gain = 1.35f, Gamma = 0.90f },
                [nameof(PicoShape.NoseSneerR)] = new() { Offset = 0.078f, Deadzone = 0.015f, Gain = 1.40f, Gamma = 0.90f },

                // Jaw & Mouth (heavy neutral baseline removal + muted channel recovery)
                [nameof(PicoShape.JawOpen)] = new() { Offset = 0.120f, Deadzone = 0.015f, Gain = 1.10f, Gamma = 0.92f },
                [nameof(PicoShape.JawLeft)] = new() { Offset = 0.051f, Deadzone = 0.015f, Gain = 1.20f, Gamma = 0.95f },
                [nameof(PicoShape.JawRight)] = new() { Offset = 0.047f, Deadzone = 0.015f, Gain = 1.35f, Gamma = 0.90f },
                [nameof(PicoShape.MouthClose)] = new() { Offset = 0.254f, Deadzone = 0.020f, Gain = 1.35f, Gamma = 0.92f },
                [nameof(PicoShape.MouthShrugUpper)] = new() { Offset = 0.336f, Deadzone = 0.025f, Gain = 1.15f, Gamma = 0.92f },
                [nameof(PicoShape.MouthShrugLower)] = new() { Offset = 0.193f, Deadzone = 0.020f, Gain = 1.35f, Gamma = 0.90f },
                [nameof(PicoShape.MouthPucker)] = new() { Offset = 0.283f, Deadzone = 0.020f, Gain = 1.15f, Gamma = 0.90f },
                [nameof(PicoShape.MouthFunnel)] = new() { Offset = 0.036f, Deadzone = 0.015f, Gain = 2.20f, Gamma = 0.85f },
                [nameof(PicoShape.MouthRollUpper)] = new() { Offset = 0.035f, Deadzone = 0.015f, Gain = 1.50f, Gamma = 0.90f },
                [nameof(PicoShape.MouthRollLower)] = new() { Offset = 0.192f, Deadzone = 0.020f, Gain = 1.15f, Gamma = 0.92f },
                [nameof(PicoShape.MouthUpperUpL)] = new() { Offset = 0.199f, Deadzone = 0.015f, Gain = 1.45f, Gamma = 0.90f },
                [nameof(PicoShape.MouthUpperUpR)] = new() { Offset = 0.133f, Deadzone = 0.015f, Gain = 1.60f, Gamma = 0.90f },
                [nameof(PicoShape.MouthLowerDownL)] = new() { Offset = 0.058f, Deadzone = 0.015f, Gain = 1.45f, Gamma = 0.90f },
                [nameof(PicoShape.MouthLowerDownR)] = new() { Offset = 0.010f, Deadzone = 0.015f, Gain = 1.75f, Gamma = 0.88f },
                [nameof(PicoShape.MouthLeft)] = new() { Offset = 0.059f, Deadzone = 0.015f, Gain = 1.25f, Gamma = 0.92f },
                [nameof(PicoShape.MouthRight)] = new() { Offset = 0.129f, Deadzone = 0.015f, Gain = 1.40f, Gamma = 0.92f },
                [nameof(PicoShape.MouthSmileL)] = new() { Offset = 0.070f, Deadzone = 0.015f, Gain = 1.65f, Gamma = 0.88f },
                [nameof(PicoShape.MouthSmileR)] = new() { Offset = 0.081f, Deadzone = 0.015f, Gain = 1.40f, Gamma = 0.90f },
                [nameof(PicoShape.MouthFrownL)] = new() { Offset = 0.037f, Deadzone = 0.015f, Gain = 1.40f, Gamma = 0.90f },
                [nameof(PicoShape.MouthFrownR)] = new() { Offset = 0.010f, Deadzone = 0.015f, Gain = 1.40f, Gamma = 0.90f },
                [nameof(PicoShape.MouthStretchL)] = new() { Offset = 0.141f, Deadzone = 0.015f, Gain = 1.50f, Gamma = 0.90f },
                [nameof(PicoShape.MouthStretchR)] = new() { Offset = 0.116f, Deadzone = 0.015f, Gain = 1.50f, Gamma = 0.90f },
                [nameof(PicoShape.MouthDimpleL)] = new() { Offset = 0.036f, Deadzone = 0.015f, Gain = 1.30f, Gamma = 0.90f },
                [nameof(PicoShape.MouthDimpleR)] = new() { Offset = 0.033f, Deadzone = 0.015f, Gain = 1.85f, Gamma = 0.88f },
                [nameof(PicoShape.MouthPressL)] = new() { Offset = 0.023f, Deadzone = 0.015f, Gain = 2.20f, Gamma = 0.85f },
                [nameof(PicoShape.MouthPressR)] = new() { Offset = 0.014f, Deadzone = 0.015f, Gain = 2.20f, Gamma = 0.85f }
            }
        };

        cfg.ValidateAndSanitize();
        return cfg;
    }

    public static PicoSpaceProConfig Load(string json, HeadsetProfile? headset = null) => Load(json, out _, headset);

    // Resolve sparse fields before deserializing. A CLR default cannot tell an omitted
    // field from an explicit zero. This path is shared by the host, Studio and replay.
    public static PicoSpaceProConfig Load(string json, out List<string> warnings, HeadsetProfile? headset = null)
    {
        headset ??= HeadsetProfile.PicoSpacePro;
        var options = PicoSpaceProConfig.SerializerOptions;
        var nodes = new JsonNodeOptions { PropertyNameCaseInsensitive = true };
        var source = JsonNode.Parse(json, nodes, new JsonDocumentOptions
        {
            AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip
        }) as JsonObject ?? throw new JsonException("Expected a configuration object.");
        int version = source["SchemaVersion"]?.GetValue<int>()
            ?? (headset.HasLegacySchema ? 1 : PicoSpaceProConfig.CurrentSchema);
        if (version > PicoSpaceProConfig.CurrentSchema || (version < PicoSpaceProConfig.CurrentSchema && !headset.HasLegacySchema)) throw new JsonException("Unsupported schema.");
        var name = source["Preset"]?.GetValue<string>() ?? headset.DefaultPreset;
        var mode = source["CalibrationMode"]?.Deserialize<CalibrationMode>(options)
            ?? CreatePreset(name, headset).CalibrationMode;
        if (mode == CalibrationMode.Legacy && !headset.HasLegacySchema) throw new JsonException("Invalid calibration mode.");
        bool migrate = version < 2 && source["CalibrationMode"] == null;
        bool oldRaw = migrate && mode == CalibrationMode.Raw;
        if (migrate && mode is CalibrationMode.Auto or CalibrationMode.Raw)
        {
            var template = oldRaw ? CreateRawNeutral() : CreateLegacy();
            var candidate = Overlay(template);
            // Routing, display name and external tongue ownership are independent of calibration.
            bool shipped = (oldRaw || name.Equals(PspDefaultName, StringComparison.OrdinalIgnoreCase))
                && Same(candidate.Eye, template.Eye) && Same(candidate.Filter, template.Filter)
                && Same(candidate.Coupling, template.Coupling) && Same(candidate.Tongue, template.Tongue)
                && Same(candidate.Symmetry, template.Symmetry)
                && candidate.Channels != null && candidate.Channels.Count == template.Channels.Count
                && candidate.Channels.All(kv => template.Channels.TryGetValue(kv.Key, out var c) && Same(kv.Value, c));
            if (shipped)
            {
                source.Remove("Eye");
                source.Remove("Channels");
            }
            else mode = CalibrationMode.Legacy;
        }

        var baseline = mode switch
        {
            CalibrationMode.Auto => headset.CreateDefault(),
            CalibrationMode.Personal => CreatePersonal(headset),
            CalibrationMode.Raw => CreateRawNeutral(),
            CalibrationMode.Legacy when oldRaw => CreateRawNeutral(),
            CalibrationMode.Legacy when migrate => CreateV1Overrides(),
            CalibrationMode.Legacy => CreateLegacy(),
            _ => throw new JsonException("Invalid calibration mode.")
        };
        var result = Overlay(baseline);
        result.SchemaVersion = PicoSpaceProConfig.CurrentSchema;
        result.CalibrationMode = mode;
        if (mode != CalibrationMode.Legacy) result.Preset = baseline.Preset;
        warnings = result.ValidateAndSanitize();
        return result;

        bool Same<T>(T a, T b) => JsonSerializer.Serialize(a, options) == JsonSerializer.Serialize(b, options);

        PicoSpaceProConfig Overlay(PicoSpaceProConfig preset)
        {
            var target = JsonNode.Parse(JsonSerializer.Serialize(preset, options), nodes)!.AsObject();
            // A v1 channel map was authoritative, including omissions and partial curves.
            if (migrate && source.ContainsKey("Channels")) target.Remove("Channels");
            Merge(target, source);
            return target.Deserialize<PicoSpaceProConfig>(options) ?? throw new JsonException();
        }
    }

    // v1 live JSON used the original CLR defaults for omitted fields. A custom sparse
    // file never opted into the shipped 40 curves merely by naming PspDefault.
    private static PicoSpaceProConfig CreateV1Overrides() => new()
    {
        CalibrationMode = CalibrationMode.Legacy,
        AutoFace = false, AutoEye = false,
        SmileBlinkCompensation = false,
        Eye = new EyeConfig
        {
            EyelidGazeCoupling = new() { DownwardDroopWeight = 0.12f },
            WinkLatch = new() { TriggerHigh = 0.65f, TriggerLow = 0.30f, CollapseLow = 0.35f, SymmetryBand = 0.10f }
        }
    };

    private static void Merge(JsonObject target, JsonObject source)
    {
        foreach (var (key, value) in source)
        {
            if (value is JsonObject child && target[key] is JsonObject existing)
                Merge(existing, child);
            else
                target[key] = value == null ? null : JsonNode.Parse(value.ToJsonString());
        }
    }
}
