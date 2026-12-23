using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Processing;
using VRCFT.PicoSpacePro.Protocol;

namespace PspCalibration;

/// <summary>A fitted config, plus what the user should know about the recording behind it. None of it blocks saving.</summary>
internal sealed record CalibrationFitResult(PicoSpaceProConfig Config)
{
    /// <summary>Median resting jaw, and the highest one Auto accepts on this headset.</summary>
    public float NeutralJawMedian { get; init; }
    public float RestJawLimit { get; init; }
    public bool HighRestJaw => NeutralJawMedian > RestJawLimit;

    /// <summary>Any of "up", "down", "left", "right" that the eye_gaze stage never reached.</summary>
    public IReadOnlyList<string> MissingGazeDirections { get; init; } = [];

    /// <summary>Channels whose recorded peak was too weak for full range even at the largest gain.</summary>
    public IReadOnlyList<string> CappedGainChannels { get; init; } = [];
}

internal static class CalibrationFitter
{
    private const float MaxGain = 2.5f;

    // A direction counts as seen from a third of comfortable reach. Raw horizontal reach is about 0.48.
    private const float SeenFraction = 1f / 3f, SeenHorizontal = 0.16f;

    internal static PicoSpaceProConfig BuildSuggestedConfig(
        List<float>[] rawNeutral,
        List<float>[] rawAll,
        bool hasExplicitNeutral,
        HeadsetProfile? headset = null) => Fit(rawNeutral, rawAll, hasExplicitNeutral, headset).Config;

    /// <param name="rawGaze">Samples of the eye_gaze stage alone. Without them no direction is reported missing.</param>
    internal static CalibrationFitResult Fit(
        List<float>[] rawNeutral,
        List<float>[] rawAll,
        bool hasExplicitNeutral,
        HeadsetProfile? headset = null,
        List<float>[]? rawGaze = null)
    {
        var tuning = (headset ?? HeadsetProfile.PicoSpacePro).Session;
        IReadOnlyList<string> missing = [];
        var capped = new List<string>();
        var suggested = ConfigPresets.CreatePersonal(headset);
        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            var shape = (PicoShape)i;
            if (!PicoShapeConstants.IsFaceCurve(shape)) continue;
            (float center, float spread) = Rest(rawNeutral[i]);
            float peak = Percentile(rawAll[i], 0.98f);

            float offset = hasExplicitNeutral && center > 0.015f
                ? MathF.Round(Math.Clamp(center, 0f, 0.60f), 3)
                : 0f;

            float deadzone = MathF.Round(Math.Clamp(MathF.Max(0.015f, spread * 2.5f), 0.01f, 0.12f), 3);
            float usablePeak = MathF.Max(0f, peak - offset - deadzone);
            float gain = 1.0f;
            float gamma = 1.0f;

            if (usablePeak >= 0.12f && usablePeak < 0.88f)
            {
                float normalizedPeak = usablePeak / MathF.Max(1e-4f, 1f - offset - deadzone);
                gamma = normalizedPeak < 0.55f ? 0.85f : 0.92f;
                float curvedPeak = MathF.Pow(Math.Clamp(normalizedPeak, 0.01f, 1f), gamma);
                gain = MathF.Round(Math.Clamp(0.95f / MathF.Max(0.15f, curvedPeak), 1.0f, MaxGain), 2);
                if (gain >= MaxGain) capped.Add(shape.ToString());
            }

            if (offset > 0f || deadzone > 0.02f || MathF.Abs(gain - 1f) > 0.02f || MathF.Abs(gamma - 1f) > 0.02f)
            {
                suggested.Channels[shape.ToString()] = new ChannelCurveConfig
                {
                    Offset = offset,
                    Deadzone = deadzone,
                    Gain = gain,
                    Gamma = gamma,
                    Min = 0f,
                    Max = 1f
                };
            }
        }

        if (hasExplicitNeutral)
        {
            float Threshold(PicoShape shape) =>
                MathF.Round(Math.Clamp(Percentile(rawNeutral[(int)shape], 0.25f) + 0.008f, 0f, 0.45f), 4);
            float left = Threshold(PicoShape.EyeBlinkL);
            float right = Threshold(PicoShape.EyeBlinkR);
            suggested.Eye.BlinkOpenThresholdL = left;
            suggested.Eye.BlinkOpenThresholdR = right;
            suggested.Eye.BlinkOpenThreshold = 0.5f * (left + right);

            var (xs, ys) = Gaze(rawNeutral);
            float centerX = Percentile(xs, 0.5f), centerY = Percentile(ys, 0.5f);
            suggested.Eye.GazeRestOffsetX = MathF.Round(Math.Clamp(centerX, -0.25f, 0.25f), 4);
            suggested.Eye.GazeRestOffsetY = MathF.Round(Math.Clamp(centerY, -0.25f, 0.25f), 4);
            if (rawGaze is not null) missing = MissingDirections(rawGaze, centerX, centerY, tuning);

            float upFloor = Rest(rawNeutral[(int)PicoShape.EyeLookUpL]).center;
            float downFloor = Rest(rawNeutral[(int)PicoShape.EyeLookDownL]).center;
            float upNet = MathF.Max(0.05f, Percentile(rawAll[(int)PicoShape.EyeLookUpL], 0.99f) - upFloor);
            float downNet = MathF.Max(0.05f, Percentile(rawAll[(int)PicoShape.EyeLookDownL], 0.99f) - downFloor);
            if (upNet is > 0.05f and < 0.65f)
            {
                suggested.Eye.GazeGainUp = MathF.Round(Math.Clamp(0.80f / upNet, 1.0f, 3.0f), 2);
            }

            if (downNet is > 0.05f and < 0.65f)
            {
                suggested.Eye.GazeGainDown = MathF.Round(Math.Clamp(0.80f / downNet, 1.0f, 2.5f), 2);
            }
        }

