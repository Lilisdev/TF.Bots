using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;

namespace TF.Bots.Core;

/// <summary>A device whose plans take a number of updates. Waiting for one that is not over is the fault this feature removes: it throws.</summary>
internal sealed class SlowDevice(Action run, Func<int> updates) : IBotWork
{
    internal int Now, Asked;
    int ready;
    public void Start() { if (!Done) throw new InvalidOperationException("two plans at once"); Asked++; run(); ready = Now + updates(); }
    public bool Done => Now >= ready;
    public double Wait() => Done ? 0 : throw new InvalidOperationException("the game waited");
}

/// <summary>An archer moved by the forward model on a floor with two ledges, an enemy that walks, no arrow in flight.</summary>
internal sealed class Scene
{
    internal readonly BotWorld World;
    internal readonly BotBrain Brain = new() { LogPlans = false, ReplanEvery = 1, KeepRunning = true };
    internal SlowDevice? Device;
    internal SimArcher Me, Foe;
    internal readonly List<SimInput> Buttons = new();
    readonly SimInput[] ring;
    internal bool PrevJump, PrevDodge;
    internal int Frame;

    internal Scene(int lead, int ping, Func<int>? updates, int meX = 60, int foeX = 230)
    {
        var solid = new bool[32 * 24]; var thru = new bool[32 * 24];
        for (int x = 0; x < 32; x++) solid[22 * 32 + x] = solid[23 * 32 + x] = true;
        for (int x = 8; x < 14; x++) solid[17 * 32 + x] = solid[17 * 32 + 31 - x] = true;
        World = new BotWorld(solid, thru);
        Me = new SimArcher { Pos = new(meX, 212), Arrows = 3, Facing = 1, OnGround = true }; Foe = new SimArcher { Pos = new(foeX, 212), Arrows = 3, Facing = -1, OnGround = true };
        Brain.Lead = lead; Brain.Search.PlansFromNow = true; ring = new SimInput[ping];
        if (updates != null) Brain.Worker = run => Device = new SlowDevice(run, updates);
    }

    internal uint Seed => (uint)(Frame * 7919 + (int)Me.Pos.X * 31 + (int)Me.Pos.Y);
    internal void Load() { Brain.Search.Begin(World, Me); Brain.Search.AddFoe(Foe); }
    internal bool Ask()
    {
        if (!Brain.Look(ring.Length, 0)) return false;
        Load(); Brain.Ask(null, Seed, 0); return true;
    }

    /// <summary>The brain that is waited for, as it plays today.</summary>
    internal SimInput Waited()
    {
        if (Brain.PlanDue(0))
        {
            Load(); Brain.Search.InputDelay = ring.Length;
            Brain.Search.SetPending(Enumerable.Range(0, ring.Length).Select(k => ring[(Frame + k) % ring.Length]).ToArray());
            Brain.Plan(PrevJump, PrevDodge, null, Seed, 0);
        }
        return Brain.Advance();
    }

    internal void Move(SimInput b)
    {
        Buttons.Add(b);
        if (ring.Length > 0) (ring[Frame % ring.Length], b) = (b, ring[Frame % ring.Length]);
        b.JumpPressed = b.Jump && !PrevJump; b.DodgePressed = b.DodgeCheck && !PrevDodge; PrevJump = b.Jump; PrevDodge = b.DodgeCheck;
        World.T = 0;
        BotSim.Step(World, ref Me, b, out _);
        BotSim.Step(World, ref Foe, new SimInput { MoveX = Frame / 50 % 2 == 0 ? -1 : 1 }, out _);
        Frame++; if (Device != null) Device.Now++;
    }

    internal void Play(int frames) { for (int f = 0; f < frames; f++) { Ask(); Move(Brain.Take()); } }
}

static class Program
{
    static int checks, failures;
    static void Check(bool ok, string what) { checks++; if (!ok) failures++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }
    static void Section(Action run, string name) { try { run(); } catch (Exception e) { Check(false, $"{name}: {e.GetType().Name} {e.Message}"); } }
    static bool Same(in SimInput a, in SimInput b) => a.MoveX == b.MoveX && a.MoveY == b.MoveY && a.Aim == b.Aim && a.Jump == b.Jump && a.DodgeCheck == b.DodgeCheck && a.Shoot == b.Shoot;

