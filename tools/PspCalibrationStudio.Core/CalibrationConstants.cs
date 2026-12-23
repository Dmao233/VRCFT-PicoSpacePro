namespace VRCFT.PicoSpacePro.CalibrationStudio.Core;

public sealed record CalibrationStageDefinition(
    string Key,
    string TitleZh,
    string TitleEn,
    string TipZh,
    string TipEn,
    double PrepDurationSec = CalibrationConstants.PrepDurationSec,
    double HoldDurationSec = CalibrationConstants.HoldDurationSec);

public static class CalibrationConstants
{
    public const string StudioVersion = "1.5.2";
    public const string SubmissionEmail = "gucenfang@icloud.com";
    public const int PrimaryPort = 29765;
    public const int LegacyPort = 29763;
    public const double PrepDurationSec = 1.5;
    public const double HoldDurationSec = 3.5;

    /// <summary>The user has just clicked Start and still has to look back at the center.</summary>
    public const double FirstStagePrepDurationSec = 3.0;

    /// <summary>Four directions, 1.5 seconds each.</summary>
    public const double EyeGazeHoldDurationSec = 6.0;

    public const string NeutralStage = "neutral";
    public const string EyeGazeStage = "eye_gaze";

    /// <summary>Same limits SessionCalibration uses to trust a gaze center: median offset, and P10 to P90 spread.</summary>
    public const float NeutralGazeOffsetLimit = 0.06f;
    public const float NeutralGazeSpreadLimit = 0.16f;

    public const int ShapeCount = 52;
    public const int ExtraVisemeCount = 20;
    public const int VideoInputValidCount = 10;
    public const int EmotionProbCount = 10;

    /// <summary>
    /// Exact 52-slot PICO wire order matching PicoShape enum (0..51) and psp_face_probe.py.
    /// </summary>
    public static readonly string[] PicoShapeNames =
    [
        "EyeLookDownL", "NoseSneerL", "EyeLookInL", "BrowInnerUp", "BrowDownR", "MouthClose",
        "MouthLowerDownR", "JawOpen", "MouthUpperUpR", "MouthShrugUpper", "MouthFunnel",
        "EyeLookInR", "EyeLookDownR", "NoseSneerR", "MouthRollUpper", "JawRight", "BrowDownL",
        "MouthShrugLower", "MouthRollLower", "MouthSmileL", "MouthPressL", "MouthSmileR",
        "MouthPressR", "MouthDimpleR", "MouthLeft", "JawForward", "EyeSquintL", "MouthFrownL",
        "EyeBlinkL", "CheekSquintL", "BrowOuterUpL", "EyeLookUpL", "JawLeft", "MouthStretchL",
        "MouthPucker", "EyeLookUpR", "BrowOuterUpR", "CheekSquintR", "EyeBlinkR", "MouthUpperUpL",
        "MouthFrownR", "EyeSquintR", "MouthStretchR", "CheekPuff", "EyeLookOutL", "EyeLookOutR",
        "EyeWideR", "EyeWideL", "MouthRight", "MouthDimpleL", "MouthLowerDownL", "TongueOut"
    ];

    public static readonly (string Left, string Right)[] SymmetryPairs =
    [
        ("EyeBlinkL", "EyeBlinkR"),
        ("EyeWideL", "EyeWideR"),
        ("EyeSquintL", "EyeSquintR"),
        ("EyeLookUpL", "EyeLookUpR"),
        ("EyeLookDownL", "EyeLookDownR"),
        ("EyeLookInL", "EyeLookInR"),
        ("EyeLookOutL", "EyeLookOutR"),
        ("BrowDownL", "BrowDownR"),
        ("BrowOuterUpL", "BrowOuterUpR"),
        ("CheekSquintL", "CheekSquintR"),
        ("NoseSneerL", "NoseSneerR"),
        ("MouthSmileL", "MouthSmileR"),
        ("MouthFrownL", "MouthFrownR"),
        ("MouthDimpleL", "MouthDimpleR"),
        ("MouthStretchL", "MouthStretchR"),
        ("MouthPressL", "MouthPressR"),
        ("MouthUpperUpL", "MouthUpperUpR"),
        ("MouthLowerDownL", "MouthLowerDownR")
    ];

    /// <summary>
    /// Canonical 10 calibration stages aligned with tools/psp_face_probe.py and ReplayAnalyzer.cs.
    /// </summary>
    public static readonly IReadOnlyList<CalibrationStageDefinition> CanonicalStages =
    [
        new(NeutralStage,   "放松静息",     "Neutral Rest",        "目视正前方，完全放松面部、自然闭嘴",       "Look straight ahead, relax face & close mouth naturally",
            PrepDurationSec: FirstStagePrepDurationSec),
        new("blink_squint", "闭眼与眯眼",   "Blink & Squint",      "先自然闭眼 1 秒，再用力眯眼",             "Close eyes firmly for 1s, then squint tightly"),
        new("eye_wide",     "睁大眼睛",     "Eye Wide",            "尽量睁大双眼",                           "Open both eyes as wide as possible"),
        new("brow_up",      "挑眉",         "Brow Up",             "用力向上抬起双眉",                       "Raise both eyebrows upward"),
        new("brow_down",    "皱眉",         "Brow Down",           "用力向下皱紧双眉",                       "Furrow and lower both eyebrows"),
        new(EyeGazeStage,   "眼球四向转动", "Eye Gaze 4-Way",      "眼球依次向上、下、左、右看到极限",         "Look up, down, left, and right to full range",
            HoldDurationSec: EyeGazeHoldDurationSec),
        new("jaw_open",     "张大嘴",       "Jaw Open",            "大幅度张开下巴（发“啊”音）",             "Open jaw wide (say 'Ah')"),
        new("smile",        "微笑 / 大笑",  "Smile",               "用力微笑、嘴角向两侧上方拉起",             "Smile widely, lifting both mouth corners"),
        new("pucker_puff",  "撅嘴与鼓腮",   "Pucker & Cheek Puff", "先用力嘟嘴/撅嘴，再鼓起双颊",             "Pucker lips tightly, then puff both cheeks"),
        new("tongue_misc",  "吐舌与抿嘴",   "Tongue & Lip Press",  "用力伸出舌头，最后轻抿双唇",               "Stick tongue out fully, then lightly press lips")
    ];

    // Key indices for fast live telemetry
    public const int IdxEyeLookDownL = 0;
    public const int IdxEyeLookInL = 2;
    public const int IdxJawOpen = 7;
    public const int IdxEyeLookInR = 11;
    public const int IdxEyeLookDownR = 12;
    public const int IdxMouthSmileL = 19;
    public const int IdxMouthSmileR = 21;
    public const int IdxEyeBlinkL = 28;
    public const int IdxEyeLookUpL = 31;
    public const int IdxMouthPucker = 34;
    public const int IdxEyeLookUpR = 35;
    public const int IdxEyeBlinkR = 38;
    public const int IdxCheekPuff = 43;
    public const int IdxEyeLookOutL = 44;
    public const int IdxEyeLookOutR = 45;
    public const int IdxTongueOut = 51;
}
