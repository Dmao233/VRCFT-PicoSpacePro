using System.Text.Json;
using System.Text.Json.Serialization;
using VRCFT.PicoSpacePro.Protocol;

namespace VRCFT.PicoSpacePro.Configuration;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum CalibrationMode { Auto, Personal, Raw, Legacy }

/// <summary>The live config schema of both modules. Defaults that depend on the headset come from its profile.</summary>
public sealed class PicoSpaceProConfig
{
    public const int CurrentSchema = 2;
    public int SchemaVersion { get; set; } = CurrentSchema;
    public CalibrationMode CalibrationMode { get; set; } = CalibrationMode.Auto;
    public bool AutoFace { get; set; } = true;

    /// <summary>Auto only. When false, eyes use the static Eye thresholds and rest offsets.</summary>
    public bool AutoEye { get; set; } = true;

    /// <summary>
    /// Personal only. Keeps the expression response of Auto after the channel curves.
    /// Set when a session is saved, so the avatar looks the same before and after.
    /// </summary>
    public bool SessionResponse { get; set; }
    public bool SmileBlinkCompensation { get; set; } = true;
    public float SmileBlinkSlope { get; set; } = 0.55f;
    public float SmileBlinkCap { get; set; } = 0.30f;
    public int RecenterNonce { get; set; }
    public string Preset { get; set; } = "PspDefault";
    public string? ModuleDisplayName { get; set; }
    public TransportConfig Transport { get; set; } = new();
    public EyeConfig Eye { get; set; } = new();
    public FilterConfig Filter { get; set; } = new();
    public SymmetryConfig Symmetry { get; set; } = new();
    public CouplingConfig Coupling { get; set; } = new();
    public TongueConfig Tongue { get; set; } = new();
    public ExternalTongueConfig ExternalTongue { get; set; } = new();

