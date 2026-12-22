using System.Numerics;
using VRCFT.PicoSpacePro.Protocol;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;

namespace VRCFT.PicoSpacePro.Processing;

/// <summary>Tracking-thread state. Only raw samples enter the estimators. No learned values enter the config.</summary>
public sealed class SessionCalibration
{
    private const int Shapes = PicoShapeConstants.ShapeCount;
    private const int X = Shapes, Y = Shapes + 1;
    private const int FaceLimit = 15, EyeLimit = 24;
    private const int Capacity = 128; // more than 1 kHz within a block
    private readonly float[] _samples = new float[(Shapes + 2) * Capacity];
    private readonly float[] _history = new float[(Shapes + 2) * EyeLimit];
    private readonly float[] _floor = new float[Shapes], _band = new float[Shapes];
    private readonly float[] _goal = new float[Shapes], _noise = new float[Shapes];
    private int _count, _faceCount, _eyeCount, _calm;
    private double _duration;
    private bool _faceQuiet, _eyeQuiet, _open, _away, _manual;
    private Vector2 _first, _home, _targetCenter, _anchor, _targetBlink;
    private float _fade;

    public bool FaceLocked => _faceCount == FaceLimit;
    public bool BlinkLocked { get; private set; }
    public bool CenterLocked { get; private set; }
    public Vector2 Center { get; private set; }
    public Vector2 BlinkFloor { get; private set; }
    public float RestFloor(PicoShape shape) => _floor[(int)shape];
    public float NoiseBand(PicoShape shape) => _band[(int)shape];

    // The estimates the eased values above are moving toward. A saved profile uses these,
    // so it is exact from the first frame after a lock.
    internal Vector2 LearnedBlinkFloor => _targetBlink;
    internal Vector2 LearnedCenter => _targetCenter;
    internal float LearnedFloor(PicoShape shape) => _goal[(int)shape];
    internal float LearnedBand(PicoShape shape) => _noise[(int)shape];

    public SessionCalibration() => Reset();

    public void Reset(bool manual = false)
    {
        CenterLocked = BlinkLocked = false;
        _faceCount = 0;
        _manual = manual;
        ClearUnconfirmed();
    }

    public void ClearUnconfirmed()
    {
        _count = _calm = 0;
        _duration = 0;
        _away = false;
        if (!FaceLocked) ResetFace();
        if (!BlinkLocked || !CenterLocked) _eyeCount = 0;
        if (!BlinkLocked) BlinkFloor = _targetBlink = new Vector2(0.12f);
        if (!CenterLocked) Center = _targetCenter = default;
    }

    internal void ResetFace()
    {
        _faceCount = 0;
        _fade = 0;
        _faceQuiet = false;
        Array.Clear(_floor);
        Array.Clear(_band);
        Array.Clear(_goal);
        Array.Clear(_noise);
    }

    internal void ResetEye()
    {
        CenterLocked = BlinkLocked = false;
        _eyeCount = _calm = 0;
        _away = _manual = false;
        _home = _anchor = default;
        BlinkFloor = _targetBlink = new Vector2(0.12f);
        Center = _targetCenter = default;
    }

    private Span<float> Samples(int index) => _samples.AsSpan(index * Capacity, _count);
    private Span<float> History(int index, int count) => _history.AsSpan(index * EyeLimit, count);

