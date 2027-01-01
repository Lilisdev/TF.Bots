using System;

namespace TF.Bots.Core;

/// <summary>Which closed chest to go for (user, 22/12: "choisir de se battre pour un coffre central plutôt qu'un coffre de
/// notre côté"). The nearest one is not always the best: a chest far from the enemy is still ours later, a contested one is
/// not. Times are frames of travel (BotMapInfo.Time); no level, no archer: only numbers, so it is checked alone.</summary>
internal static class BotChests
{
    /// <summary>Frames of lead that count as "there first": both open a chest by touching it.</summary>
    internal const int Lead = 10;

    /// <summary>The index of the chest to take, -1 without any in reach. <paramref name="mine"/> and <paramref name="foe"/>:
    /// each archer's time to each chest; <paramref name="between"/>(a, b): from chest a to chest b, the same for both.</summary>
    internal static int Pick(ReadOnlySpan<int> mine, ReadOnlySpan<int> foe, Func<int, int, int> between, int far)
    {
        int best = -1, bestCount = -1, bestTime = int.MaxValue;
        for (int first = 0; first < mine.Length; first++)
        {
            if (mine[first] >= far) continue;
            bool won = mine[first] + Lead <= foe[first] || foe[first] >= far;
            // Meanwhile the enemy takes its own nearest chest among the others, then may come for the rest.
            int count = won ? 1 : 0, taken = -1, foeTime = far;
            for (int k = 0; k < foe.Length; k++) if (k != first && foe[k] < foeTime) { foeTime = foe[k]; taken = k; }
            for (int k = 0; k < mine.Length; k++)
            {
                if (k == first) continue;
                int me = mine[first] + between(first, k);
                int it = k == taken ? foe[k] : taken < 0 ? far : foeTime + between(taken, k);
                if (me < far && (me + Lead <= it || it >= far)) count++;
            }
            // As many chests: the sooner first one, as before.
            if (count > bestCount || count == bestCount && mine[first] < bestTime) { best = first; bestCount = count; bestTime = mine[first]; }
        }
        return best;
    }
}
