using System.Text.Json;
using System.Text.Json.Serialization;
using VRCFT.PicoSpacePro.Protocol;

namespace VRCFT.PicoSpacePro.Configuration;

public sealed class PicoSpaceProConfig
{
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
            if (!Enum.TryParse<PicoShape>(key, ignoreCase: true, out PicoShape shape))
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
                if (Enum.TryParse<PicoShape>(name, ignoreCase: true, out PicoShape shape))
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
    public float BlinkOpenThreshold { get; set; } = 0.125f;
    public float BlinkClosedThreshold { get; set; } = 0.85f;

    /// <summary>Neutral pupil diameter written ONLY on VRCFT &lt; 6.0. VRCFT &gt;= 6.0 always receives 0f.</summary>
    public float Vrcft5NeutralPupilMm { get; set; } = 3.5f;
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