    internal void Update(ReadOnlySpan<float> raw, float dt, bool autoFace, bool autoEye)
    {
        var m = PicoShapeConstants.Gaze(raw);
        if (_count == 0)
        {
            _first = m;
            _faceQuiet = _eyeQuiet = _open = true;
        }
        for (int i = 0; i < Shapes; i++) _samples[i * Capacity + _count] = raw[i];
        _samples[X * Capacity + _count] = m.X;
        _samples[Y * Capacity + _count] = m.Y;
        _count++;
        _duration += dt;

        float left = raw[(int)EyeBlinkL], right = raw[(int)EyeBlinkR];
        float smileL = raw[(int)MouthSmileL], smileR = raw[(int)MouthSmileR];
        float smile = MathF.Max(smileL, smileR);
        bool quiet = Upper(raw) <= 0.15f && raw[(int)TongueOut] < 0.05f;
        _open &= MathF.Max(left, right) <= 0.44f && MathF.Abs(left - right) <= 0.06f;
        _eyeQuiet &= quiet && _open && raw[(int)JawOpen] <= 0.28f && smile <= 0.30f
            && MathF.Abs(m.X) <= 0.14f && MathF.Abs(m.Y) <= 0.25f;
        _faceQuiet &= quiet && raw[(int)JawOpen] <= 0.24f && smile <= 0.27f && MathF.Abs(smileL - smileR) <= 0.11f
            && raw[(int)MouthPucker] <= 0.36f && raw[(int)MouthFunnel] <= 0.13f && raw[(int)CheekPuff] <= 0.16f
            && MathF.Max(raw[(int)MouthPressL], raw[(int)MouthPressR]) <= 0.12f
            && MathF.Max(raw[(int)MouthFrownL], raw[(int)MouthFrownR]) <= 0.14f
            && raw[(int)JawForward] <= 0.12f && MathF.Abs(raw[(int)MouthLeft] - raw[(int)MouthRight]) <= 0.15f;

        if (_count >= 3 && _duration >= 0.100)
        {
            FinishBlock(m, autoFace, autoEye);
            _count = 0;
            _duration = 0;
        }
        else if (_count == Capacity)
        {
            // An implausibly fast stream must not manufacture time for a rest sample.
            _count = _calm = 0;
            _duration = 0;
        }

        float alpha = 1f - MathF.Exp(-dt / 0.12f);
        if (autoEye)
        {
            BlinkFloor += (_targetBlink - BlinkFloor) * alpha;
            Center += (_targetCenter - Center) * (1f - MathF.Exp(-dt / 0.16f));
        }
        if (autoFace && _faceCount >= 3)
        {
            _fade += (1f - _fade) * alpha;
            for (int i = 0; i < Shapes; ++i)
            {
                _floor[i] += (_goal[i] - _floor[i]) * alpha;
                _band[i] += (_noise[i] - _band[i]) * alpha;
            }
        }
    }

    private void FinishBlock(Vector2 last, bool autoFace, bool autoEye)
    {
        bool calmFace = _faceQuiet && Range((int)JawOpen) <= 0.045f && Range((int)MouthPucker) <= 0.045f
            && Range((int)MouthSmileL) <= 0.045f && Range((int)MouthSmileR) <= 0.045f;
        if (autoFace && calmFace && !FaceLocked)
        {
            _faceCount++;
            for (int i = 0; i < Shapes; ++i)
            {
                if (!PicoShapeConstants.IsFaceCurve((PicoShape)i)) continue;
                var blocks = History(i, _faceCount);
                blocks[^1] = Median(i);
                if (_faceCount < 3) continue;
                float median = Quantile(blocks, 0.5f);
                _goal[i] = Math.Clamp(median, 0f, Cap((PicoShape)i));
                _noise[i] = Math.Clamp(3.7065f * Mad(blocks, median), 0.015f, 0.06f);
            }
        }

        if (!autoEye) return;

        // Excursions can be outside the center gate. They must never enter the rest history.
        var m = new Vector2(Median(X), Median(Y));
        if (!CenterLocked && _open && _eyeCount > 0 && Vector2.Distance(m, _home) >= 0.18f) _away = true;
        if (!_eyeQuiet || Range((int)EyeBlinkL) > 0.05f || Range((int)EyeBlinkR) > 0.05f ||
            Range(X) > 0.035f || Range(Y) > 0.035f || Vector2.Distance(last, _first) > 0.45 * _duration)
        {
            _calm = 0;
            return;
        }

        var b = new Vector2(Median((int)EyeBlinkL), Median((int)EyeBlinkR));
        if (BlinkLocked && CenterLocked)
        {
            var delta = Vector2.Abs(b - _anchor);
            if (!calmFace || MathF.Max(delta.X, delta.Y) > 0.04f || Vector2.Distance(m, _targetCenter) > 0.065f)
                _calm = 0;
            else if (++_calm >= 10)
            {
                _targetBlink.X = Drift(b.X, _anchor.X, _targetBlink.X);
                _targetBlink.Y = Drift(b.Y, _anchor.Y, _targetBlink.Y);
            }
            return;
        }

        if (_eyeCount == 0) _home = m;
        _eyeCount++;
        var xs = History(X, _eyeCount);
        var ys = History(Y, _eyeCount);
        var bl = History((int)EyeBlinkL, _eyeCount);
        var br = History((int)EyeBlinkR, _eyeCount);
        xs[^1] = m.X;
        ys[^1] = m.Y;
        bl[^1] = b.X;
        br[^1] = b.Y;
        if (_eyeCount < 3) return;

        if (!BlinkLocked)
        {
            var f = new Vector2(Floor(bl), Floor(br));
            bool high = MathF.Max(f.X, f.Y) > 0.36f;
            if (!high || _eyeCount >= 20) _targetBlink = f;
            if (_eyeCount >= (high ? 20 : 12))
            {
                _anchor = f;
                BlinkLocked = true;
            }
        }
        if (CenterLocked) return;

        var mid = new Vector2(Quantile(xs, 0.5f), Quantile(ys, 0.5f));
        bool smallX = MathF.Abs(mid.X) <= 0.06f, smallY = MathF.Abs(mid.Y) <= 0.06f;
        bool returned = _away && Vector2.Distance(m, _home) <= 0.12f &&
            MathF.Abs(m.X - mid.X) <= 0.045f && MathF.Abs(m.Y - mid.Y) <= 0.045f;
        bool trusted = (_manual || (_eyeCount >= 12 && returned)) &&
            Mad(xs, mid.X) <= 0.045f && Mad(ys, mid.Y) <= 0.045f &&
            Spread(xs) <= 0.16f && Spread(ys) <= 0.16f;
        _targetCenter = new Vector2(smallX || trusted ? Math.Clamp(mid.X, -0.12f, 0.12f) : 0,
                                    smallY || trusted ? Math.Clamp(mid.Y, -0.23f, 0.23f) : 0);
        CenterLocked = trusted || (_eyeCount >= 12 && smallX && smallY) || _eyeCount == EyeLimit;
    }

