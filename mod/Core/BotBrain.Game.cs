using System;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of BotBrain: plans from the running level.</summary>
internal sealed partial class BotBrain
{
    /// <summary>Buttons for this frame. <paramref name="goTo"/> gives the path-finder's step
    /// toward the bot's goal (a bonus in the search, not an order); called only when planning.</summary>
    public SimInput Next(Level level, Player me, int index, bool prevJump, bool prevDodge, Func<BotMacro?> goTo)
    {
        // A plan is due, or a teammate stepped into the running shot's line before its release (BotSearch.AllyReplan).
        if (PlanDue(search.Sight?.FlyingCount() ?? ArrowSignature(level)) || (ReleaseNext && search.ReleaseMeetsAlly(level, me, prevJump, prevDodge, Current, Clock)))
        {
            // The clock is only measured for the log line; it never changes a decision.
            watch.Restart();
            search.Search(level, me, prevJump, prevDodge, Clock > 0 && Clock < RunningFor(Current) ? Current : null, Clock, goTo());
            watch.Stop();
            Pick(Seed(level, me, index, search.Sight), index);
        }
        return Advance();
    }

    /// <summary>Changes when a flying arrow appears or disappears (a new threat replans at once).</summary>
    static int ArrowSignature(Level level)
    {
        int n = 0;
        foreach (var e in level[GameTags.Arrow])
            if (e is Arrow a && ArrowPath.Flying(a)) n++;
        return n;
    }

    /// <summary>Small integer hash of the level's state (no clock, no Random).</summary>
    static uint Seed(Level level, Player me, int index, BotSight? sight)
    {
        uint h = 2166136261u;
        void Mix(int v) { h = (h ^ (uint)v) * 16777619u; }
        Mix((int)level.FrameCounter);
        Mix(index);
        if (sight != null)
        {
            Mix((int)Math.Round(me.X)); Mix((int)Math.Round(me.Y));
            foreach (var o in sight.Others) { Mix(o.Index); Mix((int)Math.Round(o.A.Pos.X)); Mix((int)Math.Round(o.A.Pos.Y)); }
        }
        else foreach (var e in level[GameTags.Player])
            if (e is Player p && !p.Dead) { Mix(p.PlayerIndex); Mix((int)Math.Round(p.X)); Mix((int)Math.Round(p.Y)); }
        h ^= h >> 15; h *= 0x2c1b3c6du; h ^= h >> 12;
        return h;
    }
}