    static int Main()
    {
        Section(Setting, "setting"); Section(AsBefore, "as before"); Section(Predicted, "predicted state"); Section(NeverWaits, "never waits");
        Section(Counts, "counts"); Section(Neutral, "neutral"); Section(LateStartsWhole, "late start"); Section(Voided, "voided"); Section(Failure, "failure"); Section(RealThread, "real thread"); Section(Networks, "networks"); Section(Spacing, "replan words"); Section(Nodes, "nodes a second"); Section(Budget, "bot cpu");
        Console.WriteLine($"{checks - failures}/{checks} checks passed");
        return failures == 0 ? 0 : 1;
    }

    static void Spacing()
    {
        Check(BotBrain.ReplanIn([""], "duel.a") == 1 && BotBrain.ReplanIn(["botsync", "replan"], "duel.a") == 1, "a plan every frame by default");
        Check(BotBrain.ReplanIn(["replan2"], "duel.a") == 2 && BotBrain.ReplanIn(["botsync", "replan4"], "duel.b") == 4, "replan2 and replan4 are every bot's");
        Check(BotBrain.ReplanIn(["replan4:duel.a"], "duel.a") == 4 && BotBrain.ReplanIn(["replan4:duel.a"], "duel.b") == 1, "replan4:ID is one kind's alone");
        Check(BotBrain.ReplanIn(["replan4", "replan2:duel.a"], "duel.a") == 2 && BotBrain.ReplanIn(["replan4", "replan2:duel.a"], "duel.b") == 4, "a kind's own word wins over the one for all");
        // A still scene: the script ends or the frames are up.
        foreach (int every in new[] { 1, 2, 4 })
        {
            var s = new Scene(-1, 0, null); s.Brain.ReplanEvery = every; int plans = 0, last = 0, widest = 0;
            for (int f = 0; f < 200; f++)
            {
                if (s.Brain.PlanDue(0)) { s.Load(); s.Brain.Plan(s.PrevJump, s.PrevDodge, null, s.Seed, 0); plans++; widest = Math.Max(widest, f - last); last = f; }
                s.Move(s.Brain.Advance());
            }
            Check(widest <= Math.Max(every, BotMacro.HyperCancel + 2) && (every == 1 ? plans > 150 : plans < 200 / every + 40), $"a plan every {every}: {plans} plans in 200 frames, {widest} frames apart at most");
        }
    }

    // BOT CPU (1/1): plans of 20 ms with 6 ms a frame allowed: one plan every 4 frames, also when plans are made ahead.
    static void Budget()
    {
        foreach (int lead in new[] { 0, 2 })
        {
            var s = new Scene(lead, 0, () => 1); s.Brain.BudgetMs = 6; s.Brain.TestPlanMs = 20; s.Play(300);
            long early = s.Brain.PlansPlayed; s.Play(300); long plans = s.Brain.PlansPlayed - early;
            Check(s.Brain.ReplanEvery == 4 && plans <= 300 / 4 + 30, $"lead {lead}, plans of 20 ms, 6 ms allowed: a plan every {s.Brain.ReplanEvery} frames ({plans} plans in 300 frames)");
            var free = new Scene(lead, 0, () => 1); free.Brain.TestPlanMs = 20; free.Play(600);
            Check(free.Brain.ReplanEvery == 1, $"lead {lead}, no limit (FULL): a plan every frame still ({free.Brain.ReplanEvery})");
        }
        var cheap = new Scene(2, 0, () => 1); cheap.Brain.BudgetMs = 6; cheap.Brain.TestPlanMs = 2; cheap.Play(600);
        Check(cheap.Brain.ReplanEvery == 1, $"plans of 2 ms under a 6 ms limit: a plan every frame ({cheap.Brain.ReplanEvery})");
    }

    // BOT CPU, nodes a second (1/1): what our bots spend is never cut at 300K; less is spent as the bot plans, never more than given.
    static void Nodes()
    {
        foreach (int lead in new[] { -1, 0, 2 })
        {
            var free = new Scene(lead, 0, lead < 0 ? null : () => 1); var given = new Scene(lead, 0, lead < 0 ? null : () => 1); given.Brain.NodesPerSecond = BotBrain.DefaultNodesPerSecond;
            int same = 0;
            for (int f = 0; f < 600; f++)
            {
                var x = lead < 0 ? free.Waited() : Next(free); var y = lead < 0 ? given.Waited() : Next(given);
                if (Same(x, y)) same++; free.Move(x); given.Move(y);
            }
            Check(same == 600, $"lead {lead}: 300K nodes a second cut nothing of a bot of 5000 nodes a plan ({same}/600 frames alike)");
        }
        var less = new Scene(0, 0, () => 1); less.Brain.NodesPerSecond = 30_000; long spent = 0; int plans = 0;
        for (int f = 0; f < 600; f++) { long n0 = less.Brain.PlansPlayed; less.Move(Next(less)); if (less.Brain.PlansPlayed > n0) { plans++; spent += less.Brain.Search.Nodes; } }
        Check(spent <= 30_000 * 10 + 15_000 + 5000 && plans > 20, $"30K nodes a second: {spent} nodes in 10 s over {plans} plans, never more than given");
    }

