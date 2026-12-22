using static VRCFT.PicoSpacePro.Protocol.PicoShape;

namespace VRCFT.PicoSpacePro.Tests;

/// <summary>
/// A deterministic 20 second recording: rest, then blinks, winks, glances, smiles, speech and tongue.
/// Fixtures/space-pro-v1.4.1.json holds what the released v1.4.1 module makes of it.
/// </summary>
internal static class SpaceProTrace
{
    public const int Frames = 1800, SampleEvery = 45;
    public const float Dt = 1f / 90f;

    public static float[] Shapes(int frame)
    {
        var s = new float[52];
        float Noise(int channel) => 0.004f * MathF.Sin(frame * 0.9f + channel * 1.7f);
        for (int i = 0; i < 52; i++) s[i] = 0.02f + 0.004f * (i % 9) + Noise(i);
        float Pulse(int start, int length) => frame < start || frame >= start + length ? 0
            : 0.5f - 0.5f * MathF.Cos((frame - start) * 2 * MathF.PI / length);
        void Add(Protocol.PicoShape shape, float value) => s[(int)shape] = Math.Clamp(s[(int)shape] + value, 0, 1);

        Add(EyeBlinkL, 0.24f + 0.7f * (Pulse(400, 24) + Pulse(520, 60)));
        Add(EyeBlinkR, 0.21f + 0.7f * Pulse(400, 24));
        Add(JawOpen, 0.10f + 0.5f * (Pulse(1000, 40) + Pulse(1050, 30) + Pulse(1090, 45)));
        Add(MouthRollLower, 0.40f);
        Add(EyeLookDownL, 0.05f + 0.4f * Pulse(700, 80));
        Add(EyeLookDownR, 0.05f + 0.4f * Pulse(700, 80));
        Add(EyeLookInL, 0.5f * Pulse(620, 60));
        Add(EyeLookOutR, 0.5f * Pulse(620, 60));
        Add(MouthSmileL, 0.7f * Pulse(820, 150));
        Add(MouthSmileR, 0.6f * Pulse(820, 150));
        Add(EyeBlinkL, 0.2f * Pulse(820, 150));
        Add(EyeBlinkR, 0.2f * Pulse(820, 150));
        Add(MouthPucker, 0.6f * Pulse(1200, 100));
        Add(MouthLeft, 0.5f * Pulse(1320, 70));
        Add(MouthRight, 0.1f * Pulse(1320, 70));
        Add(TongueOut, frame is >= 1450 and < 1560 && frame % 30 > 3 ? 0.9f : 0);
        Add(BrowInnerUp, 0.4f * Pulse(1620, 90));
        Add(EyeSquintL, 0.4f * Pulse(1620, 90));
        s[(int)TongueOut] = MathF.Max(0, s[(int)TongueOut] - 0.05f);
        return s;
    }
}
