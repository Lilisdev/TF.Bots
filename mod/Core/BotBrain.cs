using System;
using System.Diagnostics;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Runs the search (BotSearch) and holds the chosen macro-action between plans. A new
/// plan when the running macro's script is over, every <see cref="ReplanEvery"/> frames, or at
/// once when the set of flying arrows changes (a new threat). The choice is pseudo-random among
/// the top 3 within <see cref="BotParams.Margin"/> of the best (weights 3, 2, 1), from a hash of
/// the level's state: the level's frame counter, the archers' rounded positions and the bot's
/// index, so the same state picks the same. A losing line (death) is never in the pool
/// when a line without death exists: the margin is far smaller than the death penalty.</summary>
internal sealed partial class BotBrain
{
    /// <summary>Frames between plans at most (the mod: 1, a plan every frame; Bot.Arena: --replan).</summary>
    public int ReplanEvery = 4;
    static readonly string[] trials = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Split(',');
    /// <summary>The mod's <see cref="ReplanEvery"/> for a kind: 1 unless TFBOTS_PREVIEW has "replan2" or "replan4" (every
    /// search bot), or "replan4:ID" (that kind alone, so that a duel can tell; it wins over the word for all). Off by
    /// default: fewer plans change what the bot does.</summary>
    internal static int ReplanFor(string kindId) => ReplanIn(trials, kindId);
    internal static int ReplanIn(string[] words, string kindId)
    {
        foreach (string whose in new[] { ":" + kindId, "" })
            foreach (int every in new[] { 2, 4 })
                if (Array.IndexOf(words, "replan" + every + whose) >= 0) return every;
        return 1;
    }
    /// <summary>The running macro is kept whenever it is within <see cref="BotParams.Margin"/> of
    /// the best (no new draw among the top 3): planning every frame then does not change its mind
    /// between near-equal moves at each frame (zigzag). Deterministic.</summary>
    public bool KeepRunning;
    public int NodeBudget { get => search.NodeBudget; set => search.NodeBudget = value; }
#if HF_ARENA
    public bool Legacy { get => search.Legacy; set => search.Legacy = value; }
#endif
    readonly BotSearch search = new();
    /// <summary>The search's weights (the mod: the defaults).</summary>
    public BotParams P { get => search.P; set => search.P = value; }
    /// <summary>One console line a second with the plan (the mod; Bot.Arena turns it off).</summary>
    public bool LogPlans = true;
    readonly int[] order = new int[64];
    static readonly int[] Weights = { 3, 2, 1 };

    public BotMacro Current { get; private set; } = new(BotMacro.Kind.Idle);
    public int Clock { get; private set; }
    int sinceReplan = int.MaxValue / 2, lastArrowSig = -1, sinceLog = int.MaxValue / 2;
    readonly Stopwatch watch = new();
    // Slowest plan and most nodes since the last log line (the log shows the worst, not a sample).
    double worstUs; int worstNodes;

    /// <summary>A new plan is due: the running macro's script is over, every
    /// <see cref="ReplanEvery"/> frames, or the flying arrows changed (<paramref name="arrowSig"/>).</summary>
    internal bool PlanDue(int arrowSig)
    {
        bool locked = Clock < LockFrames(Current);
        bool due = !locked && (Clock == Current.Length || sinceReplan >= ReplanEvery || arrowSig != lastArrowSig);
        lastArrowSig = arrowSig;
        return due && Afford();
    }

    /// <summary>BOT CPU (user, 1/1: « on parle de cpu, quantité de compute par sec. pas d'ingérence »): search nodes a second given to this bot,
    /// counted, not timed, so the same on every device; 0: no limit. The bot spends them as it plans: each frame brings a sixtieth, up to
    /// half a second kept; a plan due is made when a quarter of its own nodes is there, with as many as there are, at most its own.</summary>
    public double NodesPerSecond;
    /// <summary>What our search bots spend at most: 5000 nodes a plan, a plan a frame.</summary>
    public const int DefaultNodesPerSecond = 300_000;
    double bank; int own, capped = -1; bool banked;
    /// <summary>Nodes there now (tests).</summary>
    internal double Bank => bank;

    void Earn() { if (NodesPerSecond > 0) bank = Math.Min(bank + NodesPerSecond / 60, Math.Max(NodesPerSecond / 2, own)); }

    bool Afford()
    {
        if (NodesPerSecond <= 0) return true;
        if (!banked) { banked = true; bank = NodesPerSecond / 2; }   // a match starts with what may be kept
        if (search.NodeBudget != capped) own = search.NodeBudget;   // set again by the caller (BotSearchSetup), or the first time
        if (bank < own / 4.0) return false;
        search.NodeBudget = capped = (int)Math.Min(own, bank);
        return true;
    }

    /// <summary>The running macro's buttons for this frame (after a plan, if one was due).</summary>
    internal SimInput Advance()
    {
        var input = Current.Input(Clock);
        Clock++; sinceReplan++; sinceLog++; Earn();
        return input;
    }

