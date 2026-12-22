using VRCFT.PicoSpacePro.Protocol;
using VRCFT.PicoSpacePro.Transport;

namespace VRCFT.PicoSpacePro.Mapping;

/// <summary>
/// Maps processed 52 PICO blendshapes (plus optional external directional tongue extension)
/// into VRCFT UnifiedExpressions weight array (indices 0..87 matching UnifiedExpressions enum).
/// </summary>
public static class PicoToUnifiedMapper
{
    public const int UnifiedShapeCount = 88;

    // Exact UnifiedExpressions enum indices verified against VRCFaceTracking.Core v5.2.3 & v6.0.0.
    private const int UE_EyeSquintRight = 0;
    private const int UE_EyeSquintLeft = 1;
    private const int UE_EyeWideRight = 2;
    private const int UE_EyeWideLeft = 3;
    private const int UE_BrowPinchRight = 4;
    private const int UE_BrowPinchLeft = 5;
    private const int UE_BrowLowererRight = 6;
    private const int UE_BrowLowererLeft = 7;
    private const int UE_BrowInnerUpRight = 8;
    private const int UE_BrowInnerUpLeft = 9;
    private const int UE_BrowOuterUpRight = 10;
    private const int UE_BrowOuterUpLeft = 11;
    private const int UE_CheekSquintRight = 16;
    private const int UE_CheekSquintLeft = 17;
    private const int UE_CheekPuffRight = 18;
    private const int UE_CheekPuffLeft = 19;
    private const int UE_JawOpen = 22;
    private const int UE_JawRight = 23;
    private const int UE_JawLeft = 24;
    private const int UE_JawForward = 25;
    private const int UE_MouthClosed = 29;
    private const int UE_LipSuckUpperRight = 30;
    private const int UE_LipSuckUpperLeft = 31;
    private const int UE_LipSuckLowerRight = 32;
    private const int UE_LipSuckLowerLeft = 33;
    private const int UE_LipFunnelUpperRight = 36;
    private const int UE_LipFunnelUpperLeft = 37;
    private const int UE_LipFunnelLowerRight = 38;
    private const int UE_LipFunnelLowerLeft = 39;
    private const int UE_LipPuckerUpperRight = 40;
    private const int UE_LipPuckerUpperLeft = 41;
    private const int UE_LipPuckerLowerRight = 42;
    private const int UE_LipPuckerLowerLeft = 43;
    private const int UE_MouthUpperUpRight = 44;
    private const int UE_MouthUpperUpLeft = 45;
    private const int UE_MouthUpperDeepenRight = 46;
    private const int UE_MouthUpperDeepenLeft = 47;
    private const int UE_NoseSneerRight = 48;
    private const int UE_NoseSneerLeft = 49;
    private const int UE_MouthLowerDownRight = 50;
    private const int UE_MouthLowerDownLeft = 51;
    private const int UE_MouthUpperRight = 52;
    private const int UE_MouthUpperLeft = 53;
    private const int UE_MouthLowerRight = 54;
    private const int UE_MouthLowerLeft = 55;
    private const int UE_MouthCornerPullRight = 56;
    private const int UE_MouthCornerPullLeft = 57;
    private const int UE_MouthCornerSlantRight = 58;
    private const int UE_MouthCornerSlantLeft = 59;
    private const int UE_MouthFrownRight = 60;
    private const int UE_MouthFrownLeft = 61;
    private const int UE_MouthStretchRight = 62;
    private const int UE_MouthStretchLeft = 63;
    private const int UE_MouthDimpleRight = 64;
    private const int UE_MouthDimpleLeft = 65;
    private const int UE_MouthRaiserUpper = 66;
    private const int UE_MouthRaiserLower = 67;
    private const int UE_MouthPressRight = 68;
    private const int UE_MouthPressLeft = 69;
    private const int UE_MouthTightenerRight = 70;
    private const int UE_MouthTightenerLeft = 71;
    private const int UE_TongueOut = 72;
    private const int UE_TongueUp = 73;
    private const int UE_TongueDown = 74;
    private const int UE_TongueRight = 75;
    private const int UE_TongueLeft = 76;
    private const int UE_TongueRoll = 77;
    private const int UE_TongueBendDown = 78;
    private const int UE_TongueCurlUp = 79;
    private const int UE_TongueSquish = 80;
    private const int UE_TongueFlat = 81;
    private const int UE_TongueTwistRight = 82;
    private const int UE_TongueTwistLeft = 83;