    private float Drift(float value, float anchor, float current)
    {
        float target = Math.Clamp(value + 0.008f, MathF.Max(0, anchor - 0.02f), MathF.Min(0.42f, anchor + 0.02f));
        return current + (target - current) * (1 - MathF.Exp(-(float)_duration / (target < current ? 1f : 45f)));
    }

    private float Range(int index)
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (float v in Samples(index))
        {
            min = MathF.Min(min, v);
            max = MathF.Max(max, v);
        }
        return max - min;
    }

    private float Median(int index) => Quantile(Samples(index), 0.5f);
    private static float Floor(Span<float> values) => Math.Clamp(Quantile(values, 0.25f) + 0.008f, 0f, 0.42f);
    private static float Spread(Span<float> values) => Quantile(values, 0.9f) - Quantile(values, 0.1f);

    private static float Mad(Span<float> values, float median)
    {
        Span<float> differences = stackalloc float[values.Length];
        for (int i = 0; i < values.Length; i++) differences[i] = MathF.Abs(values[i] - median);
        return Quantile(differences, 0.5f);
    }

    private static float Quantile(Span<float> values, float p)
    {
        values.Sort();
        float index = p * (values.Length - 1);
        int lo = (int)index;
        return values[lo] + (values[(int)MathF.Ceiling(index)] - values[lo]) * (index - lo);
    }

    private static bool UpperChannel(PicoShape shape) => shape is EyeWideL or EyeWideR or EyeSquintL or EyeSquintR
        or BrowDownL or BrowDownR or BrowInnerUp or BrowOuterUpL or BrowOuterUpR;

    private static float Upper(ReadOnlySpan<float> raw)
    {
        float max = 0;
        for (int i = 0; i < Shapes; i++)
            if (UpperChannel((PicoShape)i)) max = MathF.Max(max, raw[i]);
        return max;
    }

    private static float Cap(PicoShape shape) => shape switch
    {
        MouthRollLower => 0.56f,
        MouthClose or MouthShrugLower or MouthShrugUpper or MouthStretchL or MouthStretchR or MouthDimpleL or MouthDimpleR => 0.40f,
        JawLeft or JawRight or MouthPucker => 0.30f,
        JawOpen or MouthSmileL or MouthSmileR or CheekSquintL or CheekSquintR => 0.24f,
        MouthPressL or MouthPressR or MouthFunnel or MouthFrownL or MouthFrownR or CheekPuff => 0.12f,
        _ => UpperChannel(shape) ? 0.12f : 0.20f
    };

    internal float Normalize(int index, float raw)
    {
        float zero = _floor[index] + _band[index];
        return Math.Clamp((raw - zero) / (1f - zero), 0, 1);
    }

    internal float Shape(PicoShape shape, float value)
    {
        if (_fade == 0) return value;
        return value + (Respond(shape, value) - value) * _fade;
    }

    /// <summary>Expression response of Auto once the face baseline is learned.</summary>
    internal static float Respond(PicoShape shape, float value)
    {
        if (shape is MouthSmileL or MouthSmileR or MouthPucker or CheekPuff)
            return value <= 0.04f ? value : value <= 0.46f
                ? 0.04f + (value - 0.04f) * (0.82f / 0.42f)
                : 0.86f + (value - 0.46f) * (0.14f / 0.54f);
        if (shape == JawOpen || UpperChannel(shape))
            return 1f - MathF.Pow(1f - value, shape is EyeSquintL or EyeSquintR ? 2.4f : 1.5f);
        return value;
    }

    internal const float BlinkClosed = 0.85f;

    /// <summary>Vertical gain that gives both directions the same reach around the learned center.</summary>
    internal static float VerticalGain(float centerY, bool up) =>
        Math.Clamp(0.8f / (up ? 0.32f - centerY : 0.50f + centerY), 1.6f, 3f);
}
