using System;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>A policy network from a .tfbot file as a registered
/// <see cref="TF.Bots.IBotBrain"/>: BotInput calls it once per game update in a match
/// and applies the bot ping as for every bot kind. It fills a
/// <see cref="NeuralScene"/> from the level (as Bot.Arena's Arena.FillScene from its arena) and
/// asks <see cref="NeuralBrain"/> for a decision every <see cref="NeuralBrain.Repeat"/> frames of
/// 60 Hz game time, the buttons held in between. Reads only the level and its own outputs.</summary>
internal sealed class NeuralBot : TF.Bots.IBotBrain, IPreparesAhead
{
    internal const string Id = "hyperfold.neural";
    /// <summary>Bot.Arena's duel rounds (40 s): the observation's round time runs over these frames.</summary>
    const int RoundFrames = 60 * 40;

    readonly NeuralBrain brain;

    /// <summary>TF.Bots' neural bot (the embedded policy).</summary>
    public NeuralBot() : this(NeuralNet.Shipped) { }

    /// <summary>A neural bot playing <paramref name="net"/> (BotRegistry.RegisterNeural: a .tfbot's policy).</summary>
    public NeuralBot(NeuralNet net, int reactionMs = 0) { brain = new NeuralBrain(net); lag = BotEyes.Frames(reactionMs); Prepared = new BotPrepared(() => brain.Decide(scene), brain.Repeat); }
    int lag; readonly BotSight sight = new();
    /// <summary>Set by the seat that plays it.</summary>
    internal int ReactionMs { set => lag = BotEyes.Frames(value); }
    readonly NeuralScene scene = new();
    /// <summary>The network and its guard run on another thread, on the scene alone: from <see cref="BotPrepared.Ask"/> until the decision is
    /// over, neither the brain nor the scene is touched here.</summary>
    public BotPrepared Prepared { get; }
    readonly int[] playing = new int[NeuralBrain.Heads];
    // The level's own are read again meanwhile.
    BotWorld? world; BotPaths? paths;
    // Played while a decision was late, for the network's memory of its buttons.
    readonly System.Collections.Generic.List<SimInput> unsaid = new();
    bool forget;
    readonly BotHazards dangers = new();
    // The 60 Hz frames played since the archer appeared, the fraction of the next one (at 240
    // updates a second, TimeMult 0.25; locally 60/s, TimeMult 1), and the buttons of the frame running.
    int frame;
    float frameAccum;
    SimInput current;
    bool started;
    // The buttons of the last frames (60 Hz), newest at sentAt - 1: the ones the bot ping still
    // holds reach the archer later (NeuralScene.Pending), the one before them was played last.
    readonly SimInput[] sent = new SimInput[64];
    int sentCount;

    public void Reset()
    {
        Prepared.Forget(); unsaid.Clear(); forget = true;
        frame = 0; frameAccum = 0f; started = false; sentCount = 0; current = default;
    }

    public TF.Bots.BotButtons Decide(in TF.Bots.BotView view)
    {
        float tm = view.TimeMult > 0f ? view.TimeMult : 1f;
        frameAccum += tm;
        // The game's step is never exactly 1: a little short of a frame is one (BotInput.FrameSlack), or the decision came an update late.
        if (!started || frameAccum >= 1f - BotInput.FrameSlack)
        {
            if (started) frameAccum = 0f;
            started = true;
            Ask(view, tm);
            int t = Prepared.Take();
            if (t == 0) Array.Copy(brain.Last, playing, playing.Length);
            current = t < 0 ? default : NeuralBrain.Input(playing, t);
            if (check) Record(view, tm, t);
            unsaid.Add(current);
            Remember();
            if (t == 0 && dumped < DumpCount) Dump(view);
            sent[sentCount % sent.Length] = current; sentCount++;
            frame++;
        }
        return new TF.Bots.BotButtons
        {
            MoveX = current.MoveX, MoveY = current.MoveY, Aim = current.Aim == Vector2.Zero ? Vector2.Zero : Vector2.Normalize(current.Aim),
            Jump = current.Jump, Shoot = current.Shoot, Dodge = current.DodgeCheck,
        };
    }

    public void Ahead(Level level, Player me, int seat)
    {
        float tm = Engine.TimeMult > 0f ? Engine.TimeMult : 1f;
        // Before its first frame, or the next update plays no whole one: nothing to prepare.
        if (!started || frameAccum + tm < 1f - BotInput.FrameSlack) return;
        Ask(new TF.Bots.BotView(level, me, seat, tm), tm);
    }

