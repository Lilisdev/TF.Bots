using System;

namespace TF.Bots.Core;

/// <summary>Shared analysis: an item two archers can go for. The chance that one takes it, and that it gets it
/// rather than the other. Weights fitted on recorded human 1v1 matches (Bot.Arena race-eval, tools/race_score.py),
/// checked on others. Frames: BotRoutes' fastest ways (Far: none found).</summary>
internal static class BotRace
{
    /// <summary>The chance of <see cref="Takes"/> is over this many frames.</summary>
    internal const int Within = 120;
    // A lone archer (no enemy left): the model never saw one; the other is then put far away.
    internal const float NoFoe = 400f;

    static float Gap(float mine, float other, float k) => MathF.Tanh((other - mine) / k);
    static float Cap(int frames) => Math.Min(frames, 200);
    static float Sig(float z) => 1f / (1f + MathF.Exp(-Math.Clamp(z, -30f, 30f)));

    /// <summary>The chance (0..1) that this archer takes the item within <see cref="Within"/> frames. Fitted on humans, who often want
    /// something else: an archer that runs straight to it takes it far more often (measure race), so this is no chance of success.</summary>
    internal static float Takes(bool chest, int frames, int foeFrames, float dist, float foeDist, float risk, int arrows)
    {
        float f = Cap(frames), g = Cap(foeFrames), r = Math.Clamp(risk, 1e-4f, 1f - 1e-4f), logit = MathF.Log(r / (1f - r));
        ReadOnlySpan<float> w = chest
            ? stackalloc float[] { -2.885f, -0.545f, 1.119f, 0.405f, -0.259f, 1.33f, 1.284f, 0.795f, -0.413f, 0.449f, 0.085f }
            : stackalloc float[] { -2.31f, -0.76f, 0.71f, 0.395f, -0.062f, 1.357f, 0.414f, 0.726f, -0.457f, -0.248f, -0.5f };
        return Sig(w[0] + w[1] * dist / 100f + w[2] * MathF.Exp(-dist / 40f) + w[3] * Gap(dist, foeDist, 40f)
            + w[4] * f / 60f + w[5] * MathF.Exp(-f / 25f) + (f >= 200f ? w[6] : 0f) + w[7] * Gap(f, g, 20f)
            + w[8] * logit + (arrows == 0 ? w[9] : 0f) + w[10] * Math.Min(arrows, 6) / 3f);
    }

    /// <summary>If one of the two takes it soon, the chance (0..1) that it is this archer.</summary>
    internal static float First(bool chest, int frames, int foeFrames, float dist, float foeDist)
    {
        float f = Cap(frames), g = Cap(foeFrames);
        return chest
            ? Sig(-0.217f * Gap(dist, foeDist, 40f) + 3.232f * Gap(dist, foeDist, 120f) + 0.548f * Gap(f, g, 20f) + 1.838f * Gap(f, g, 60f))
            : Sig(-0.626f * Gap(dist, foeDist, 40f) + 3.881f * Gap(dist, foeDist, 120f) + 0.543f * Gap(f, g, 20f) + 1.479f * Gap(f, g, 60f));
    }

    /// <summary><see cref="Takes"/> and <see cref="First"/> against every enemy. Fitted with one, and the same numbers with one.
    /// With several, each enemy's odds against this archer add up (Plackett and Luce's ranking from the pairs: three equals get a
    /// third each), and what is taken off First is taken off Takes. Checked in the model only, never on human matches.</summary>
    internal static (float takes, float first) Of(bool chest, int frames, float dist, ReadOnlySpan<int> foeFrames, ReadOnlySpan<float> foeDist, float risk, int arrows)
    {
        int rival = Rival(chest, frames, dist, foeFrames, foeDist);
        int other = rival < 0 ? BotRoutes.Far : foeFrames[rival]; float away = rival < 0 ? NoFoe : foeDist[rival];
        float takes = Takes(chest, frames, other, dist, away, risk, arrows), pair = First(chest, frames, other, dist, away);
        if (foeFrames.Length < 2) return (takes, pair);
        float odds = 0f;
        for (int k = 0; k < foeFrames.Length; k++) { float p = Math.Max(1e-6f, First(chest, frames, foeFrames[k], dist, foeDist[k])); odds += (1f - p) / p; }
        float first = 1f / (1f + odds);
        return (takes * Math.Min(1f, first / Math.Max(1e-6f, pair)), first);
    }

    /// <summary>Which enemy matters most for this item: the one this archer is least likely to beat to it (-1: no enemy).</summary>
    internal static int Rival(bool chest, int frames, float dist, ReadOnlySpan<int> foeFrames, ReadOnlySpan<float> foeDist)
    {
        int rival = -1; float least = float.MaxValue;
        for (int k = 0; k < foeFrames.Length; k++)
        {
            float first = First(chest, frames, foeFrames[k], dist, foeDist[k]);
            if (first < least) { least = first; rival = k; }
        }
        return rival;
    }
}