    /// <summary>
    /// Per-PicoShape response curve overrides keyed by PicoShape enum name (case-insensitive).
    /// </summary>
    public Dictionary<string, ChannelCurveConfig> Channels { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public List<string> ValidateAndSanitize()
    {
        var warnings = new List<string>();

        Transport ??= new TransportConfig();
        Eye ??= new EyeConfig();
        Filter ??= new FilterConfig();
        Symmetry ??= new SymmetryConfig();
        Coupling ??= new CouplingConfig();
        Tongue ??= new TongueConfig();
        ExternalTongue ??= new ExternalTongueConfig();
        Channels ??= new Dictionary<string, ChannelCurveConfig>(StringComparer.OrdinalIgnoreCase);

        if (SchemaVersion != CurrentSchema || !Enum.IsDefined(CalibrationMode))
            throw new JsonException("Unsupported schema or calibration mode.");

        SmileBlinkSlope = SanitizeRange(SmileBlinkSlope, 0f, 1f, 0.55f, nameof(SmileBlinkSlope), warnings);
        SmileBlinkCap = SanitizeRange(SmileBlinkCap, 0f, 0.30f, 0.30f, nameof(SmileBlinkCap), warnings);
        if (Eye.BlinkOpenThresholdL is float left)
            Eye.BlinkOpenThresholdL = SanitizeRange(left, 0f, 0.45f, 0.12f, "Eye.BlinkOpenThresholdL", warnings);
        if (Eye.BlinkOpenThresholdR is float right)
            Eye.BlinkOpenThresholdR = SanitizeRange(right, 0f, 0.45f, 0.12f, "Eye.BlinkOpenThresholdR", warnings);

        if (Transport.Header16Port is < 1 or > 65535)
        {
            warnings.Add($"Invalid Transport.Header16Port {Transport.Header16Port}; reset to 29765.");
            Transport.Header16Port = 29765;
        }

        if (Transport.BodyOnlyPort is < 1 or > 65535)
        {
            warnings.Add($"Invalid Transport.BodyOnlyPort {Transport.BodyOnlyPort}; reset to 29763.");
            Transport.BodyOnlyPort = 29763;
        }

        if (Transport.StaleTimeoutMs < 100)
        {
            warnings.Add($"Transport.StaleTimeoutMs {Transport.StaleTimeoutMs} too low; clamped to 100.");
            Transport.StaleTimeoutMs = 100;
        }

        Eye.GazeGainX = SanitizeRange(Eye.GazeGainX, 0.1f, 4.0f, 1.35f, "Eye.GazeGainX", warnings);
        Eye.GazeGainY = SanitizeRange(Eye.GazeGainY, 0.1f, 4.0f, 2.00f, "Eye.GazeGainY", warnings);
        Eye.GazeGainUp = SanitizeRange(Eye.GazeGainUp, 0f, 5.0f, 0f, "Eye.GazeGainUp", warnings);
        Eye.GazeGainDown = SanitizeRange(Eye.GazeGainDown, 0f, 5.0f, 0f, "Eye.GazeGainDown", warnings);
        Eye.GazeRestOffsetX = SanitizeRange(Eye.GazeRestOffsetX, -0.3f, 0.3f, 0f, "Eye.GazeRestOffsetX", warnings);
        Eye.GazeRestOffsetY = SanitizeRange(Eye.GazeRestOffsetY, -0.3f, 0.3f, 0f, "Eye.GazeRestOffsetY", warnings);
        Eye.GazeDeadzone = SanitizeRange(Eye.GazeDeadzone, 0f, 0.25f, 0.003f, "Eye.GazeDeadzone", warnings);
        Eye.GazeFilterMinCutoff = SanitizeRange(Eye.GazeFilterMinCutoff, 0.05f, 60f, 7.0f, "Eye.GazeFilterMinCutoff", warnings);
        Eye.GazeFilterBeta = SanitizeRange(Eye.GazeFilterBeta, 0f, 200f, 40.0f, "Eye.GazeFilterBeta", warnings);
        Eye.GazeFilterDCutoff = SanitizeRange(Eye.GazeFilterDCutoff, 0.05f, 60f, 3.5f, "Eye.GazeFilterDCutoff", warnings);
        Eye.OpennessBias = SanitizeRange(Eye.OpennessBias, -0.5f, 0.5f, 0f, "Eye.OpennessBias", warnings);
        Eye.OpennessGamma = SanitizeRange(Eye.OpennessGamma, 0.2f, 4.0f, 1.0f, "Eye.OpennessGamma", warnings);
        Eye.BlinkOpenThreshold = SanitizeRange(Eye.BlinkOpenThreshold, 0f, 0.45f, 0.125f, "Eye.BlinkOpenThreshold", warnings);
        Eye.BlinkClosedThreshold = SanitizeRange(Eye.BlinkClosedThreshold, 0.5f, 1.0f, 0.85f, "Eye.BlinkClosedThreshold", warnings);
        Eye.Vrcft5NeutralPupilMm = SanitizeRange(Eye.Vrcft5NeutralPupilMm, 1.0f, 8.0f, 3.5f, "Eye.Vrcft5NeutralPupilMm", warnings);

        Eye.Dynamics ??= new EyeGazeDynamicsConfig();
        Eye.Dynamics.SaccadeSpeedThreshold = SanitizeRange(Eye.Dynamics.SaccadeSpeedThreshold, 0.05f, 20.0f, 0.80f, "Eye.Dynamics.SaccadeSpeedThreshold", warnings);
        Eye.Dynamics.SaccadeStepThreshold = SanitizeRange(Eye.Dynamics.SaccadeStepThreshold, 0.001f, 0.5f, 0.015f, "Eye.Dynamics.SaccadeStepThreshold", warnings);
        Eye.Dynamics.SaccadeFrequencyHz = SanitizeRange(Eye.Dynamics.SaccadeFrequencyHz, 2.0f, 60.0f, 22.0f, "Eye.Dynamics.SaccadeFrequencyHz", warnings);
        Eye.Dynamics.FixationFrequencyHz = SanitizeRange(Eye.Dynamics.FixationFrequencyHz, 0.5f, 30.0f, 6.5f, "Eye.Dynamics.FixationFrequencyHz", warnings);
        if (Eye.Dynamics.SaccadeFrequencyHz < Eye.Dynamics.FixationFrequencyHz)
        {
            Eye.Dynamics.SaccadeFrequencyHz = Eye.Dynamics.FixationFrequencyHz;
        }
        Eye.Dynamics.StateBlendTimeMs = SanitizeRange(Eye.Dynamics.StateBlendTimeMs, 5.0f, 500.0f, 45.0f, "Eye.Dynamics.StateBlendTimeMs", warnings);
        Eye.Dynamics.GapResetMs = SanitizeRange(Eye.Dynamics.GapResetMs, 50.0f, 1000.0f, 150.0f, "Eye.Dynamics.GapResetMs", warnings);

        Eye.Conjugate ??= new EyeConjugateConfig();
        Eye.Conjugate.ConjugateWeightX = SanitizeRange(Eye.Conjugate.ConjugateWeightX, 0f, 1.0f, 0.55f, "Eye.Conjugate.ConjugateWeightX", warnings);
        Eye.Conjugate.ConjugateWeightY = SanitizeRange(Eye.Conjugate.ConjugateWeightY, 0f, 1.0f, 0.80f, "Eye.Conjugate.ConjugateWeightY", warnings);
        Eye.Conjugate.MaxVergenceDelta = SanitizeRange(Eye.Conjugate.MaxVergenceDelta, 0f, 0.5f, 0.15f, "Eye.Conjugate.MaxVergenceDelta", warnings);

        Eye.EyelidGazeCoupling ??= new EyeEyelidGazeCouplingConfig();
        Eye.EyelidGazeCoupling.DownwardDroopWeight = SanitizeRange(Eye.EyelidGazeCoupling.DownwardDroopWeight, 0f, 0.40f, 0f, "Eye.EyelidGazeCoupling.DownwardDroopWeight", warnings);
        Eye.EyelidGazeCoupling.UpwardLiftWeight = SanitizeRange(Eye.EyelidGazeCoupling.UpwardLiftWeight, 0f, 0.20f, 0.05f, "Eye.EyelidGazeCoupling.UpwardLiftWeight", warnings);
        Eye.EyelidGazeCoupling.MaxDownwardDroop = SanitizeRange(Eye.EyelidGazeCoupling.MaxDownwardDroop, 0f, 0.40f, 0.18f, "Eye.EyelidGazeCoupling.MaxDownwardDroop", warnings);

        Eye.AdaptiveBaseline ??= new EyeAdaptiveBaselineConfig();
        Eye.AdaptiveBaseline.SettleSeconds = SanitizeRange(Eye.AdaptiveBaseline.SettleSeconds, 0.2f, 10.0f, 1.5f, "Eye.AdaptiveBaseline.SettleSeconds", warnings);
        Eye.AdaptiveBaseline.CenterRadius = SanitizeRange(Eye.AdaptiveBaseline.CenterRadius, 0.02f, 0.35f, 0.12f, "Eye.AdaptiveBaseline.CenterRadius", warnings);
        Eye.AdaptiveBaseline.MaxGazeSpeed = SanitizeRange(Eye.AdaptiveBaseline.MaxGazeSpeed, 0.01f, 2.0f, 0.15f, "Eye.AdaptiveBaseline.MaxGazeSpeed", warnings);
        Eye.AdaptiveBaseline.MaxBlinkForRest = SanitizeRange(Eye.AdaptiveBaseline.MaxBlinkForRest, 0.05f, 0.60f, 0.28f, "Eye.AdaptiveBaseline.MaxBlinkForRest", warnings);
        Eye.AdaptiveBaseline.MaxFaceActivity = SanitizeRange(Eye.AdaptiveBaseline.MaxFaceActivity, 0.02f, 0.60f, 0.18f, "Eye.AdaptiveBaseline.MaxFaceActivity", warnings);
        Eye.AdaptiveBaseline.TimeConstantSeconds = SanitizeRange(Eye.AdaptiveBaseline.TimeConstantSeconds, 2.0f, 120.0f, 25.0f, "Eye.AdaptiveBaseline.TimeConstantSeconds", warnings);
        Eye.AdaptiveBaseline.MaxGazeDriftCorrection = SanitizeRange(Eye.AdaptiveBaseline.MaxGazeDriftCorrection, 0f, 0.15f, 0.06f, "Eye.AdaptiveBaseline.MaxGazeDriftCorrection", warnings);
        Eye.AdaptiveBaseline.MaxBlinkFloorCorrection = SanitizeRange(Eye.AdaptiveBaseline.MaxBlinkFloorCorrection, 0f, 0.10f, 0.04f, "Eye.AdaptiveBaseline.MaxBlinkFloorCorrection", warnings);

        Eye.WinkLatch ??= new EyeWinkLatchConfig();
        Eye.WinkLatch.TriggerHigh = SanitizeRange(Eye.WinkLatch.TriggerHigh, 0.45f, 0.95f, 0.65f, "Eye.WinkLatch.TriggerHigh", warnings);
        Eye.WinkLatch.TriggerLow = SanitizeRange(Eye.WinkLatch.TriggerLow, 0.05f, 0.50f, 0.30f, "Eye.WinkLatch.TriggerLow", warnings);
        Eye.WinkLatch.CollapseLow = SanitizeRange(Eye.WinkLatch.CollapseLow, 0.15f, 0.60f, 0.35f, "Eye.WinkLatch.CollapseLow", warnings);
        if (Eye.WinkLatch.CollapseLow >= Eye.WinkLatch.TriggerHigh)
        {
            Eye.WinkLatch.CollapseLow = MathF.Max(0.15f, Eye.WinkLatch.TriggerHigh - 0.10f);
        }
        Eye.WinkLatch.SymmetryBand = SanitizeRange(Eye.WinkLatch.SymmetryBand, 0.02f, 0.30f, 0.10f, "Eye.WinkLatch.SymmetryBand", warnings);
        Eye.WinkLatch.MaxHoldSeconds = SanitizeRange(Eye.WinkLatch.MaxHoldSeconds, 0.2f, 15.0f, 4.0f, "Eye.WinkLatch.MaxHoldSeconds", warnings);

        Filter.MinCutoff = SanitizeRange(Filter.MinCutoff, 0.05f, 60f, 1.8f, "Filter.MinCutoff", warnings);
        Filter.Beta = SanitizeRange(Filter.Beta, 0f, 200f, 8.0f, "Filter.Beta", warnings);
        Filter.DCutoff = SanitizeRange(Filter.DCutoff, 0.05f, 60f, 1.0f, "Filter.DCutoff", warnings);
        Filter.BypassChannels ??= [];

        Symmetry.BlendFactor = SanitizeRange(Symmetry.BlendFactor, 0f, 1f, 0.25f, "Symmetry.BlendFactor", warnings);
        Symmetry.MaxDeltaForBlend = SanitizeRange(Symmetry.MaxDeltaForBlend, 0.05f, 1f, 0.35f, "Symmetry.MaxDeltaForBlend", warnings);

        Coupling.FrownJawAttenuation = SanitizeRange(Coupling.FrownJawAttenuation, 0f, 1f, 0.45f, "Coupling.FrownJawAttenuation", warnings);
        Coupling.SmileRollSuppression = SanitizeRange(Coupling.SmileRollSuppression, 0f, 1f, 0.50f, "Coupling.SmileRollSuppression", warnings);
        Coupling.SquintBlinkProtection = SanitizeRange(Coupling.SquintBlinkProtection, 0f, 1f, 0.70f, "Coupling.SquintBlinkProtection", warnings);
        Coupling.BrowInnerDownSeparation = SanitizeRange(Coupling.BrowInnerDownSeparation, 0f, 1f, 0.60f, "Coupling.BrowInnerDownSeparation", warnings);
        Coupling.MouthLeftRightDifferentialStrength = SanitizeRange(Coupling.MouthLeftRightDifferentialStrength, 0f, 1.5f, 1.0f, "Coupling.MouthLeftRightDifferentialStrength", warnings);

        Tongue.ActivationFloor = SanitizeRange(Tongue.ActivationFloor, 0f, 0.5f, 0.06f, "Tongue.ActivationFloor", warnings);
        Tongue.Gain = SanitizeRange(Tongue.Gain, 0.1f, 4.0f, 1.15f, "Tongue.Gain", warnings);
        Tongue.Gamma = SanitizeRange(Tongue.Gamma, 0.2f, 4.0f, 0.85f, "Tongue.Gamma", warnings);
        Tongue.RiseTimeMs = SanitizeRange(Tongue.RiseTimeMs, 0f, 500f, 45f, "Tongue.RiseTimeMs", warnings);
        Tongue.FallTimeMs = SanitizeRange(Tongue.FallTimeMs, 0f, 1000f, 120f, "Tongue.FallTimeMs", warnings);
        Tongue.HoldMs = SanitizeRange(Tongue.HoldMs, 0f, 1000f, 90f, "Tongue.HoldMs", warnings);
        Tongue.HoldReleaseThreshold = SanitizeRange(Tongue.HoldReleaseThreshold, 0f, 0.8f, 0.12f, "Tongue.HoldReleaseThreshold", warnings);

        if (ExternalTongue.Port is < 1 or > 65535)
        {
            warnings.Add($"Invalid ExternalTongue.Port {ExternalTongue.Port}; reset to 45682.");
            ExternalTongue.Port = 45682;
        }

        if (ExternalTongue.TimeoutMs < 50)
        {
            ExternalTongue.TimeoutMs = 50;
        }

        var normalizedChannels = new Dictionary<string, ChannelCurveConfig>(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, ChannelCurveConfig curve) in Channels)
        {
            if (!Enum.TryParse<PicoShape>(key, ignoreCase: true, out PicoShape shape) || !Enum.IsDefined(shape))
            {
                warnings.Add($"Unknown PicoShape channel '{key}' in Channels; ignored.");
                continue;
            }

            if (curve == null)
            {
                continue;
            }

            curve.Offset = SanitizeRange(curve.Offset, -0.5f, 0.8f, 0f, $"Channels.{shape}.Offset", warnings);
            curve.Deadzone = SanitizeRange(curve.Deadzone, 0f, 0.5f, 0f, $"Channels.{shape}.Deadzone", warnings);
            curve.Gain = SanitizeRange(curve.Gain, 0f, 5.0f, 1.0f, $"Channels.{shape}.Gain", warnings);
            curve.Gamma = SanitizeRange(curve.Gamma, 0.2f, 4.0f, 1.0f, $"Channels.{shape}.Gamma", warnings);
            curve.Min = SanitizeRange(curve.Min, 0f, 1f, 0f, $"Channels.{shape}.Min", warnings);
            curve.Max = SanitizeRange(curve.Max, 0f, 1f, 1f, $"Channels.{shape}.Max", warnings);
            if (curve.Max < curve.Min)
            {
                (curve.Min, curve.Max) = (curve.Max, curve.Min);
            }

            normalizedChannels[shape.ToString()] = curve;
        }

        if (CalibrationMode == CalibrationMode.Auto &&
            ((AutoEye && (Eye.GazeRestOffsetX != 0 || Eye.GazeRestOffsetY != 0)) ||
             normalizedChannels.Values.Any(c => c.Offset != 0 || c.Gain != 1 ||
                 c.Deadzone != 0 || c.Gamma != 1 || c.Min != 0 || c.Max != 1)))
            throw new JsonException("Auto requires identity channel curves and zero gaze offsets. Use Personal for fitted values.");

        if (CalibrationMode != CalibrationMode.Auto) AutoFace = AutoEye = false;
        if (CalibrationMode != CalibrationMode.Personal) SessionResponse = false;
        if (CalibrationMode is CalibrationMode.Personal or CalibrationMode.Raw) Eye.AdaptiveBaseline.Enabled = false;
        Channels = normalizedChannels;
        return warnings;
    }

