using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>Echo: a network that imitates a player, learned from recorded matches (which buttons, in which situation).
/// Inputs: <see cref="ValueFeatures"/> layout 2 now (the archer first, against its nearest enemy), then the six buttons
/// held just before (move x, move y, jump, shoot, dodge, 0). Outputs: move x (3), move y (3), jump (2), shoot (2),
/// dodge (2), aim (9: none, then every 45 degrees from the right, clockwise). One decision every <see cref="Repeat"/>
/// frames at 60/s, drawn with the chances the network gives, as the player does not always do the same thing.
/// It reads the level and writes nothing to it; its draws are its own.</summary>
internal sealed class EchoBot : TF.Bots.IBotBrain
{
    internal const int Held = 6, Inputs = ValueFeatures.Size2 + Held, Outputs = 21, Repeat = 2;
    static readonly int[] Heads = { 3, 3, 2, 2, 2, 9 };

    readonly NeuralNet net;
    readonly float[][] act;
    readonly BotSight sight = new();
    /// <summary>What NeuralGuard asks: the archer and the level's dangers, seen at once as the blocks are.</summary>
    readonly NeuralScene scene = new();
    readonly BotHazards dangers = new();
    readonly List<ValueArrow> arrows = new();
    readonly List<ValueHazard> bombs = new(), brambles = new();
    /// <summary>One run of draws for the seat, never started again: a round's begins where the last one's ended. Started anew at each
    /// round's frame 0 it gave the same draws every round, the few that shoot mostly while the archers were still frozen (25/12).</summary>
    Random? draw;
    int lag, frame;
    EchoHands hands;
    /// <summary>This update presses the dodge button anew, though held.</summary>
    internal bool DodgeAgain { get; private set; }
    float accum;
    bool started;
    TF.Bots.BotButtons current;

    public EchoBot(NeuralNet net, int reactionMs = 0)
    {
        if (!Fits(net)) throw new ArgumentException($"an Echo network has {Inputs} inputs and {Outputs} outputs");
        this.net = net; act = net.NewActivations(); lag = BotEyes.Frames(reactionMs);
    }

    internal static bool Fits(NeuralNet net) => net.Inputs == Inputs && net.Outputs == Outputs && net.Repeat == Repeat && !net.OutputSigmoid;

    /// <summary>Set by the seat that plays it.</summary>
    internal int ReactionMs { set => lag = BotEyes.Frames(value); }

    public void Reset() { frame = 0; accum = 0f; started = false; current = default; hands = default; DodgeAgain = false; aimedWith = -1; }

    public TF.Bots.BotButtons Decide(in TF.Bots.BotView view)
    {
        DodgeAgain = false;
        accum += view.TimeMult > 0f ? view.TimeMult : 1f;
        if (started && accum < 1f - BotInput.FrameSlack) return current;
        draw ??= new Random(view.Index * 7919 + (int)view.Level.FrameCounter);
        accum = 0f; started = true;
        if (frame++ % Repeat == 0 && Look(view.Level, view.Me))
        {
            var b = Pick(net.Forward(act));
            b.Dodge = hands.Dodge(b.Dodge, Repeat, out bool again); DodgeAgain = again;
            b.Shoot = hands.Shoot(b.Shoot, current.Shoot, view.Me.Aiming);
            current = b;
            if (Dumps && dumped++ % 15 == 0) Dump(view);
        }
        if (Dumps) Follow(view);
        return current;
    }

