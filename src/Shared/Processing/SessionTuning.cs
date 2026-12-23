using VRCFT.PicoSpacePro.Protocol;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;

namespace VRCFT.PicoSpacePro.Processing;

/// <summary>
/// Sensor characteristics used while a session is learned, and the expression response applied afterwards.
/// The defaults are the PICO Space Pro values measured for v1.4, with the resting jaw limit since raised to
/// the one its eyes already used.
/// </summary>
public sealed record SessionTuning
{
    public static readonly SessionTuning SpacePro = new();

    /// <summary>
    /// One camera per eye and a lower-face camera with a wider native range. Gaze and expressions need less
    /// amplification, resting eyelids may differ more, and the jaw can rest higher in the image.
    /// </summary>
    public static readonly SessionTuning Pico4Pro = new()
    {
        ReachUp = 0.55f, ReachDown = 0.65f, MinVerticalGain = 1f, MaxVerticalGain = 2f,
        RestBlinkAsymmetry = 0.12f,
        RestJaw = 0.32f, RestJawForEyes = 0.34f,
        Knee = 0.54f, KneeSlope = 0.82f / 0.50f, TailSlope = 0.14f / 0.46f, JawPower = 1.3f, UpperPower = 1.3f, SquintPower = 1.5f, FunnelPower = 1.35f
    };

    /// <summary>Raw vertical gaze at the edge of comfortable eye movement.</summary>
    public float ReachUp { get; init; } = 0.32f;
    public float ReachDown { get; init; } = 0.50f;
    public float MinVerticalGain { get; init; } = 1.6f;
    public float MaxVerticalGain { get; init; } = 3f;

    /// <summary>Raw blink at which the eye counts as fully closed.</summary>
    public float BlinkClosed { get; init; } = 0.85f;

    /// <summary>Largest left/right blink difference still accepted as two relaxed open eyes.</summary>
    public float RestBlinkAsymmetry { get; init; } = 0.06f;

    /// <summary>Highest jaw reading accepted as a closed resting mouth. Also the most that is ever subtracted.</summary>
    public float RestJaw { get; init; } = 0.28f;
    public float RestJawForEyes { get; init; } = 0.28f;

    /// <summary>Smile, pucker and cheek puff reach 0.86 at this input, then ease toward 1.</summary>
    public float Knee { get; init; } = 0.46f;

    /// <summary>Slopes on both sides of the knee. Written out, because deriving them rounds differently from v1.4.</summary>
    public float KneeSlope { get; init; } = 0.82f / 0.42f;
    public float TailSlope { get; init; } = 0.14f / 0.54f;
    public float JawPower { get; init; } = 1.5f;
    public float UpperPower { get; init; } = 1.5f;
    public float SquintPower { get; init; } = 2.4f;
    public float FunnelPower { get; init; } = 1f;

    /// <summary>Vertical gain that gives both directions the same reach around the learned center.</summary>
    public float VerticalGain(float centerY, bool up) =>
        Math.Clamp(0.8f / (up ? ReachUp - centerY : ReachDown + centerY), MinVerticalGain, MaxVerticalGain);

    /// <summary>Expression response of Auto once the face baseline is learned.</summary>
    public float Respond(PicoShape shape, float value)
    {
        if (shape is MouthSmileL or MouthSmileR or MouthPucker or CheekPuff)
            return value <= 0.04f ? value : value <= Knee
                ? 0.04f + (value - 0.04f) * KneeSlope
                : 0.86f + (value - Knee) * TailSlope;
        float power = shape switch
        {
            EyeSquintL or EyeSquintR => SquintPower,
            JawOpen => JawPower,
            MouthFunnel => FunnelPower,
            _ => IsUpper(shape) ? UpperPower : 1f
        };
        return power == 1f ? value : 1f - MathF.Pow(1f - value, power);
    }

    internal static bool IsUpper(PicoShape shape) => shape is EyeWideL or EyeWideR or EyeSquintL or EyeSquintR
        or BrowDownL or BrowDownR or BrowInnerUp or BrowOuterUpL or BrowOuterUpR;
}
