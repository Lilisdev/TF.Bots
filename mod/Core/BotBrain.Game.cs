using System;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of BotBrain: plans from the running level.</summary>
internal sealed partial class BotBrain
{
    // One plan at a time per brain: started from the level (Start), used by the game's next read (Finish).
    bool started; uint seed; int seat;
    (bool jump, bool dodge, BotMacro? running, int clock, BotMacro? goTo) asked;
    double waitedMs, worstWaitMs;

    /// <summary>Buttons for this frame. <paramref name="goTo"/> gives the path-finder's step
    /// toward the bot's goal (a bonus in the search, not an order); called only when planning.</summary>
    public SimInput Next(Level level, Player me, int index, bool prevJump, bool prevDodge, Func<BotMacro?> goTo)
    {
        Start(level, me, index, prevJump, prevDodge, goTo, false);
        return Finish();
    }

    /// <summary>Reads the level and starts the plan if one is due; <paramref name="ahead"/>: on the bots' thread.</summary>
    public void Start(Level level, Player me, int index, bool prevJump, bool prevDodge, Func<BotMacro?> goTo, bool ahead)
    {
        // A plan is due, or a teammate stepped into the running shot's line before its release (BotSearch.AllyReplan).
        if (!PlanDue(search.Sight?.FlyingCount() ?? ArrowSignature(level)) && !(ReleaseNext && search.ReleaseMeetsAlly(level, me, prevJump, prevDodge, Current, Clock))) return;
        search.Prepare(level, me);
        asked = (prevJump, prevDodge, Clock > 0 && Clock < RunningFor(Current) ? Current : null, Clock, goTo());
        seed = Seed(level, me, index, search.Sight); seat = index; started = true;
        if (ahead) (work ??= new BotWork(Run)).Start(); else Run();
    }

    BotWork? work;

    void Run()
    {
        // The clock is only measured for the log line; it never changes a decision.
        watch.Restart();
        search.Run(asked.jump, asked.dodge, asked.running, asked.clock, asked.goTo);
        watch.Stop();
    }

    /// <summary>The buttons, once the plan started is over.</summary>
    public SimInput Finish()
    {
        if (started)
        {
            waitedMs = work?.Wait() ?? 0; started = false; worstWaitMs = Math.Max(worstWaitMs, waitedMs);
            if (BotWork.Checks) CheckAgain();
            bool says = LogPlans && sinceLog >= 60;
            Pick(seed, seat);
            if (says && work != null) { Console.WriteLine($"[Hyperfold] bot plan P{seat + 1}: made on another thread, the game waited {worstWaitMs:0.0} ms at most"); worstWaitMs = 0; }
        }
        return Advance();
    }

    /// <summary>Leaves the plan started, if any (another level, or no archer to play it).</summary>
    public void Drop() { if (started) { work?.Wait(); started = false; } }

    // Tests (?preview=botcheck): the same search again on the game's thread must give the same scores.
    float[]? first; static int same, different;
    void CheckAgain()
    {
        int n = search.CandCount, nodes = search.Nodes; first ??= new float[64];
        for (int c = 0; c < n; c++) first[c] = search.Searched[c] ? search.Score[c] : float.NaN;
        search.Prepared(); Run(); bool ok = search.CandCount == n && search.Nodes == nodes;
        for (int c = 0; ok && c < n; c++) ok = BitConverter.SingleToInt32Bits(first[c]) == BitConverter.SingleToInt32Bits(search.Searched[c] ? search.Score[c] : float.NaN);
        if (ok) same++; else different++;
        if ((same + different) % 120 == 0 || !ok && different < 10) Console.WriteLine($"[Hyperfold] bot plan check: {same} the same, {different} different");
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