    /// <summary>The network's inputs from the level; false without an enemy (the buttons stay).</summary>
    bool Look(Level level, Player me)
    {
        arrows.Clear(); bombs.Clear(); brambles.Clear();
        var world = BotWorld.For(level);
        var mine = Archer(me);
        dangers.Read(level, world, null);
        scene.Clear(); scene.World = world; scene.Me = mine; scene.Hazards = dangers; scene.Seat = me.PlayerIndex;
        scene.PrevJump = current.Jump; scene.PrevDodge = current.Dodge;
        SimArcher foe = default; ArrowKind foeNext = ArrowKind.Normal; Player? who = null; float near = float.MaxValue;
        Vector2 at = default, foeAt = default; float best = float.MaxValue, foeBest = float.MaxValue;
        void Lying(ArrowKind kind, Vector2 p, int fuse)
        {
            if (kind is ArrowKind.Bolt or ArrowKind.Laser or ArrowKind.Bramble || fuse >= 0) return;
            float d = ArrowPath.Distance(mine.Pos, p), f = ArrowPath.Distance(foe.Pos, p);
            if (d < best) { best = d; at = p; }
            if (f < foeBest) { foeBest = f; foeAt = p; }
        }
        void Flying(ArrowKind kind, Vector2 p, Vector2 speed, int fuse, int cannotHit) =>
            arrows.Add(new ValueArrow { Pos = p, Vel = speed, HurtsMe = cannotHit != me.PlayerIndex, HurtsFoe = cannotHit != who!.PlayerIndex, Kind = kind, Fuse = fuse });

        if (lag > 0)
        {
            sight.Look(level, me, lag);
            foreach (var o in sight.Others)
                if (me.IsEnemy(o.Who) && ArrowPath.Distance(mine.Pos, o.A.Pos) is var d && d < near) { near = d; who = o.Who; foe = o.A; foeNext = o.Shot; }
            if (who == null) return false;
            foreach (var a in sight.Arrows)
            {
                if (a.E.Fuse >= 0) bombs.Add(new ValueHazard { Pos = a.E.Pos, Frames = a.E.Fuse });
                if (a.E.Flying && a.E.Drill != 1) Flying(a.E.Kind, a.E.Pos, a.E.Speed, a.E.Fuse, a.CannotHit);
                else if (a.Pickup) Lying(a.E.Kind, a.E.Pos, a.E.Fuse);
            }
            foreach (var p in sight.Brambles) brambles.Add(new ValueHazard { Pos = p.At, Frames = Math.Max(0, p.From) });
        }
        else
        {
            foreach (var e in level[GameTags.Player])
                if (e is Player p && p != me && !p.Dead && me.IsEnemy(p) && ArrowPath.Distance(mine.Pos, p.Position) is var d && d < near) { near = d; who = p; }
            if (who == null) return false;
            foe = Archer(who); foeNext = BotSearch.NextShotKind(who);
            foreach (var e in level[GameTags.Arrow])
            {
                if (e is not Arrow a) continue;
                var kind = BotSearch.KindOf(a); int fuse = BotSearch.FuseLeft(a);
                if (fuse >= 0) bombs.Add(new ValueHazard { Pos = a.Position, Frames = fuse });
                if (ArrowPath.Flying(a)) Flying(kind, a.Position, a.Speed, fuse, a.CannotHit is Player p ? p.PlayerIndex : -1);
                else if (a.State is Arrow.ArrowStates.Stuck or Arrow.ArrowStates.LayingOnGround) Lying(kind, a.Position, fuse);
            }
            foreach (var layer in level.Layers.Values)
                foreach (var piece in layer.GetList<Brambles>())
                    if (BotSearch.BramblePatch(piece) is { } p) brambles.Add(new ValueHazard { Pos = p.At, Frames = Math.Max(0, p.From) });
        }

        var x = act[0].AsSpan();
        const int A = ValueFeatures.ArcherSize2, F = ValueFeatures.Size2;
        ValueFeatures.Archer(x[..A], world, mine, 0, best < float.MaxValue, at, true, BotSearch.NextShotKind(me));
        ValueFeatures.Archer(x.Slice(A, A), world, foe, 0, foeBest < float.MaxValue, foeAt, true, foeNext);
        ValueFeatures.Pair(x[(2 * A)..F], world, mine, foe, arrows.ToArray(), bombs.ToArray(), brambles.ToArray(), true);
        for (int i = 0; i < F; i++) x[i] = Math.Clamp(x[i], -8f, 8f);   // as in training
        x[F] = current.MoveX; x[F + 1] = current.MoveY; x[F + 2] = current.Jump ? 1f : 0f; x[F + 3] = current.Shoot ? 1f : 0f; x[F + 4] = current.Dodge ? 1f : 0f; x[F + 5] = 0f;
        return true;
    }

    // Tests only (TFBOTS_PREVIEW=echodump): twice a second, what it saw and chose, to compare with the training's own reading.
    static readonly bool Dumps = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("echodump");
    int dumped, aimedWith = -1;

    /// <summary>What became of each aim: an arrow less is a shot, else what the archer was doing.</summary>
    void Follow(in TF.Bots.BotView view)
    {
        int n = view.Me.Arrows.Count;
        if (view.Me.Aiming) { if (aimedWith < 0) aimedWith = n; return; }
        if (aimedWith < 0) return;
        Console.WriteLine($"[TF.Bots] echo aim P{view.Index + 1} ended: {(n < aimedWith ? "shot" : view.Me.State.ToString())}");
        aimedWith = -1;
    }

    void Dump(in TF.Bots.BotView view)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Console.WriteLine($"[TF.Bots] echo sees P{view.Index + 1} level frame {view.Level.FrameCounter.ToString("0.##", inv)}: "
            + string.Join(" ", Array.ConvertAll(act[0], v => v.ToString("0.####", inv)))
            + $" chose {current.MoveX} {current.MoveY} {(current.Jump ? 1 : 0)} {(current.Shoot ? 1 : 0)} {(current.Dodge ? 1 : 0)}");
    }

    static SimArcher Archer(Player p)
    {
        var a = BotSearch.Snapshot(p);
        a.Ducking = p.State == Player.PlayerStates.Ducking;
        return a;
    }

    TF.Bots.BotButtons Pick(float[] z)
    {
        Span<int> c = stackalloc int[Heads.Length];
        for (int h = 0, o = 0; h < Heads.Length; o += Heads[h++]) c[h] = Draw(z.AsSpan(o, Heads[h]), draw!.NextDouble());
        var aim = Vector2.Zero;   // drawn above, whatever the guard says: its draws stay the same
        if (c[5] > 0) { double turn = (c[5] - 1) * Math.PI / 4; aim = new Vector2((float)Math.Cos(turn), (float)Math.Sin(turn)); }
        if (NeuralGuard.Apply(scene, c, z, 0, Repeat, aim, EchoHands.DodgeHold, hands.DodgeLeft) && c[4] == 1) aim = new Vector2(c[0] - 1, c[1] - 1);
        return new TF.Bots.BotButtons { MoveX = c[0] - 1, MoveY = c[1] - 1, Jump = c[2] == 1, Shoot = c[3] == 1, Dodge = c[4] == 1, Aim = aim };
    }

    /// <summary>One choice with the softmax's chances, <paramref name="u"/> in [0, 1).</summary>
    internal static int Draw(ReadOnlySpan<float> z, double u)
    {
        float max = float.MinValue;
        foreach (float v in z) max = Math.Max(max, v);
        double sum = 0;
        foreach (float v in z) sum += Math.Exp(v - max);
        u *= sum;
        for (int i = 0; i < z.Length - 1; i++) if ((u -= Math.Exp(z[i] - max)) < 0) return i;
        return z.Length - 1;
    }
}