    public ChannelCurveConfig[] BuildChannelCurveTable()
    {
        var table = new ChannelCurveConfig[PicoShapeConstants.ShapeCount];
        for (int i = 0; i < table.Length; i++)
        {
            string name = ((PicoShape)i).ToString();
            table[i] = Channels.TryGetValue(name, out ChannelCurveConfig? cfg)
                ? cfg.Clone()
                : new ChannelCurveConfig();
        }

        return table;
    }

    public bool[] BuildFilterBypassTable()
    {
        var table = new bool[PicoShapeConstants.ShapeCount];
        if (Filter.BypassChannels != null)
        {
            foreach (string name in Filter.BypassChannels)
            {
                if (Enum.TryParse<PicoShape>(name, ignoreCase: true, out PicoShape shape) && Enum.IsDefined(shape))
                {
                    table[(int)shape] = true;
                }
            }
        }

        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            string name = ((PicoShape)i).ToString();
            if (Channels.TryGetValue(name, out ChannelCurveConfig? cfg) && cfg.BypassFilter)
            {
                table[i] = true;
            }
        }

        return table;
    }

    private static float SanitizeRange(float value, float min, float max, float fallback, string name, List<string> warnings)
    {
        if (!float.IsFinite(value))
        {
            warnings.Add($"Non-finite value for {name}; reset to {fallback}.");
            return fallback;
        }

        if (value < min || value > max)
        {
            float clamped = Math.Clamp(value, min, max);
            warnings.Add($"Out-of-range value {value} for {name}; clamped to {clamped}.");
            return clamped;
        }

        return value;
    }
}