        // One threshold serves both eyes. With a camera per eye it has to be reachable by the weaker one,
        // or that lid would never close completely.
        float blinkL = Percentile(rawAll[(int)PicoShape.EyeBlinkL], 0.98f);
        float blinkR = Percentile(rawAll[(int)PicoShape.EyeBlinkR], 0.98f);
        float maxBlink = suggested.Eye.Conjugate.FollowOpenEye && MathF.Min(blinkL, blinkR) >= 0.55f
            ? MathF.Min(blinkL, blinkR) : MathF.Max(blinkL, blinkR);
        if (maxBlink >= 0.55f && maxBlink < 0.98f)
        {
            suggested.Eye.BlinkClosedThreshold = MathF.Round(Math.Clamp(maxBlink * 0.92f, 0.55f, 0.92f), 3);
        }

        suggested.ValidateAndSanitize();
        return new(suggested)
        {
            NeutralJawMedian = hasExplicitNeutral ? Percentile(rawNeutral[(int)PicoShape.JawOpen], 0.5f) : 0f,
            RestJawLimit = tuning.RestJaw,
            MissingGazeDirections = missing,
            CappedGainChannels = capped
        };
    }

    private static (List<float> X, List<float> Y) Gaze(List<float>[] raw)
    {
        var xs = new List<float>();
        var ys = new List<float>();
        Span<float> sample = stackalloc float[PicoShapeConstants.ShapeCount];
        for (int i = 0; i < raw[0].Count; ++i)
        {
            for (int j = 0; j < sample.Length; ++j) sample[j] = raw[j][i];
            var gaze = PicoShapeConstants.Gaze(sample);
            xs.Add(gaze.X);
            ys.Add(gaze.Y);
        }
        return (xs, ys);
    }

    private static List<string> MissingDirections(List<float>[] rawGaze, float centerX, float centerY, SessionTuning tuning)
    {
        var (xs, ys) = Gaze(rawGaze);
        var missing = new List<string>();
        void Check(string direction, float travel, float needed)
        {
            if (travel < needed) missing.Add(direction);
        }
        Check("up", Percentile(ys, 0.98f) - centerY, tuning.ReachUp * SeenFraction);
        Check("down", centerY - Percentile(ys, 0.02f), tuning.ReachDown * SeenFraction);
        Check("left", centerX - Percentile(xs, 0.02f), SeenHorizontal);
        Check("right", Percentile(xs, 0.98f) - centerX, SeenHorizontal);
        return missing;
    }

    /// <summary>Median and MAD: a blink, a laugh or a word at the start of the stage no longer moves the fit.</summary>
    internal static (float center, float spread) Rest(List<float> values)
    {
        float center = Percentile(values, 0.5f);
        return (center, 1.4826f * Percentile(values.ConvertAll(v => MathF.Abs(v - center)), 0.5f));
    }

    internal static List<float>[] CreateBuckets()
    {
        var arr = new List<float>[PicoShapeConstants.ShapeCount];
        for (int i = 0; i < arr.Length; i++)
        {
            arr[i] = [];
        }

        return arr;
    }

    internal static (float mean, float std) MeanAndStd(List<float> values)
    {
        if (values.Count == 0)
        {
            return (0f, 0f);
        }

        double sum = 0;
        for (int i = 0; i < values.Count; i++)
        {
            sum += values[i];
        }

        double mean = sum / values.Count;
        double varSum = 0;
        for (int i = 0; i < values.Count; i++)
        {
            double d = values[i] - mean;
            varSum += d * d;
        }

        double std = Math.Sqrt(varSum / values.Count);
        return ((float)mean, (float)std);
    }

    internal static float Percentile(List<float> values, float p)
    {
        if (values.Count == 0)
        {
            return 0f;
        }

        float[] sorted = [.. values];
        Array.Sort(sorted);
        float idx = Math.Clamp(p, 0f, 1f) * (sorted.Length - 1);
        int lo = (int)idx;
        return sorted[lo] + (sorted[(int)MathF.Ceiling(idx)] - sorted[lo]) * (idx - lo);
    }
}
