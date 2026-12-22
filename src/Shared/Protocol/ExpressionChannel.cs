namespace VRCFT.PicoSpacePro.Protocol;

/// <summary>
/// 61 VRCFT UnifiedExpressions channels driven by PICO Space Pro and optional external tongue extensions.
/// </summary>
public enum ExpressionChannel
{
    EyeSquintRight = 0,
    EyeSquintLeft = 1,
    EyeWideRight = 2,
    EyeWideLeft = 3,
    BrowPinchRight = 4,
    BrowPinchLeft = 5,
    BrowLowererRight = 6,
    BrowLowererLeft = 7,
    BrowInnerUpRight = 8,
    BrowInnerUpLeft = 9,
    BrowOuterUpRight = 10,
    BrowOuterUpLeft = 11,
    CheekSquintRight = 12,
    CheekSquintLeft = 13,
    CheekPuffRight = 14,
    CheekPuffLeft = 15,
    JawOpen = 16,
    JawRight = 17,
    JawLeft = 18,
    JawForward = 19,
    MouthClosed = 20,
    LipSuckUpperRight = 21,
    LipSuckUpperLeft = 22,
    LipSuckLowerRight = 23,
    LipSuckLowerLeft = 24,
    LipFunnelUpperRight = 25,
    LipFunnelUpperLeft = 26,
    LipFunnelLowerRight = 27,
    LipFunnelLowerLeft = 28,
    LipPuckerUpperRight = 29,
    LipPuckerUpperLeft = 30,
    LipPuckerLowerRight = 31,
    LipPuckerLowerLeft = 32,
    MouthUpperUpRight = 33,
    MouthUpperUpLeft = 34,
    MouthUpperDeepenRight = 35,
    MouthUpperDeepenLeft = 36,
    NoseSneerRight = 37,
    NoseSneerLeft = 38,
    MouthLowerDownRight = 39,
    MouthLowerDownLeft = 40,
    MouthUpperRight = 41,
    MouthUpperLeft = 42,
    MouthLowerRight = 43,
    MouthLowerLeft = 44,
    MouthCornerPullRight = 45,
    MouthCornerPullLeft = 46,
    MouthCornerSlantRight = 47,
    MouthCornerSlantLeft = 48,
    MouthFrownRight = 49,
    MouthFrownLeft = 50,
    MouthStretchRight = 51,
    MouthStretchLeft = 52,
    MouthDimpleRight = 53,
    MouthDimpleLeft = 54,
    MouthRaiserUpper = 55,
    MouthRaiserLower = 56,
    MouthPressRight = 57,
    MouthPressLeft = 58,
    MouthTightenerRight = 59,
    MouthTightenerLeft = 60
}

public static class ExpressionChannelConstants
{
    public const int ChannelCount = 61;
}