public sealed class TransportConfig
{
    public int Header16Port { get; set; } = 29765;
    public int BodyOnlyPort { get; set; } = 29763;
    public bool EnableHeader16 { get; set; } = true;
    public bool EnableBodyOnly { get; set; } = true;
    public bool LocalOnly { get; set; } = true;
    public int StaleTimeoutMs { get; set; } = 1500;
    public bool DeduplicateTimestamps { get; set; } = true;
}

public sealed class EyeConfig
{
    public float GazeGainX { get; set; } = 1.35f;
    public float GazeGainY { get; set; } = 1.80f;

    /// <summary>Optional asymmetric upward gaze gain; when &lt;= 0, falls back to GazeGainY.</summary>
    public float GazeGainUp { get; set; }

    /// <summary>Optional asymmetric downward gaze gain; when &lt;= 0, falls back to GazeGainY.</summary>
    public float GazeGainDown { get; set; }

    /// <summary>Optional differential horizontal rest offset subtracted after (In - Out) / (Out - In).</summary>
    public float GazeRestOffsetX { get; set; }

    /// <summary>Optional differential vertical rest offset subtracted after (Up - Down).</summary>
    public float GazeRestOffsetY { get; set; }

    public float GazeDeadzone { get; set; } = 0.003f;
    public bool EnableGazeFilter { get; set; } = true;
    public float GazeFilterMinCutoff { get; set; } = 7.0f;
    public float GazeFilterBeta { get; set; } = 40.0f;
    public float GazeFilterDCutoff { get; set; } = 3.5f;