    static SimInput Next(Scene s) { s.Ask(); return s.Brain.Take(); }

    static void Setting()
    {
        Check(new BotBrain().Lead < 0 && BotBrain.LeadOf("") < 0 && BotBrain.LeadOf("botcheck,botsync,chestrace") < 0, "off by default");
        Check(BotBrain.LeadOf("botahead") == BotBrain.DefaultLead && BotBrain.LeadOf("botslow,botahead3,x") == 3 && BotBrain.LeadOf("botahead0") == 0, "botahead sets it, a digit gives the lead");
        string[] one = { "botahead3:duel.a", "x" }, both = { "botahead", "botahead4:duel.a" };
        Check(BotBrain.LeadIn(one, "duel.a") == 3 && BotBrain.LeadIn(one, "duel.b") < 0 && BotBrain.LeadIn(both, "duel.a") == 4 && BotBrain.LeadIn(both, "duel.b") == BotBrain.DefaultLead, "botahead for one kind alone");
    }

    // A plan over at once and no frame promised: the brain that is waited for, button for button.
    static void AsBefore()
    {
        foreach (int ping in new[] { 0, 2, 5 })
        {
            var a = new Scene(-1, ping, null); var b = new Scene(0, ping, () => 0); int same = 0, active = 0;
            for (int f = 0; f < 400; f++)
            {
                var x = a.Waited(); b.Ask(); var y = b.Brain.Take();
                if (Same(x, y)) same++; if (!Same(x, default)) active++;
                a.Move(x); b.Move(y);
            }
            Check(same == 400 && active > 100 && a.Me.Pos == b.Me.Pos, $"no lead, no delay, ping {ping}: as the brain that is waited for ({same}/400 frames alike, {active} with a button)");
        }
    }

    // What the search supposes of the frames before its plan is what happens.
    static void Predicted()
    {
        foreach (var (lead, ping) in new[] { (1, 0), (2, 0), (3, 2), (4, 5) })
        {
            var s = new Scene(lead, ping, () => lead); int first = lead + ping, wrong = 0, compared = 0, moved = 0;
            var expected = new Queue<(int frame, Vector2 at)>();
            for (int f = 0; f < 500; f++)
            {
                if (s.Ask()) for (int t = 0; t < first; t++) expected.Enqueue((s.Frame + t, s.Brain.Search.RunOf(0).Pos[t]));
                var from = s.Me.Pos; int at = s.Frame; s.Move(s.Brain.Take()); if (s.Me.Pos != from) moved++;
                for (int n = expected.Count; n > 0; n--) { var e = expected.Dequeue(); if (e.frame > at) { expected.Enqueue(e); continue; } compared++; if (e.at != s.Me.Pos) wrong++; }
            }
            Check(wrong == 0 && compared > 200 && moved > 100, $"lead {lead}, ping {ping}: the archer is where the plan supposed ({wrong} wrong of {compared}, moving in {moved} frames)");
            Check(s.Brain.PlansLate == 0 && s.Brain.FramesHeld == 0 && s.Brain.PlansPlayed > 50, $"lead {lead}, ping {ping}: plans of {lead} updates are never late ({s.Brain.PlansPlayed} plans)");
        }
    }

    static void NeverWaits()
    {
        var r = new Random(5); long late = 0, plans = 0;
        foreach (int lead in new[] { 0, 1, 2, 5 }) { var s = new Scene(lead, 1, () => r.Next(12)); s.Play(600); late += s.Brain.PlansLate; plans += s.Brain.PlansPlayed; }
        Check(plans > 200 && late > 50, $"plans of 0 to 11 updates: the game never waited, never two at once ({plans} plans, {late} late)");
    }

