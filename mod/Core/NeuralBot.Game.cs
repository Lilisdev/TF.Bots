using System;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>A policy network from a .tfbot file as a registered
/// <see cref="TF.Bots.IBotBrain"/>: BotInput calls it once per game update in a match
/// and applies the bot ping and the online feed as for every bot kind. It fills a
/// <see cref="NeuralScene"/> from the level (as Bot.Arena's Arena.FillScene from its arena) and
/// asks <see cref="NeuralBrain"/> for a decision every <see cref="NeuralBrain.Repeat"/> frames of
/// 60 Hz game time, the buttons held in between. Reads only the level and its own outputs.</summary>
internal sealed class NeuralBot : TF.Bots.IBotBrain
{
    internal const string Id = "hyperfold.neural";
    /// <summary>Bot.Arena's duel rounds (40 s): the observation's round time runs over these frames.</summary>
    const int RoundFrames = 60 * 40;

    readonly NeuralBrain brain;

    /// <summary>Hyperfold's neural bot (the embedded policy).</summary>
    public NeuralBot() : this(NeuralNet.Shipped) { }

    /// <summary>A neural bot playing <paramref name="net"/> (BotRegistry.RegisterNeural: a .tfbot's policy).</summary>
    public NeuralBot(NeuralNet net, int reactionMs = 0) { brain = new NeuralBrain(net); lag = BotEyes.Frames(reactionMs); }
    int lag; readonly BotSight sight = new();
    /// <summary>Set by the seat that plays it.</summary>
    internal int ReactionMs { set => lag = BotEyes.Frames(value); }
    readonly NeuralScene scene = new();
    // The 60 Hz frames played since the archer appeared, the fraction of the next one (at TF.EX's 240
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
        brain.Reset();
        frame = 0; frameAccum = 0f; started = false; sentCount = 0; current = default;
    }

    public TF.Bots.BotButtons Decide(in TF.Bots.BotView view)
    {
        float tm = view.TimeMult > 0f ? view.TimeMult : 1f;
        frameAccum += tm;
        if (!started || frameAccum >= 0.999f)
        {
            if (started) frameAccum = 0f;
            started = true;
            int t = frame % brain.Repeat;
            current = t == 0 ? brain.Decide(Fill(view, tm)) : brain.Held(t);
            brain.Played(current);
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

    NeuralScene Fill(in TF.Bots.BotView view, float tm)
    {
        var level = view.Level; var me = view.Me;
        scene.Clear();
        scene.World = BotWorld.For(level);
        scene.Paths = BotPaths.For(level);
        scene.Me = Snapshot(me);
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
            if (!flying && arrow.State != Arrow.ArrowStates.Stuck && arrow.State != Arrow.ArrowStates.LayingOnGround) continue;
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
        // What the bot sees (docs/bot.md, "Real levels, passive players, survival puzzles, latency"): offline the level as it is now, its buttons
        // reaching the archer after the bot ping (BotInput.Late); online the netplay's state of this
        // frame — the other players' archers as predicted from their last inputs until those arrive
        // (a rollback then corrects them: late, sometimes several frames at once) — and its buttons
        // after the match's input delay. Either delay in 60 Hz frames: the last `ping` frames'
        // buttons still reach the archer, oldest first.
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

    /// <summary>HYPERFOLD_NEURAL_DUMP=N (1: 200): the first N decisions' observation, logits and
    /// buttons to the console (re-probing the bot against Bot.Arena's observation).</summary>
    static readonly int DumpCount = int.TryParse(Environment.GetEnvironmentVariable("HYPERFOLD_NEURAL_DUMP"), out int n) && n > 0 ? (n == 1 ? 200 : n) : 0;
    static int dumped;

    void Dump(in TF.Bots.BotView view)
    {
        dumped++;
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var sb = new System.Text.StringBuilder();
        sb.Append($"[Hyperfold] neural dump {dumped} P{view.Index + 1} frame {frame} tm {view.TimeMult.ToString("0.###", inv)} at {view.Me.X.ToString("0.##", inv)},{view.Me.Y.ToString("0.##", inv)}");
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