    /// <summary>Positive values counteract half-closed rest eyes on PICO Space Pro.</summary>
    public float OpennessBias { get; set; } = 0.0f;
    public float OpennessGamma { get; set; } = 1.0f;
    public float? BlinkOpenThresholdL { get; set; }
    public float? BlinkOpenThresholdR { get; set; }
    public float BlinkOpenThreshold { get; set; } = 0.125f;
    public float BlinkClosedThreshold { get; set; } = 0.85f;

    /// <summary>Neutral pupil diameter written ONLY on VRCFT &lt; 6.0. VRCFT &gt;= 6.0 always receives 0f.</summary>
    public float Vrcft5NeutralPupilMm { get; set; } = 3.5f;

    public EyeGazeDynamicsConfig Dynamics { get; set; } = new();
    public EyeConjugateConfig Conjugate { get; set; } = new();
    public EyeEyelidGazeCouplingConfig EyelidGazeCoupling { get; set; } = new();
    public EyeAdaptiveBaselineConfig AdaptiveBaseline { get; set; } = new();
    public EyeWinkLatchConfig WinkLatch { get; set; } = new();
}

public sealed class EyeGazeDynamicsConfig
{
    public bool Enabled { get; set; } = true;
    public float SaccadeSpeedThreshold { get; set; } = 0.80f;
    public float SaccadeStepThreshold { get; set; } = 0.015f;
    public float SaccadeFrequencyHz { get; set; } = 22.0f;
    public float FixationFrequencyHz { get; set; } = 6.5f;
    public float StateBlendTimeMs { get; set; } = 45.0f;
    public float GapResetMs { get; set; } = 150.0f;
}