    static void Counts()
    {
        // Lead 2: asked at update 0, played from frame 2 when over by then. Of 5 updates: frames 2, 3 and 4 go without it.
        var s = new Scene(2, 0, () => 5); s.Play(6);
        Check(s.Brain.PlansPlayed == 1 && s.Brain.PlansLate == 1 && s.Brain.FramesHeld == 3, $"a plan 3 frames late: 1 late, 3 frames held (got {s.Brain.PlansPlayed}, {s.Brain.PlansLate}, {s.Brain.FramesHeld})");
        s = new Scene(2, 0, () => 2); s.Play(60);
        Check(s.Brain.PlansLate == 0 && s.Brain.FramesHeld == 0 && s.Brain.PlansPlayed > 10, "a plan just in time is not late");
    }

    static void Neutral()
    {
        var s = new Scene(0, 0, () => 0); int took = 0;
        while (s.Brain.Current.What != BotMacro.Kind.Walk && took++ < 400) s.Play(1);
        Check(s.Brain.Current.What == BotMacro.Kind.Walk, "a walk is running");
        int left = s.Brain.Current.Length + BotBrain.HoldMax - s.Brain.Clock;
        s.Device!.Now = -1000;   // the next plan never ends
        long neutral = s.Brain.FramesNeutral; bool held = true, none = true;
        for (int f = 0; f < left; f++) held &= s.Brain.Take().MoveX != 0;
        for (int f = 0; f < 5; f++) none &= Same(s.Brain.Take(), default);
        Check(held && none && s.Brain.FramesNeutral == neutral + 5, $"no plan: the walk is held {BotBrain.HoldMax} frames after its script, then no button (held {held}, none {none}, counted {s.Brain.FramesNeutral - neutral})");
    }

    // A dodge or a shot is one press: a plan that comes late still makes it.
    static void LateStartsWhole()
    {
        int late = 0, whole = 0, onTime = 0;
        for (int start = 0; start < 40; start++)
        {
            var s = new Scene(1, 0, () => 6, 40 + start * 5, 60 + start * 6); long before = 0;
            for (int f = 0; f < 200; f++)
            {
                long was = s.Brain.PlansLate; int clock = s.Brain.Clock; s.Ask(); var b = s.Brain.Take();
                bool press = s.Brain.Current.What is BotMacro.Kind.Dodge or BotMacro.Kind.Shoot;
                // The clock went back: another move than the running one was picked.
                if (s.Brain.PlansLate > was && press && s.Brain.Clock <= clock) { late++; if (b.DodgeCheck || b.Shoot) whole++; }
                s.Move(b); before = s.Brain.PlansLate;
            }
            if (before == 0) onTime++;
        }
        Check(late >= 5 && whole == late && onTime == 0, $"a late dodge or shot starts at its press ({whole} of {late})");
    }

    static void Voided()
    {
        var s = new Scene(2, 0, () => 4); s.Play(1);
        s.Brain.Interrupt(); int asked = s.Device!.Asked;
        for (int f = 0; f < 3; f++) { Check(!s.Device.Done && !s.Brain.Look(0, 0), $"a voided plan still being made: the search is left alone ({f})"); s.Move(s.Brain.Take()); }
        for (int f = 0; f < 3; f++) s.Move(s.Brain.Take());
        Check(s.Device.Done && s.Brain.PlansPlayed == 0 && s.Buttons.Skip(1).All(b => Same(b, default)), "a voided plan is never played");
        s.Play(20);
        Check(s.Device.Asked > asked && s.Brain.PlansPlayed > 0, "and the next one is asked for once it is over");
    }

    static void Failure()
    {
        var s = new Scene(1, 0, null); bool fails = true;
        s.Brain.Worker = run => new BotWork(() => { if (fails) throw new InvalidOperationException("made up"); run(); });
        s.Ask(); SpinWait.SpinUntil(() => !s.Brain.Busy, 5000);
        string said = ""; try { s.Brain.Take(); } catch (InvalidOperationException e) { said = e.InnerException?.Message ?? ""; }
        Check(said == "made up", "a plan's failure is told");
        fails = false; s.Brain.Interrupt(); s.Ask(); SpinWait.SpinUntil(() => !s.Brain.Busy, 5000); s.Brain.Take();
        Check(s.Brain.PlansPlayed == 1, "and the next plan is played");
    }

