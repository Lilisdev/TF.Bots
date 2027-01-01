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
internal sealed class EchoBot : TF.Bots.IBotBrain, IPreparesAhead
{
    internal const int Repeat = EchoMind.Repeat;

    readonly EchoMind mind;
    readonly BotSight sight = new();
    /// <summary>What NeuralGuard asks: the archer and the level's dangers, seen at once as the blocks are.</summary>
    readonly NeuralScene scene = new();
    readonly BotHazards dangers = new();
    int late;
    /// <summary>The network and its guard run on another thread: from <see cref="BotPrepared.Ask"/> until the decision is over, neither the
    /// mind nor the scene is touched here.</summary>
    public BotPrepared Prepared { get; }
    SimInput decided; bool again, aiming, forget;
    // The level's own is read again meanwhile.
    BotWorld? own;
    /// <summary>This update presses the dodge button anew, though held.</summary>
    internal bool DodgeAgain { get; private set; }
    float accum;
    bool started;
    TF.Bots.BotButtons current;

    public EchoBot(NeuralNet net, int reactionMs = 0, IReadOnlyDictionary<string, float>? habits = null)
    {
        mind = new EchoMind(net, EchoHabits.From(habits)); late = reactionMs;
        Prepared = new BotPrepared(() => decided = mind.Decide(scene, aiming, out again), Repeat);
    }

    internal static bool Fits(NeuralNet net) => EchoMind.Fits(net);

    /// <summary>Set by the seat that plays it.</summary>
    internal int ReactionMs { set => late = value; }

    public void Reset() { Prepared.Forget(); forget = true; accum = 0f; started = false; current = default; DodgeAgain = false; aimedWith = -1; }

    public TF.Bots.BotButtons Decide(in TF.Bots.BotView view)
    {
        DodgeAgain = false;
        if (!BotFrames.Over(ref accum, view.TimeMult > 0f ? view.TimeMult : 1f) && started) return current;   // the rest counts (critique 1/1)
        started = true;
        Ask(view.Level, view.Me, view.Index);
        int t = Prepared.Take();
        if (t < 0) current = default;
        if (t == 0)
        {
            var i = decided; DodgeAgain = again;
            current = new TF.Bots.BotButtons { MoveX = i.MoveX, MoveY = i.MoveY, Jump = i.Jump, Shoot = i.Shoot, Dodge = i.DodgeCheck, Aim = i.Aim };
            if (Dumps && dumped++ % 15 == 0) Dump(view);
        }
        if (Dumps) Follow(view);
        return current;
    }

    public void Ahead(Level level, Player me, int seat)
    {
        // Before its first frame, or the next update plays no whole one: nothing to prepare.
        if (started && accum + (Engine.TimeMult > 0f ? Engine.TimeMult : 1f) >= 1f - BotInput.FrameSlack) Ask(level, me, seat);
    }

    void Ask(Level level, Player me, int seat)
    {
        if (!Prepared.Due) return;
        if (forget) { forget = false; mind.Reset(); }
        mind.Begin(seat * 7919 + (int)level.FrameCounter);
        if (!Look(level, me)) { Prepared.GoOn(); return; }
        aiming = me.Aiming;
        Prepared.Ask();
    }

    /// <summary>The network's inputs from the level; false without an enemy (the buttons stay).</summary>
    bool Look(Level level, Player me)
    {
        var (arrows, bombs, brambles) = (mind.Arrows, mind.Bombs, mind.Brambles);
        var (arrowsAt, habits) = (mind.Habits.Arrows, mind.Habits.Any);
        arrows.Clear(); bombs.Clear(); brambles.Clear(); arrowsAt.Clear();
        var world = own = BotWorld.For(level).CopyInto(own);
        var mine = Archer(me);
        dangers.Read(level, world, null, true);
        scene.Clear(); scene.World = world; scene.Me = mine; scene.Hazards = dangers; scene.Seat = me.PlayerIndex; scene.Body = BotSearch.SnapshotFull(me);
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

        if (late > 0)
        {
            sight.Look(level, me, late, BotEyes.Guess);
            foreach (var o in sight.Others)
                if (me.IsEnemy(o.Who) && ArrowPath.Distance(mine.Pos, o.A.Pos) is var d && d < near) { near = d; who = o.Who; foe = o.A; foeNext = o.Shot; }
            if (who == null) return false;
            foreach (var a in sight.Arrows)
            {
                if (a.E.Fuse >= 0) bombs.Add(new ValueHazard { Pos = a.E.Pos, Frames = a.E.Fuse });
                if (a.E.Flying && a.E.Drill != 1) {
                    Flying(a.E.Kind, a.E.Pos, a.E.Speed, a.E.Fuse, a.CannotHit);
                    if (habits && a.Dangerous && a.CannotHit != me.PlayerIndex) arrowsAt.Add(a.E);
                }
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
                if (ArrowPath.Flying(a))
                {
                    Flying(kind, a.Position, a.Speed, fuse, a.CannotHit is Player p ? p.PlayerIndex : -1);
                    if (habits && a.Dangerous && a.CannotHit != me && a is not ToyArrow) arrowsAt.Add(BotSight.Read(level, a).E);
                }
                else if (a.State is Arrow.ArrowStates.Stuck or Arrow.ArrowStates.LayingOnGround && BotLootGame.Lies(a)) Lying(kind, a.Position, fuse);
            }
            foreach (var layer in level.Layers.Values)
                foreach (var piece in layer.GetList<Brambles>())
                    if (BotSearch.BramblePatch(piece) is { } p) brambles.Add(new ValueHazard { Pos = p.At, Frames = Math.Max(0, p.From) });
        }

        if (habits) scene.AddFoe(foe);
        mind.See(world, mine, BotSearch.NextShotKind(me), best < float.MaxValue ? at : null, foe, foeNext, foeBest < float.MaxValue ? foeAt : null);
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
            + string.Join(" ", Array.ConvertAll(mind.Seen, v => v.ToString("0.####", inv)))
            + $" chose {current.MoveX} {current.MoveY} {(current.Jump ? 1 : 0)} {(current.Shoot ? 1 : 0)} {(current.Dodge ? 1 : 0)}");
    }

    static SimArcher Archer(Player p)
    {
        var a = BotSearch.Snapshot(p);
        a.Ducking = p.State == Player.PlayerStates.Ducking;
        return a;
    }
}
