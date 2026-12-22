using VRCFT.PicoSpacePro.Configuration;
using VRCFT.PicoSpacePro.Protocol;

namespace PspCalibration;

internal static class CalibrationFitter
{
    internal static PicoSpaceProConfig BuildSuggestedConfig(
        List<float>[] rawNeutral,
        List<float>[] rawAll,
        bool hasExplicitNeutral,
        HeadsetProfile? headset = null)
    {
        var suggested = ConfigPresets.CreatePersonal(headset);
        for (int i = 0; i < PicoShapeConstants.ShapeCount; i++)
        {
            var shape = (PicoShape)i;
            if (!PicoShapeConstants.IsFaceCurve(shape)) continue;
            (float nMean, float nStd) = MeanAndStd(rawNeutral[i]);
            float peak = Percentile(rawAll[i], 0.98f);

            float offset = hasExplicitNeutral && nMean > 0.015f
                ? MathF.Round(Math.Clamp(nMean, 0f, 0.60f), 3)
                : 0f;

            float deadzone = MathF.Round(Math.Clamp(MathF.Max(0.015f, nStd * 2.5f), 0.01f, 0.12f), 3);
            float usablePeak = MathF.Max(0f, peak - offset - deadzone);
            float gain = 1.0f;
            float gamma = 1.0f;

            if (usablePeak >= 0.12f && usablePeak < 0.88f)
            {
                float normalizedPeak = usablePeak / MathF.Max(1e-4f, 1f - offset - deadzone);
                gamma = normalizedPeak < 0.55f ? 0.85f : 0.92f;
                float curvedPeak = MathF.Pow(Math.Clamp(normalizedPeak, 0.01f, 1f), gamma);
                gain = MathF.Round(Math.Clamp(0.95f / MathF.Max(0.15f, curvedPeak), 1.0f, 2.5f), 2);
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

            var xs = new List<float>();
            var ys = new List<float>();
            Span<float> sample = stackalloc float[PicoShapeConstants.ShapeCount];
            for (int i = 0; i < rawNeutral[0].Count; ++i)
            {
                for (int j = 0; j < sample.Length; ++j) sample[j] = rawNeutral[j][i];
                var gaze = PicoShapeConstants.Gaze(sample);
                xs.Add(gaze.X);
                ys.Add(gaze.Y);
            }
            suggested.Eye.GazeRestOffsetX = MathF.Round(Math.Clamp(Percentile(xs, 0.5f), -0.25f, 0.25f), 4);
            suggested.Eye.GazeRestOffsetY = MathF.Round(Math.Clamp(Percentile(ys, 0.5f), -0.25f, 0.25f), 4);

            float upFloor = MeanAndStd(rawNeutral[(int)PicoShape.EyeLookUpL]).mean;
            float downFloor = MeanAndStd(rawNeutral[(int)PicoShape.EyeLookDownL]).mean;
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
        return suggested;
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