public sealed class EyeConjugateConfig
{
    public bool Enabled { get; set; } = true;
    public float ConjugateWeightX { get; set; } = 0.55f;
    public float ConjugateWeightY { get; set; } = 0.80f;
    public float MaxVergenceDelta { get; set; } = 0.15f;

    /// <summary>
    /// For headsets with one camera per eye. A closing eye loses its pupil and reports a wild gaze, so it is
    /// handed over to the eye that is still open instead of pulling that eye along.
    /// </summary>
    public bool FollowOpenEye { get; set; }
}

public sealed class EyeEyelidGazeCouplingConfig
{
    public bool Enabled { get; set; } = true;
    public float DownwardDroopWeight { get; set; }
    public float UpwardLiftWeight { get; set; } = 0.05f;
    public float MaxDownwardDroop { get; set; } = 0.18f;
}

public sealed class EyeAdaptiveBaselineConfig
{
    public bool Enabled { get; set; } = true;
    public float SettleSeconds { get; set; } = 1.5f;
    public float CenterRadius { get; set; } = 0.12f;
    public float MaxGazeSpeed { get; set; } = 0.15f;
    public float MaxBlinkForRest { get; set; } = 0.28f;
    public float MaxFaceActivity { get; set; } = 0.18f;
    public float TimeConstantSeconds { get; set; } = 25.0f;
    public float MaxGazeDriftCorrection { get; set; } = 0.06f;
    public float MaxBlinkFloorCorrection { get; set; } = 0.04f;
}

