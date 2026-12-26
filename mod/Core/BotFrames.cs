using System;

namespace TF.Bots.Core;

/// <summary>The search counts in whole frames of 60 a second; the game steps by whatever the screen gives (0.417 of a frame at 144 Hz),
/// and by less while a time orb slows it down.</summary>
internal static class BotFrames
{
    /// <summary>TowerFall's step is never exactly 1: one this much short of a frame is one.</summary>
    internal const float Slack = 0.05f;

    /// <summary>A step the search can play at. The game's own are 1 + 1/120 of a frame at the most.</summary>
    internal static bool Playable(float step) => step > 0f && step <= 1.0084f;

    /// <summary>One more step: true when a frame is over and a plan is due. What is left over counts for the next one, so there are
    /// 60 plans a second whatever the screen, 2 or 3 steps apart at 144 Hz. A step of a whole frame leaves nothing over: steps of 1 + 1/120,
    /// a slow machine's, would pile up a plan every 2 seconds, played all at once when an orb slows the game down.</summary>
    internal static bool Over(ref float since, float step)
    {
        if (step >= 1f - Slack) { since = 0f; return true; }
        since += step;
        if (since < 1f - Slack) return false;
        since = Math.Max(0f, since - 1f);
        return true;
    }
}
