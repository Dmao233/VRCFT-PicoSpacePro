using System.Numerics;
using static VRCFT.PicoSpacePro.Protocol.PicoShape;

namespace VRCFT.PicoSpacePro.Protocol;

/// <summary>
/// Exact 52-slot PICO wire blendshape order matching PxrFTInfo / BlendShapeIndex.
/// </summary>
public enum PicoShape
{
    EyeLookDownL = 0,
    NoseSneerL = 1,
    EyeLookInL = 2,
    BrowInnerUp = 3,
    BrowDownR = 4,
    MouthClose = 5,
    MouthLowerDownR = 6,
    JawOpen = 7,
    MouthUpperUpR = 8,
    MouthShrugUpper = 9,
    MouthFunnel = 10,
    EyeLookInR = 11,
    EyeLookDownR = 12,
    NoseSneerR = 13,
    MouthRollUpper = 14,
    JawRight = 15,
    BrowDownL = 16,
    MouthShrugLower = 17,
    MouthRollLower = 18,
    MouthSmileL = 19,
    MouthPressL = 20,
    MouthSmileR = 21,
    MouthPressR = 22,
    MouthDimpleR = 23,
    MouthLeft = 24,
    JawForward = 25,
    EyeSquintL = 26,
    MouthFrownL = 27,
    EyeBlinkL = 28,
    CheekSquintL = 29,
    BrowOuterUpL = 30,
    EyeLookUpL = 31,
    JawLeft = 32,
    MouthStretchL = 33,
    MouthPucker = 34,
    EyeLookUpR = 35,
    BrowOuterUpR = 36,
    CheekSquintR = 37,
    EyeBlinkR = 38,
    MouthUpperUpL = 39,
    MouthFrownR = 40,
    EyeSquintR = 41,
    MouthStretchR = 42,
    CheekPuff = 43,
    EyeLookOutL = 44,
    EyeLookOutR = 45,
    EyeWideR = 46,
    EyeWideL = 47,
    MouthRight = 48,
    MouthDimpleL = 49,
    MouthLowerDownL = 50,
    TongueOut = 51
}

public static class PicoShapeConstants
{
    public const int ShapeCount = 52;
    public const int ExtraVisemeCount = 20;
    public const int VideoInputValidCount = 10;
    public const int EmotionProbCount = 10;

    // Gaze pairs, blinks and TongueOut each have a dedicated resolver.
    public static bool IsFaceCurve(PicoShape shape) => shape is not (EyeBlinkL or EyeBlinkR or TongueOut or
        EyeLookDownL or EyeLookDownR or EyeLookUpL or EyeLookUpR or EyeLookInL or EyeLookInR or EyeLookOutL or EyeLookOutR);

    public static Vector2 Gaze(ReadOnlySpan<float> s) => new(
        (s[(int)EyeLookInL] - s[(int)EyeLookOutL] + s[(int)EyeLookOutR] - s[(int)EyeLookInR]) * 0.5f,
        (s[(int)EyeLookUpL] - s[(int)EyeLookDownL] + s[(int)EyeLookUpR] - s[(int)EyeLookDownR]) * 0.5f);

    public static bool IsValid(ReadOnlySpan<float> samples)
    {
        if (samples.Length != ShapeCount) return false;
        bool any = false;
        foreach (float v in samples)
        {
            if (!float.IsFinite(v)) return false;
            any |= v != 0;
        }
        return any;
    }
}
