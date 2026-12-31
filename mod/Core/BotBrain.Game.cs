using System;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of BotBrain: plans from the running level.</summary>
internal sealed partial class BotBrain
{
    // One plan at a time per brain: started from the level (Start), used by the game's next read (Finish).
    bool started;
    double waitedMs, worstWaitMs;
    // Where a slow plan's time goes, written for each one of 25 ms or more: reading the level, the other thread's start, the
    // search, and the collections meanwhile.
    const double SlowMs = 25;
    double readMs; int askedFrame, askedRound, gc0, gc1, gc2;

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
        EndWarm();
        // A plan is due, or a teammate stepped into the running shot's line before its release (BotSearch.AllyReplan).
        if (!PlanDue(search.Sight?.FlyingCount() ?? ArrowSignature(level)) && !(ReleaseNext && search.ReleaseMeetsAlly(level, me, prevJump, prevDodge, Current, Clock))) return;
        askedAt = System.Diagnostics.Stopwatch.GetTimestamp(); askedFrame = (int)level.FrameCounter; askedRound = level.Session?.RoundIndex ?? 0;
        gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2);
        search.Prepare(level, me);
        asked = (prevJump, prevDodge, Clock > 0 && Clock < RunningFor(Current) ? Current : null, Clock, goTo());
        seed = Seed(level, me, index, search.Sight); seat = index; started = true;
        readMs = Ms(askedAt); askedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        if (ahead) (work ??= Worker(Run)).Start(); else Run();
    }

    /// <summary>With <see cref="Lead"/>, once an update is over: the plan for the frame after the promised ones starts, when the last one is over.</summary>
    public void StartAhead(Level level, Player me, int index, int delay, Func<BotMacro?> goTo)
    {
        EndWarm();
        if (!Look(delay, search.Sight?.FlyingCount() ?? ArrowSignature(level))) return;
        long from = System.Diagnostics.Stopwatch.GetTimestamp();
        search.Prepare(level, me);
        Ask(goTo(), Seed(level, me, index, search.Sight), index);
        readMs = Ms(from);
        if (LogPlans && readMs >= SlowMs) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot ahead P{index + 1}: reading the level held the game {readMs:0.0} ms, frame {(int)level.FrameCounter}"));
    }

    int warmed;

    /// <summary>The archer is frozen (a round's start): its buttons do nothing, so nothing waits for a plan. The first
    /// reading of a level and the first plans are slow (up to 141 ms, 25/12): a few are made meanwhile and thrown away.
    /// Decisions stay the same as without it: the plans are another search's, the level is only glanced at
    /// (BotWorld.Glance), and <paramref name="rehearse"/> goes through the path to the goal without keeping anything.</summary>
    public void Warm(Level level, Player me, int index, BotSearchSetup setup, Action rehearse)
    {
        if (!warming) { warming = true; warmed = 0; }
        if (warmed >= 3 || Busy) return;
        spare ??= new BotSearch { PlansFromNow = true };
        setup.Apply(spare); spare.Sight = search.Sight;
        bool once = warmed++ == 0;
        BotWorld.Glance(() => { if (once) rehearse(); spare.Prepare(level, me); });
        asked = (false, false, null, 0, null);
        (work ??= Worker(Run)).Start();
    }

    /// <summary>Waits for the warm-up's last plan, if any; nothing of it is left but the compiled code.</summary>
    void EndWarm()
    {
        if (!warming) return;
        warming = false;
        // Over before the spare search goes: a thread that only starts now would take the real one instead. A failure of a
        // plan nobody plays is nobody's.
        try { work?.Wait(); } catch (InvalidOperationException) { }
        spare = null;
    }

    /// <summary>The buttons, once the plan started is over.</summary>
    public SimInput Finish()
    {
        if (started)
        {
            waitedMs = work?.Wait() ?? 0; started = false; worstWaitMs = Math.Max(worstWaitMs, waitedMs);
            double planMs = watch.Elapsed.TotalMilliseconds;
            if (LogPlans && (waitedMs >= SlowMs || planMs >= SlowMs || readMs >= SlowMs)) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot slow plan P{seat + 1}: round {askedRound + 1} frame {askedFrame}, game waited {waitedMs:0.0} ms, read {readMs:0.0} ms, started after {wokeMs:0.0} ms, search {planMs:0.0} ms, nodes {search.Nodes}, collections {GC.CollectionCount(0) - gc0}/{GC.CollectionCount(1) - gc1}/{GC.CollectionCount(2) - gc2}"));
            if (BotWork.Checks) CheckAgain();
            if (BotWork.Budget || BudgetMs > 0) Spare(planMs);
            bool says = LogPlans && sinceLog >= 60;
            Pick(seed, seat);
            if (says && work != null) { Console.WriteLine($"[TF.Bots] bot plan P{seat + 1}: made on another thread, the game waited {worstWaitMs:0.0} ms at most"); worstWaitMs = 0; }
        }
        return Advance();
    }

    /// <summary>Milliseconds of search a 60 Hz frame may take on average (the BOT CPU option, BotHost.SetCpu); 0: no limit, 6 with botbudget.</summary>
    public double BudgetMs;
    double usualMs;

    /// <summary>A time budget (BotWork.Budget): as many frames between plans, 1 to 4, as keep the search under BudgetMs a frame.
    /// Not fewer nodes a plan: the candidates cut first would be the last listed, the shots. A new arrow is still planned for
    /// at once.</summary>
    void Spare(double planMs)
    {
        usualMs += (planMs - usualMs) * 0.1;
        int every = Math.Clamp((int)Math.Ceiling(usualMs / (BudgetMs > 0 ? BudgetMs : 6)), 1, 4);
        if (every == ReplanEvery) return;
        ReplanEvery = every;
        if (LogPlans) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot budget P{seat + 1}: a plan every {every} frames ({usualMs:0.0} ms a plan)"));
    }

    /// <summary>Leaves the plan started, if any (another level, or no archer to play it). With <see cref="Lead"/> it ends by itself, unread.</summary>
    public void Drop()
    {
        EndWarm();
        if (Lead >= 0) Interrupt(); else if (started) work?.Wait();
        started = false;
    }

    // Tests (TFBOTS_PREVIEW=botcheck): the same search again on the game's thread must give the same scores.
    float[]? first; static int same, different;
    void CheckAgain()
    {
        int n = search.CandCount, nodes = search.Nodes; first ??= new float[64];
        for (int c = 0; c < n; c++) first[c] = search.Searched[c] ? search.Score[c] : float.NaN;
        search.Prepared(); Run(); bool ok = search.CandCount == n && search.Nodes == nodes;
        for (int c = 0; ok && c < n; c++) ok = BitConverter.SingleToInt32Bits(first[c]) == BitConverter.SingleToInt32Bits(search.Searched[c] ? search.Score[c] : float.NaN);
        if (ok) same++; else different++;
        if ((same + different) % 120 == 0 || !ok && different < 10) Console.WriteLine($"[TF.Bots] bot plan check: {same} the same, {different} different");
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