    void Ask(in TF.Bots.BotView view, float tm)
    {
        if (!Prepared.Due) return;
        Remember();
        if (check && brain.Trace == null) brain.Trace = "";
        Fill(view, tm);
        Prepared.Ask();
    }

    /// <summary>What was played goes to the network's memory, once it is not in use.</summary>
    void Remember()
    {
        if (Prepared.Busy) return;
        if (forget) { forget = false; brain.Reset(); }
        foreach (var b in unsaid) brain.Played(b);
        unsaid.Clear();
    }

    /// <summary>The frames before each death in the console (with TFBOTS_BOT_CHECK=1; TFBOTS_BOT_TRACE=0: not, a game being measured).</summary>
    static readonly bool check = Environment.GetEnvironmentVariable("TFBOTS_BOT_CHECK") == "1" && Environment.GetEnvironmentVariable("TFBOTS_BOT_TRACE") != "0";
    internal static readonly System.Collections.Generic.List<string>[] Rings = { new(), new(), new(), new(), new(), new(), new(), new() };
    SimArcher expected; bool expects;
    void Record(in TF.Bots.BotView view, float tm, int t)
    {
        var me = view.Me; var a = flat ? Snapshot(me) : BotSearch.SnapshotFull(me); var ring = Rings[view.Index];
        if (ring.Count > 40) ring.RemoveAt(0);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var h = new BotHazards(); h.Read(view.Level, BotWorld.For(view.Level), null);
        var near = new System.Text.StringBuilder();
        for (int m = 0; m < h.Boxes.Count; m++)
        {
            float cx = (h.Boxes.Left(m, 0) + h.Boxes.Right(m, 0)) / 2, cy = (h.Boxes.Top(m, 0) + h.Boxes.Bottom(m, 0)) / 2;
            if (Math.Abs(cx - a.Pos.X) < 40 && Math.Abs(cy - a.Pos.Y) < 40) near.Append(string.Create(inv, $" {h.KindOf(m)}:{cx:0.0},{cy:0.0}>{(h.Boxes.Left(m, 1) + h.Boxes.Right(m, 1)) / 2:0.0},{(h.Boxes.Top(m, 1) + h.Boxes.Bottom(m, 1)) / 2:0.0}"));
        }
        ring.Add(string.Create(inv, $"f {frame} t {t} tm {tm:0.000} at {a.Pos.X:0.00},{a.Pos.Y:0.00} v {a.Speed.X:0.00},{a.Speed.Y:0.00} {me.State} g{(a.OnGround ? 1 : 0)} cd{(a.DodgeCooldown ? 1 : 0)} miss {(expects ? a.Pos.X - expected.Pos.X : 0):0.0},{(expects ? a.Pos.Y - expected.Pos.Y : 0):0.0} in {current.MoveX},{current.MoveY},{(current.Jump ? 'j' : '-')}{(current.DodgeCheck ? 'd' : '-')}{(current.Shoot ? 's' : '-')} pend {scene.Pending.Count} {(t == 0 ? brain.Trace : "")} |{near}"));
        var w = BotWorld.For(view.Level); w.T = 0; var i = current; var last = sentCount > 0 ? sent[(sentCount - 1) % sent.Length] : default;
        i.JumpPressed = i.Jump && !last.Jump; i.DodgePressed = i.DodgeCheck && !last.DodgeCheck;
        expected = a; BotSim.Step(w, ref expected, i, out _); expects = true;
    }

    /// <summary>Trials only (TFBOTS_PREVIEW=guardflat): the guard without the archer's walls, as before.</summary>
    static readonly bool flat = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("guardflat");