    // The mod's own thread, its plan stuck until told: the game's side goes on.
    static void RealThread()
    {
        var s = new Scene(2, 0, null); using var stuck = new ManualResetEventSlim(false); int madeBy = 0;
        s.Brain.Worker = run => new BotWork(() => { madeBy = Environment.CurrentManagedThreadId; stuck.Wait(); run(); });
        var game = Task.Run(() => { s.Play(40); return Environment.CurrentManagedThreadId; });
        bool on = game.Wait(10000);
        Check(on && s.Brain.FramesHeld == 38 && s.Brain.PlansPlayed == 0, $"40 frames played while a plan is stuck ({(on ? s.Brain.FramesHeld : -1)} held)");
        stuck.Set();
        if (!on) return;
        SpinWait.SpinUntil(() => !s.Brain.Busy, 10000); s.Brain.Take();
        Check(s.Brain.PlansPlayed == 1 && s.Brain.PlansLate == 1 && madeBy != game.Result && madeBy != Environment.CurrentManagedThreadId, "then it is played, made on another thread");
    }

    // The networks' decisions (BotPrepared): 4 frames each, on a device that takes a number of updates.
    static void Networks()
    {
        (List<int> Played, BotPrepared P, SlowDevice D) Run(int frames, Func<int> updates, bool ahead = true, int forgetAt = -1)
        {
            SlowDevice? d = null; int thought = 0; var played = new List<int>();
            var p = new BotPrepared(() => thought++, 4) { Waits = false }; p.Worker = run => d = new SlowDevice(run, updates);
            for (int f = 0; f < frames; f++)
            {
                if (f == forgetAt) p.Forget();
                if (p.Due) p.Ask();
                played.Add(p.Take());
                if (d != null) d.Now++;
                if (ahead && p.Due) p.Ask();
            }
            Check(thought == d!.Asked, "every decision asked for is made once");
            return (played, p, d);
        }
        static string Text(IEnumerable<int> l) => string.Join(" ", l);
        var fast = Run(12, () => 0);
        Check(Text(fast.Played) == "0 1 2 3 0 1 2 3 0 1 2 3" && fast.P.Late == 0 && fast.P.Frames == 12, $"a fast device plays each decision's 4 frames, none late ({Text(fast.Played)})");
        var three = Run(15, () => 3);
        Check(Text(three.Played) == "-1 -1 -1 0 1 2 3 4 5 6 0 1 2 3 4", $"a late decision leaves the last one going on, and is played from its first frame ({Text(three.Played)})");
        Check(three.P.Late == 7 && three.P.Frames == 15, $"its late frames are counted ({three.P.Late})");
        var never = Run(20, new Queue<int>(new[] { 0, 1000 }).Dequeue);
        Check(Text(never.Played) == "0 1 2 3 4 5 6 7 8 9 -1 -1 -1 -1 -1 -1 -1 -1 -1 -1" && never.P.Late == 16, $"held {BotPrepared.HoldMax} frames, then no button ({Text(never.Played)})");
        var round = Run(12, new Queue<int>(new[] { 0, 3, 0, 0, 0 }).Dequeue, true, 5);
        Check(Text(round.Played) == "0 1 2 3 4 -1 -1 0 1 2 3 0", $"a new round plays nothing asked for before it, and does not wait for it ({Text(round.Played)})");

        using var stuck = new ManualResetEventSlim(false); int madeBy = 0;
        var real = new BotPrepared(() => { madeBy = Environment.CurrentManagedThreadId; stuck.Wait(); }, 4) { Waits = false };
        real.Ask(); var game = Task.Run(() => { for (int f = 0; f < 40; f++) real.Take(); });
        bool on = game.Wait(10000); stuck.Set();
        Check(on && real.Late == 40, "40 frames go by while a network is stuck on its thread");
        SpinWait.SpinUntil(() => !real.Busy, 10000);
        Check(real.Take() == 0 && madeBy != Environment.CurrentManagedThreadId && real.FreshMs > 0, "then its decision is played, made on another thread");
        var bad = new BotPrepared(() => throw new InvalidOperationException("made up"), 4) { Waits = false }; bad.Ask(); SpinWait.SpinUntil(() => !bad.Busy, 10000);
        string said = ""; try { bad.Take(); } catch (InvalidOperationException e) { said = e.InnerException?.Message ?? ""; }
        Check(said == "made up" && bad.Due, "a failure is told, and the next decision may be asked for");
    }
}
