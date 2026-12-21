using VRCFT.PicoSpacePro.Protocol;

namespace VRCFT.PicoSpacePro.Configuration;

public static class ConfigPresets
{
    public const string RawNeutralName = "RawNeutral";
    public const string PspDefaultName = "PspDefault";

    public static PicoSpaceProConfig CreatePreset(string? presetName)
    {
        if (string.Equals(presetName, RawNeutralName, StringComparison.OrdinalIgnoreCase))
        {
            return CreateRawNeutral();
        }

        return CreatePspDefault();
    }

    /// <summary>
    /// Unboosted, unfiltered pass-through baseline for A/B comparison against tuned PSP presets.
    /// </summary>
    public static PicoSpaceProConfig CreateRawNeutral()
    {
        return new PicoSpaceProConfig
        {
            Preset = RawNeutralName,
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

    /// <summary>
    /// Empirically tuned PICO Space Pro preset derived from real PICO Connect 20.6.7 TMP
    /// 10-stage captures: removes heavy neutral baseline drift, compensates constant blink floor
    /// (0.1235 -> full openness 1.0 at rest), restores muted vertical gaze & asymmetric L/R ranges,
    /// and smooths near-binary TongueOut into a continuous envelope.
    /// </summary>
    public static PicoSpaceProConfig CreatePspDefault()
    {
        var cfg = new PicoSpaceProConfig
        {
            Preset = PspDefaultName,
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

    /// <summary>
    /// Merges channel overrides from a loaded config on top of its declared base preset when Channels is sparse.
    /// </summary>
    public static PicoSpaceProConfig ApplyPresetDefaultsIfMissing(PicoSpaceProConfig loaded)
    {
        if (string.Equals(loaded.Preset, RawNeutralName, StringComparison.OrdinalIgnoreCase))
        {
            loaded.ValidateAndSanitize();
            return loaded;
        }

        PicoSpaceProConfig preset = CreatePreset(loaded.Preset);
        if (loaded.Channels.Count == 0)
        {
            foreach ((string key, ChannelCurveConfig curve) in preset.Channels)
            {
                loaded.Channels[key] = curve.Clone();
            }
        }

        loaded.ValidateAndSanitize();
        return loaded;
    }
}