    NeuralScene Fill(in TF.Bots.BotView view, float tm)
    {
        var level = view.Level; var me = view.Me;
        scene.Clear();
        scene.World = world = BotWorld.For(level).CopyInto(world);
        scene.Paths = paths = BotPaths.For(level).CopyInto(paths);
        scene.Me = Snapshot(me);
        // The level's dangers, seen at once as the blocks are (docs/decor.md).
        dangers.Read(level, scene.World, null, true);
        scene.Hazards = dangers; scene.Seat = me.PlayerIndex; if (!flat) scene.Body = BotSearch.SnapshotFull(me);
        scene.RoundTime = Math.Min(1f, frame / (float)RoundFrames);
        Span<int> foeIndex = stackalloc int[NeuralScene.MaxFoes];
        if (lag > 0) { FillSeen(level, me, foeIndex); return Pending(tm); }
        foreach (var e in level[GameTags.Player])
        {
            if (e is not Player p || p == me || p.Dead || !me.IsEnemy(p) || scene.FoeCount >= NeuralScene.MaxFoes) continue;
            foeIndex[scene.FoeCount] = p.PlayerIndex;
            scene.AddFoe(Snapshot(p));
        }
        foreach (var e in level[GameTags.Arrow])
        {
            if (e is not Arrow arrow) continue;
            bool flying = ArrowPath.Flying(arrow);
            if (!flying && !BotLootGame.Lies(arrow)) continue;
            var a = new NeuralArrow
            {
                Pos = arrow.Position, Speed = arrow.Speed, Counter = ArrowPath.ShootingCounter(arrow), Flying = flying,
                Mine = arrow.PlayerIndex == me.PlayerIndex,
                HurtsMe = arrow.Dangerous && arrow.CannotHit != me,
            };
            if (arrow.Dangerous)
                for (int f = 0; f < scene.FoeCount; f++)
                    if (arrow.CannotHit is not Player owner || owner.PlayerIndex != foeIndex[f]) a.HurtsFoes |= 1u << f;
            scene.Arrows.Add(a);
        }
        return Pending(tm);
    }

    /// <summary>The others and the arrows as a bot with a reaction time knows them (BotSight).</summary>
    void FillSeen(Level level, Player me, Span<int> foeIndex)
    {
        sight.Look(level, me, lag);
        foreach (var o in sight.Others)
        {
            if (!me.IsEnemy(o.Who) || scene.FoeCount >= NeuralScene.MaxFoes) continue;
            foeIndex[scene.FoeCount] = o.Index; scene.AddFoe(o.A);
        }
        foreach (var x in sight.Arrows)
        {
            bool flying = x.E.Flying && x.E.Drill != 1;
            if (!flying && !x.Pickup) continue;
            var a = new NeuralArrow { Pos = x.E.Pos, Speed = x.E.Speed, Counter = x.E.Counter, Flying = flying, Mine = x.E.Owner == me.PlayerIndex, HurtsMe = x.Dangerous && x.CannotHit != me.PlayerIndex };
            if (x.Dangerous) for (int f = 0; f < scene.FoeCount; f++) if (x.CannotHit != foeIndex[f]) a.HurtsFoes |= 1u << f;
            scene.Arrows.Add(a);
        }
    }

    NeuralScene Pending(float tm)
    {
        // The level as it is now; the buttons reach the archer after the bot ping (BotInput.Late), in 60 Hz frames:
        // the last `ping` frames' buttons still reach it, oldest first.
        int ping = (int)Math.Round((BotHost.InMatch() ? BotHost.InputDelay() : BotHost.Delay()) * tm);
        // Before the archer's first frames: no buttons (Bot.Arena's empty ping ring).
        ping = Math.Min(ping, sent.Length - 1);
        for (int k = ping; k >= 1; k--) scene.Pending.Add(sentCount >= k ? sent[(sentCount - k) % sent.Length] : default);
        if (sentCount > ping)
        {
            var played = sent[(sentCount - ping - 1) % sent.Length];
            scene.PrevJump = played.Jump; scene.PrevDodge = played.DodgeCheck;
        }
        return scene;
    }

    /// <summary>TFBOTS_NEURAL_DUMP=N (1: 200): the first N decisions' observation, logits and
    /// buttons to the console (re-probing the bot against Bot.Arena's observation).</summary>
    static readonly int DumpCount = int.TryParse(Environment.GetEnvironmentVariable("TFBOTS_NEURAL_DUMP"), out int n) && n > 0 ? (n == 1 ? 200 : n) : 0;
    static int dumped;

    void Dump(in TF.Bots.BotView view)
    {
        dumped++;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        sb.Append($"[TF.Bots] neural dump {dumped} P{view.Index + 1} frame {frame} tm {view.TimeMult.ToString("0.###", inv)} at {view.Me.X.ToString("0.##", inv)},{view.Me.Y.ToString("0.##", inv)}");
        sb.Append($" buttons move {current.MoveX},{current.MoveY} jump {current.Jump} shoot {current.Shoot} dodge {current.DodgeCheck} logits");
        foreach (float v in brain.LastLogits) sb.Append(' ').Append(v.ToString("0.###", inv));
        sb.Append(" obs");
        foreach (float v in brain.LastObservation) sb.Append(' ').Append(v.ToString("0.####", inv));
        Console.WriteLine(sb.ToString());
    }

    static SimArcher Snapshot(Player p)
    {
        var a = BotSearch.Snapshot(p);
        a.Ducking = p.State == Player.PlayerStates.Ducking;
        return a;
    }
}