    /// <summary>
    /// Exact set of UnifiedExpressions indices owned and written when face tracking is active.
    /// </summary>
    public static readonly int[] OwnedFaceUnifiedIndices =
    [
        UE_EyeSquintRight, UE_EyeSquintLeft, UE_EyeWideRight, UE_EyeWideLeft,
        UE_BrowPinchRight, UE_BrowPinchLeft, UE_BrowLowererRight, UE_BrowLowererLeft,
        UE_BrowInnerUpRight, UE_BrowInnerUpLeft, UE_BrowOuterUpRight, UE_BrowOuterUpLeft,
        UE_CheekSquintRight, UE_CheekSquintLeft, UE_CheekPuffRight, UE_CheekPuffLeft,
        UE_JawOpen, UE_JawRight, UE_JawLeft, UE_JawForward,
        UE_MouthClosed,
        UE_LipSuckUpperRight, UE_LipSuckUpperLeft, UE_LipSuckLowerRight, UE_LipSuckLowerLeft,
        UE_LipFunnelUpperRight, UE_LipFunnelUpperLeft, UE_LipFunnelLowerRight, UE_LipFunnelLowerLeft,
        UE_LipPuckerUpperRight, UE_LipPuckerUpperLeft, UE_LipPuckerLowerRight, UE_LipPuckerLowerLeft,
        UE_MouthUpperUpRight, UE_MouthUpperUpLeft, UE_MouthUpperDeepenRight, UE_MouthUpperDeepenLeft,
        UE_NoseSneerRight, UE_NoseSneerLeft,
        UE_MouthLowerDownRight, UE_MouthLowerDownLeft,
        UE_MouthUpperRight, UE_MouthUpperLeft, UE_MouthLowerRight, UE_MouthLowerLeft,
        UE_MouthCornerPullRight, UE_MouthCornerPullLeft, UE_MouthCornerSlantRight, UE_MouthCornerSlantLeft,
        UE_MouthFrownRight, UE_MouthFrownLeft,
        UE_MouthStretchRight, UE_MouthStretchLeft,
        UE_MouthDimpleRight, UE_MouthDimpleLeft,
        UE_MouthRaiserUpper, UE_MouthRaiserLower,
        UE_MouthPressRight, UE_MouthPressLeft,
        UE_MouthTightenerRight, UE_MouthTightenerLeft,
        UE_TongueOut
    ];

    public static readonly int[] ExternalTongueDirectionalIndices =
    [
        UE_TongueUp, UE_TongueDown, UE_TongueRight, UE_TongueLeft, UE_TongueRoll
    ];

    public static readonly int[] ExternalTongueExtendedIndices =
    [
        UE_TongueBendDown, UE_TongueCurlUp, UE_TongueSquish, UE_TongueFlat, UE_TongueTwistRight, UE_TongueTwistLeft
    ];