public sealed class EyeWinkLatchConfig
{
    public bool Enabled { get; set; } = true;
    public float TriggerHigh { get; set; } = 0.70f;
    public float TriggerLow { get; set; } = 0.16f;
    public float CollapseLow { get; set; } = 0.23f;
    public float SymmetryBand { get; set; } = 0.14f;
    public float MaxHoldSeconds { get; set; } = 4.0f;
}

public sealed class FilterConfig
{
    public bool Enabled { get; set; } = true;
    public float MinCutoff { get; set; } = 1.8f;
    public float Beta { get; set; } = 8.0f;
    public float DCutoff { get; set; } = 1.0f;
    public List<string> BypassChannels { get; set; } =
    [
        "EyeBlinkL", "EyeBlinkR",
        "EyeLookUpL", "EyeLookUpR", "EyeLookDownL", "EyeLookDownR",
        "EyeLookInL", "EyeLookInR", "EyeLookOutL", "EyeLookOutR",
        "TongueOut"
    ];
}

public sealed class SymmetryConfig
{
    public bool Enabled { get; set; } = true;
    public float BlendFactor { get; set; } = 0.20f;
    public float MaxDeltaForBlend { get; set; } = 0.35f;
}

public sealed class CouplingConfig
{
    public bool Enabled { get; set; } = true;
    public float FrownJawAttenuation { get; set; } = 0.45f;
    public float SmileRollSuppression { get; set; } = 0.50f;
    public float SquintBlinkProtection { get; set; } = 0.70f;
    public float BrowInnerDownSeparation { get; set; } = 0.60f;
    public bool MouthLeftRightDifferential { get; set; } = true;
    public float MouthLeftRightDifferentialStrength { get; set; } = 1.0f;
}

public sealed class TongueConfig
{
    public bool Enabled { get; set; } = true;
    public float ActivationFloor { get; set; } = 0.06f;
    public float Gain { get; set; } = 1.15f;
    public float Gamma { get; set; } = 0.85f;
    public float RiseTimeMs { get; set; } = 45f;
    public float FallTimeMs { get; set; } = 120f;
    public float HoldMs { get; set; } = 90f;
    public float HoldReleaseThreshold { get; set; } = 0.12f;
}

public sealed class ExternalTongueConfig
{
    public bool Enabled { get; set; }
    public int Port { get; set; } = 45682;
    public int TimeoutMs { get; set; } = 500;
    public bool OverrideTongueOut { get; set; } = true;
}

public sealed class ChannelCurveConfig
{
    public float Offset { get; set; }
    public float Deadzone { get; set; }
    public float Gain { get; set; } = 1.0f;
    public float Gamma { get; set; } = 1.0f;
    public float Min { get; set; }
    public float Max { get; set; } = 1.0f;
    public bool BypassFilter { get; set; }

    public ChannelCurveConfig Clone() => new()
    {
        Offset = Offset,
        Deadzone = Deadzone,
        Gain = Gain,
        Gamma = Gamma,
        Min = Min,
        Max = Max,
        BypassFilter = BypassFilter
    };
}