    /// <summary>A reflex (BotInput's parry or last-moment dodge) pressed the buttons this frame:
    /// the running macro is void, plan again next frame.</summary>
    public void Interrupt()
    {
        Current = new BotMacro(BotMacro.Kind.Idle); Clock = 0; sinceReplan = int.MaxValue / 2; Forget();
    }

    /// <summary>The running shot's release is the next button (BotSearch.AllyReplan): when no plan is
    /// due the caller checks it against the teammates (BotSearch.ReleaseMeetsAlly) and plans if it meets one.</summary>
    internal bool ReleaseNext => search.AllyReplan && Current.What == BotMacro.Kind.Shoot && Clock == 1;

    /// <summary>Frames a macro must run before a new plan may cut it (a shot needs its aim frame
    /// and its release, a hyperdash its dodge and its jump).</summary>
    static int LockFrames(BotMacro m) => m.What switch
    {
        BotMacro.Kind.Shoot or BotMacro.Kind.ShootOn => 2, BotMacro.Kind.Hyper => 2, BotMacro.Kind.Dodge => 1,
        BotMacro.Kind.JumpHeld or BotMacro.Kind.Hop or BotMacro.Kind.Drop => 1,
        // The aerial macros: the jump (or the first dodge), the slide, its cancel and the jump.
        BotMacro.Kind.JumpDodge or BotMacro.Kind.DodgeChain or BotMacro.Kind.WallJump or BotMacro.Kind.LedgeDrop => 1, BotMacro.Kind.HyperLong => BotMacro.HyperCancel + 2,
        BotMacro.Kind.Skate => BotMacro.HyperCancel + 1, BotMacro.Kind.WallHyper => BotMacro.WallKickAt + 1, _ => 0,
    };

    /// <summary>Runs the search from the state set on it (Bot.Arena: <see cref="Search"/>'s
    /// Begin/Add*) and picks the move from <paramref name="seed"/>.</summary>
    internal void Plan(bool prevJump, bool prevDodge, BotMacro? goTo, uint seed, int index)
    {
        watch.Restart();
        search.Run(prevJump, prevDodge, Clock > 0 && Clock < RunningFor(Current) ? Current : null, Clock, goTo);
        watch.Stop();
        Pick(seed, index);
    }

    internal BotSearch Search => search;

    /// <summary>Frames the running macro is offered as "keep going" (12, or the whole script of
    /// the longer aerial macros, so a JumpDodge reaches its dodge).</summary>
    static int RunningFor(BotMacro m) => Math.Max(12, m.Length);

    /// <summary>Picks among the searched moves: pseudo-random from <paramref name="h"/> among
    /// the top 3 within the margin of the best.</summary>
    void Pick(uint h, int index)
    {
        sinceReplan = 0;
        if (NodesPerSecond > 0) bank -= search.Nodes;
        worstUs = Math.Max(worstUs, watch.Elapsed.TotalMilliseconds * 1000);
        worstNodes = Math.Max(worstNodes, search.Nodes);

        int n = 0;
        for (int c = 0; c < search.CandCount; c++) if (search.Searched[c]) order[n++] = c;
        if (n == 0) return;
        // Insertion sort, best first; ties keep the candidate order (deterministic).
        for (int i = 1; i < n; i++)
        {
            int v = order[i], j = i - 1;
            while (j >= 0 && search.Score[order[j]] < search.Score[v]) { order[j + 1] = order[j]; j--; }
            order[j + 1] = v;
        }
        float best = search.Score[order[0]];
        int pool = 1;
        while (pool < 3 && pool < n && search.Score[order[pool]] >= best - search.P.Margin) pool++;
        int total = 0; for (int i = 0; i < pool; i++) total += Weights[i];
        int roll = (int)(h % (uint)total), pick = 0;
        while (roll >= Weights[pick]) { roll -= Weights[pick]; pick++; }
        int chosen = order[pick];
        if (KeepRunning)
            for (int i = 0; i < pool; i++)
                if (search.CandOffset[order[i]] > 0) { chosen = order[i]; break; }

        var m = search.Cands[chosen];
        if (search.CandOffset[chosen] == 0) { Current = m; Clock = 0; }

        if (LogPlans && sinceLog >= 60)
        {
            sinceLog = 0;
            string top = "";
            for (int i = 0; i < Math.Min(3, n); i++) top += $" {search.Cands[order[i]]}{(search.CandOffset[order[i]] > 0 ? "*" : "")}={search.Score[order[i]]:0}";
            Console.WriteLine($"[TF.Bots] bot search P{index + 1}: {m} (pool {pool}) top3{top} nodes {search.Nodes} {watch.Elapsed.TotalMilliseconds * 1000:0}us worst {worstNodes} nodes {worstUs:0}us");
            worstUs = 0; worstNodes = 0;
        }
    }
}