    public static void Map(
        ReadOnlySpan<float> s,
        float shapedTongueOut,
        in ExternalTongueSnapshot? externalTongue,
        bool overrideTongueOutFromExternal,
        Span<float> unifiedOut,
        Span<float> expressionChannelsOut)
    {
        // Eyes (expression channels, distinct from gaze/openness)
        float eyeSquintR = s[(int)PicoShape.EyeSquintR];
        float eyeSquintL = s[(int)PicoShape.EyeSquintL];
        float eyeWideR = s[(int)PicoShape.EyeWideR];
        float eyeWideL = s[(int)PicoShape.EyeWideL];

        // Brows
        float browDownR = s[(int)PicoShape.BrowDownR];
        float browDownL = s[(int)PicoShape.BrowDownL];
        float browInnerUp = s[(int)PicoShape.BrowInnerUp];
        float browOuterUpR = s[(int)PicoShape.BrowOuterUpR];
        float browOuterUpL = s[(int)PicoShape.BrowOuterUpL];

        // Cheeks & Nose
        float cheekSquintR = s[(int)PicoShape.CheekSquintR];
        float cheekSquintL = s[(int)PicoShape.CheekSquintL];
        float cheekPuff = s[(int)PicoShape.CheekPuff];
        float noseSneerR = s[(int)PicoShape.NoseSneerR];
        float noseSneerL = s[(int)PicoShape.NoseSneerL];

        // Jaw & Mouth
        float jawOpen = s[(int)PicoShape.JawOpen];
        float jawRight = s[(int)PicoShape.JawRight];
        float jawLeft = s[(int)PicoShape.JawLeft];
        float jawForward = s[(int)PicoShape.JawForward];
        float mouthClose = s[(int)PicoShape.MouthClose];
        float mouthRollUpper = s[(int)PicoShape.MouthRollUpper];
        float mouthRollLower = s[(int)PicoShape.MouthRollLower];
        float mouthFunnel = s[(int)PicoShape.MouthFunnel];
        float mouthPucker = s[(int)PicoShape.MouthPucker];
        float mouthUpperUpR = s[(int)PicoShape.MouthUpperUpR];
        float mouthUpperUpL = s[(int)PicoShape.MouthUpperUpL];
        float mouthLowerDownR = s[(int)PicoShape.MouthLowerDownR];
        float mouthLowerDownL = s[(int)PicoShape.MouthLowerDownL];
        float mouthRight = s[(int)PicoShape.MouthRight];
        float mouthLeft = s[(int)PicoShape.MouthLeft];
        float mouthSmileR = s[(int)PicoShape.MouthSmileR];
        float mouthSmileL = s[(int)PicoShape.MouthSmileL];
        float mouthFrownR = s[(int)PicoShape.MouthFrownR];
        float mouthFrownL = s[(int)PicoShape.MouthFrownL];
        float mouthStretchR = s[(int)PicoShape.MouthStretchR];
        float mouthStretchL = s[(int)PicoShape.MouthStretchL];
        float mouthDimpleR = s[(int)PicoShape.MouthDimpleR];
        float mouthDimpleL = s[(int)PicoShape.MouthDimpleL];
        float mouthShrugUpper = s[(int)PicoShape.MouthShrugUpper];
        float mouthShrugLower = s[(int)PicoShape.MouthShrugLower];
        float mouthPressR = s[(int)PicoShape.MouthPressR];
        float mouthPressL = s[(int)PicoShape.MouthPressL];

        // Write 61 ExpressionChannel array
        SetBoth(ExpressionChannel.EyeSquintRight, UE_EyeSquintRight, eyeSquintR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.EyeSquintLeft, UE_EyeSquintLeft, eyeSquintL, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.EyeWideRight, UE_EyeWideRight, eyeWideR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.EyeWideLeft, UE_EyeWideLeft, eyeWideL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.BrowPinchRight, UE_BrowPinchRight, browDownR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.BrowPinchLeft, UE_BrowPinchLeft, browDownL, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.BrowLowererRight, UE_BrowLowererRight, browDownR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.BrowLowererLeft, UE_BrowLowererLeft, browDownL, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.BrowInnerUpRight, UE_BrowInnerUpRight, browInnerUp, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.BrowInnerUpLeft, UE_BrowInnerUpLeft, browInnerUp, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.BrowOuterUpRight, UE_BrowOuterUpRight, browOuterUpR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.BrowOuterUpLeft, UE_BrowOuterUpLeft, browOuterUpL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.CheekSquintRight, UE_CheekSquintRight, cheekSquintR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.CheekSquintLeft, UE_CheekSquintLeft, cheekSquintL, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.CheekPuffRight, UE_CheekPuffRight, cheekPuff, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.CheekPuffLeft, UE_CheekPuffLeft, cheekPuff, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.JawOpen, UE_JawOpen, jawOpen, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.JawRight, UE_JawRight, jawRight, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.JawLeft, UE_JawLeft, jawLeft, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.JawForward, UE_JawForward, jawForward, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthClosed, UE_MouthClosed, mouthClose, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.LipSuckUpperRight, UE_LipSuckUpperRight, mouthRollUpper, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.LipSuckUpperLeft, UE_LipSuckUpperLeft, mouthRollUpper, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.LipSuckLowerRight, UE_LipSuckLowerRight, mouthRollLower, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.LipSuckLowerLeft, UE_LipSuckLowerLeft, mouthRollLower, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.LipFunnelUpperRight, UE_LipFunnelUpperRight, mouthFunnel, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.LipFunnelUpperLeft, UE_LipFunnelUpperLeft, mouthFunnel, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.LipFunnelLowerRight, UE_LipFunnelLowerRight, mouthFunnel, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.LipFunnelLowerLeft, UE_LipFunnelLowerLeft, mouthFunnel, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.LipPuckerUpperRight, UE_LipPuckerUpperRight, mouthPucker, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.LipPuckerUpperLeft, UE_LipPuckerUpperLeft, mouthPucker, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.LipPuckerLowerRight, UE_LipPuckerLowerRight, mouthPucker, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.LipPuckerLowerLeft, UE_LipPuckerLowerLeft, mouthPucker, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthUpperUpRight, UE_MouthUpperUpRight, mouthUpperUpR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthUpperUpLeft, UE_MouthUpperUpLeft, mouthUpperUpL, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthUpperDeepenRight, UE_MouthUpperDeepenRight, mouthUpperUpR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthUpperDeepenLeft, UE_MouthUpperDeepenLeft, mouthUpperUpL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.NoseSneerRight, UE_NoseSneerRight, noseSneerR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.NoseSneerLeft, UE_NoseSneerLeft, noseSneerL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthLowerDownRight, UE_MouthLowerDownRight, mouthLowerDownR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthLowerDownLeft, UE_MouthLowerDownLeft, mouthLowerDownL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthUpperRight, UE_MouthUpperRight, mouthRight, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthUpperLeft, UE_MouthUpperLeft, mouthLeft, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthLowerRight, UE_MouthLowerRight, mouthRight, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthLowerLeft, UE_MouthLowerLeft, mouthLeft, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthCornerPullRight, UE_MouthCornerPullRight, mouthSmileR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthCornerPullLeft, UE_MouthCornerPullLeft, mouthSmileL, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthCornerSlantRight, UE_MouthCornerSlantRight, mouthSmileR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthCornerSlantLeft, UE_MouthCornerSlantLeft, mouthSmileL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthFrownRight, UE_MouthFrownRight, mouthFrownR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthFrownLeft, UE_MouthFrownLeft, mouthFrownL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthStretchRight, UE_MouthStretchRight, mouthStretchR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthStretchLeft, UE_MouthStretchLeft, mouthStretchL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthDimpleRight, UE_MouthDimpleRight, mouthDimpleR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthDimpleLeft, UE_MouthDimpleLeft, mouthDimpleL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthRaiserUpper, UE_MouthRaiserUpper, mouthShrugUpper, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthRaiserLower, UE_MouthRaiserLower, mouthShrugLower, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthPressRight, UE_MouthPressRight, mouthPressR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthPressLeft, UE_MouthPressLeft, mouthPressL, expressionChannelsOut, unifiedOut);

        SetBoth(ExpressionChannel.MouthTightenerRight, UE_MouthTightenerRight, mouthPressR, expressionChannelsOut, unifiedOut);
        SetBoth(ExpressionChannel.MouthTightenerLeft, UE_MouthTightenerLeft, mouthPressL, expressionChannelsOut, unifiedOut);

        // TongueOut + optional external directional tongue
        if (externalTongue is { HasData: true } ext)
        {
            unifiedOut[UE_TongueOut] = overrideTongueOutFromExternal
                ? MathF.Max(shapedTongueOut, ext.TongueOut)
                : shapedTongueOut;

            unifiedOut[UE_TongueUp] = ext.TongueUp;
            unifiedOut[UE_TongueDown] = ext.TongueDown;
            unifiedOut[UE_TongueRight] = ext.TongueRight;
            unifiedOut[UE_TongueLeft] = ext.TongueLeft;
            unifiedOut[UE_TongueRoll] = ext.TongueRoll;

            if (ext.HasExtendedShapes)
            {
                unifiedOut[UE_TongueBendDown] = ext.TongueBendDown;
                unifiedOut[UE_TongueCurlUp] = ext.TongueCurlUp;
                unifiedOut[UE_TongueSquish] = ext.TongueSquish;
                unifiedOut[UE_TongueFlat] = ext.TongueFlat;
                unifiedOut[UE_TongueTwistRight] = ext.TongueTwistRight;
                unifiedOut[UE_TongueTwistLeft] = ext.TongueTwistLeft;
            }
        }
        else
        {
            unifiedOut[UE_TongueOut] = shapedTongueOut;
        }
    }

    private static void SetBoth(
        ExpressionChannel ch,
        int unifiedIndex,
        float value,
        Span<float> expressionChannelsOut,
        Span<float> unifiedOut)
    {
        float clamped = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
        expressionChannelsOut[(int)ch] = clamped;
        unifiedOut[unifiedIndex] = clamped;
    }
}
