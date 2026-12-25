using System;
using TF.Bots.Core;

/// <summary>BotChests.Pick on chests along a line: positions, one frame a pixel.</summary>
internal static class ChestChecks
{
    const int Far = 600;
    static int Pick(int me, int foe, params int[] chests)
    {
        int[] mine = Array.ConvertAll(chests, c => Math.Abs(c - me)), its = Array.ConvertAll(chests, c => Math.Abs(c - foe));
        return BotChests.Pick(mine, its, (a, b) => Math.Abs(chests[a] - chests[b]), Far);
    }

    internal static void Run(Action<bool, string> check)
    {
        check(Pick(0, 300) == -1, "chests: none, no goal");
        check(Pick(0, 300, 80) == 0, "chests: a single one is the goal");
        check(Pick(100, 300, 60, 180) == 1, "chests: the central one first, ours is still ours afterwards");
        check(Pick(100, 300, 60, 290) == 0, "chests: not the enemy's own, lost in advance");
        check(Pick(100, 5000, 60, 180) == 0, "chests: an enemy too far to race: the nearest first");
        check(BotChests.Pick([Far, 50], [10, 40], (_, _) => 100, Far) == 1, "chests: one out of reach is never the goal");
    }
}
