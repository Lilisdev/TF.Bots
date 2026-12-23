using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The one bot of Quest and Dark World (user, 22/12: "a bot (cannot be chosen) for coops only"). The Versus
/// search only knows archers; this one sees the monsters. Every few frames it plays each move (BotMacro) forward with
/// BotSim, then each of a few follow-ups, against the monsters carried on at their speed, their attacks and the arrows
/// in flight; it keeps the move whose best follow-up is worth most. Touching a monster counts as a death (some only
/// push, but their blow comes from there), landing on its head as a kill. A shot is taken only when its path meets a
/// monster and no teammate. Not modelled: what a monster decides next, Dark World's bosses, moving floors.</summary>
internal sealed class CoopBrain : TF.Bots.IBotBrain
{
    internal const string Id = "hyperfold.coop";
    const int Horizon = 36, Every = 3, ShotFrames = 60, Near = 9;
    const float Death = 10000f, Stomp = 2200f, Shot = 2600f;

    internal static bool Plays(Level level) => level.Session?.MatchSettings?.Mode is Modes.Quest or Modes.DarkWorld;

    struct Foe { public Entity Who; public Vector2 Pos, Speed; public float L, T, R, B, HL, HT, HR, HB; public bool Stompable, Attack; }

    static readonly BotMacro[] Next =
    {
        new(BotMacro.Kind.Idle), new(BotMacro.Kind.Walk, -1), new(BotMacro.Kind.Walk, 1), new(BotMacro.Kind.JumpHeld, -1),
        new(BotMacro.Kind.JumpHeld, 1), new(BotMacro.Kind.Dodge, -1), new(BotMacro.Kind.Dodge, 1),
    };

    readonly List<Foe> foes = new(); readonly List<List<Vector2>> flights = new(); readonly List<Vector2> allies = new(), shotPath = new();
    BotMacro current = new(BotMacro.Kind.Idle); int clock, sincePlan = Every; SimInput sent; float accum; bool started;
    Entity? shotAt; int shotWait, sinceLog, shots;

    public void Reset() { current = new BotMacro(BotMacro.Kind.Idle); clock = 0; sincePlan = Every; sent = default; accum = 0f; started = false; shotAt = null; shotWait = 0; }

    public TF.Bots.BotButtons Decide(in TF.Bots.BotView view)
    {
        accum += view.TimeMult > 0f ? view.TimeMult : 1f;
        if (!started || accum >= 0.999f)
        {
            accum = started ? 0f : accum; started = true;
            sent = view.Me.State == Player.PlayerStates.Frozen ? default : Frame(view.Level, view.Me);
        }
        return new TF.Bots.BotButtons
        {
            MoveX = sent.MoveX, MoveY = sent.MoveY, Aim = sent.Aim == Vector2.Zero ? Vector2.Zero : Vector2.Normalize(sent.Aim),
            Jump = sent.Jump, Shoot = sent.Shoot, Dodge = sent.DodgeCheck,
        };
    }

    // A shot needs its aim frame and its release, a dodge or a jump its press.
    static int Locked(BotMacro m) => m.What switch { BotMacro.Kind.Shoot or BotMacro.Kind.Hyper => 2, BotMacro.Kind.Idle or BotMacro.Kind.Walk => 0, _ => 1 };

    SimInput Frame(Level level, Player me)
    {
        if (shotWait > 0) shotWait--;
        if (clock >= Locked(current) && (sincePlan >= Every || clock >= current.Length)) { Plan(level, me); sincePlan = 0; }
        var i = current.Input(clock); clock++; sincePlan++; sinceLog++;
        return i;
    }

    // ------------------------------------------------------------ what is there
    static bool Deadly(Entity e) => e is EnemyAttack or AmaranthShot or BrambleSpore or Brambles or CataclysmBlade or CataclysmBullet
        or CyclopsShot or DreadTentacle or Icicle or Spikeball or Tornado;

    void Look(Level level, Player me)
    {
        foes.Clear(); flights.Clear(); allies.Clear();
        foreach (var e in level[GameTags.Enemy])
            if (e is Enemy m && m.Alive && m.Collidable && m.Collider is Collider c)
            {
                var h = m.TargetCollider ?? c;
                foes.Add(new Foe { Who = m, Pos = m.Position, Speed = m.Speed, L = c.Left, T = c.Top, R = c.Right, B = c.Bottom, HL = h.Left, HT = h.Top, HR = h.Right, HB = h.Bottom, Stompable = m.CanBounceOn });
            }
        foreach (var e in level[GameTags.PlayerCollider])
            if (Deadly(e) && e.Collidable && e.Collider is Collider c && ArrowPath.Distance(e.Position, me.Position) < 160f)
                foes.Add(new Foe { Who = e, Pos = e.Position, L = c.Left - 2f, T = c.Top - 2f, R = c.Right + 2f, B = c.Bottom + 2f, Attack = true });
        foreach (var e in level[GameTags.Arrow])
            if (e is Arrow a && a.Dangerous && ArrowPath.Flying(a) && a.CannotHit != me) flights.Add(ArrowPath.Predict(level, a, Horizon, 1f));
        foreach (var e in level[GameTags.Player]) if (e is Player p && p != me && !p.Dead) allies.Add(p.Position);
    }

    // ------------------------------------------------------------ one line played forward
    /// <summary>Plays <paramref name="m"/> from its frame <paramref name="from"/> over frames t0..t1; false when the archer dies.
    /// <paramref name="score"/> takes the stomps, the near misses and the death.</summary>
    bool Run(BotWorld w, ref SimArcher a, BotMacro m, int from, int t0, int t1, ref SimInput last, ref float score, ref ulong gone)
    {
        for (int t = t0; t < t1; t++)
        {
            var i = m.Input(from + t - t0);
            i.JumpPressed = i.Jump && !last.Jump; i.DodgePressed = i.DodgeCheck && !last.DodgeCheck; last = i;
            BotSim.Step(w, ref a, i, out _);
            if (a.Dodging) continue;
            if (w.InMiasma(a.Pos.X, t)) { score -= Death - 60f * t; return false; }
            float top = a.Ducking ? 2f : -6f;
            foreach (var path in flights)
                if (t < path.Count && BotSim.ArrowHits(a.Pos, path[t], a.Ducking)) { score -= Death - 60f * t; return false; }
            for (int f = 0; f < foes.Count; f++)
            {
                if (f < 64 && (gone >> f & 1) != 0) continue;
                var foe = foes[f];
                // Carried on at its speed for a third of a second: after that nobody knows.
                float dt = foe.Attack ? 0f : Math.Min(t + 1, 20);
                float dx = BotWorld.Delta(foe.Pos.X + foe.Speed.X * dt - a.Pos.X, BotWorld.Width), dy = BotWorld.Delta(foe.Pos.Y + foe.Speed.Y * dt - a.Pos.Y, BotWorld.Height);
                if (dx + foe.L > 4f + Near || dx + foe.R < -4f - Near || dy + foe.T > 8f + Near || dy + foe.B < top - Near) continue;
                bool touch = dx + foe.L < 4f && dx + foe.R > -4f && dy + foe.T < 8f && dy + foe.B > top;
                bool above = 8f - a.Speed.Y - (dy + foe.T) <= 6f;
                if (foe.Attack) { if (touch && t < 15) { score -= Death - 60f * t; return false; } continue; }
                if (touch && above && foe.Stompable) { score += Stomp - 25f * t; if (f < 64) gone |= 1ul << f; a.Speed.Y = -3.2f; a.OnGround = false; continue; }
                if (touch) { score -= Death - 60f * t; return false; }
                if (!above) score -= 60f * Math.Max(0f, 1f - t / 30f);   // within its blow
            }
        }
        return true;
    }

    // ------------------------------------------------------------ the shot
    /// <summary>What a shot along (dx, dy) is worth now: 0 when it meets no monster, or a teammate first.</summary>
    float ShotWorth(Level level, Player me, int dx, int dy, out Entity? target)
    {
        target = null;
        ArrowPath.PredictShot(level, me.PlayerIndex, me.Position + new Vector2(0f, -1f), (float)Math.Atan2(dy, dx), ShotFrames, 1f).ForEach(shotPath.Add);
        try
        {
            for (int k = 0; k < shotPath.Count; k++)
            {
                var p = shotPath[k];
                foreach (var ally in allies)
                    if (Math.Abs(BotWorld.Delta(ally.X - p.X, BotWorld.Width)) < 9f + 0.4f * Math.Min(k, 20) && Math.Abs(BotWorld.Delta(ally.Y + 1f - p.Y, BotWorld.Height)) < 12f + 0.4f * Math.Min(k, 20)) return 0f;
                foreach (var foe in foes)
                {
                    if (foe.Attack || (foe.Who == shotAt && shotWait > 0) || (foe.Who is Enemy { Flashing: true })) continue;
                    float dt = Math.Min(k + 2, 30);
                    float x = BotWorld.Delta(foe.Pos.X + foe.Speed.X * dt - p.X, BotWorld.Width), y = BotWorld.Delta(foe.Pos.Y + foe.Speed.Y * dt - p.Y, BotWorld.Height);
                    if (x + foe.HL < 1f && x + foe.HR > -1f && y + foe.HT < 1f && y + foe.HB > -1f) { target = foe.Who; return Shot - 28f * k; }
                }
            }
            return 0f;
        }
        finally { shotPath.Clear(); }
    }

    // ------------------------------------------------------------ where to go
    Vector2? Goal(Level level, Player me, out string why)
    {
        Vector2? best = null; float near = float.MaxValue; string kind = "";
        void Offer(Vector2 at, float handicap, string what) { float d = ArrowPath.Distance(me.Position, at) + handicap; if (d < near) { near = d; best = at; kind = what; } }
        foreach (var e in level[GameTags.TeamReviver]) if (e is TeamReviver { PlayerCanRevive: true, AutoRevive: false } r) Offer(r.Position + new Vector2(0f, -8f), -200f, "revive");
        foreach (var e in level[GameTags.Arrow])
            if (e is Arrow a && a.State is Arrow.ArrowStates.Stuck or Arrow.ArrowStates.LayingOnGround) Offer(e.Position, me.Arrows.Count == 0 ? -120f : me.Arrows.Count < 3 ? 20f : 120f, "arrow");
        foreach (var e in level[GameTags.TreasureChest]) if (e is TreasureChest { State: TreasureChest.States.Closed }) Offer(e.Position, 0f, "chest");
        foreach (var e in level[GameTags.PlayerCollectible]) if (e is Pickup && e.Collidable) Offer(e.Position, 0f, "pickup");
        if (me.Arrows.HasArrows || best == null) foreach (var f in foes) if (!f.Attack) Offer(f.Pos, 40f, "monster");
        why = kind; return best;
    }

    void Plan(Level level, Player me)
    {
        Look(level, me);
        var world = BotWorld.For(level); world.T = 0;
        var start = BotSearch.SnapshotFull(me);
        var goal = Goal(level, me, out string why);
        BotMacro? nav = null;
        if (goal is Vector2 g && me.OnGround && BotPaths.For(level).FirstStep(BotPaths.CellOf(me.Position), BotPaths.CellOf(g)) is BotPaths.Step s) nav = BotPaths.ToMacro(s, me.Position);
        bool canShoot = me.Arrows.HasArrows && me.State == Player.PlayerStates.Normal;
        float best = float.MinValue; var chosen = current; int at = clock; Entity? aimed = null;
        for (int c = -1; c < BotMacro.All.Length; c++)
        {
            // First the running move, kept when nothing is clearly better.
            var m = c < 0 ? current : BotMacro.All[c]; int from = c < 0 ? clock : 0;
            if (c < 0 && (m.What == BotMacro.Kind.Shoot || clock == 0 || clock >= m.Length)) continue;
            if (m.What is BotMacro.Kind.Dodge or BotMacro.Kind.Hyper && from == 0 && (me.State == Player.PlayerStates.Dodging || start.DodgeCooldown)) continue;
            float score = c < 0 ? 30f : 0f; Entity? target = null;
            if (m.What == BotMacro.Kind.Shoot)
            {
                float worth = canShoot ? ShotWorth(level, me, m.Dx, m.Dy, out target) : 0f;
                if (worth <= 0f) continue;
                score += worth;
            }
            else if (m.What is BotMacro.Kind.Dodge or BotMacro.Kind.Hyper) score -= 70f;
            if (nav is BotMacro n && n.What == m.What && n.Dx == m.Dx) score += 120f;
            var a = start; var last = sent; ulong gone = 0; int cut = Math.Min(Horizon, m.Length - from);
            if (Run(world, ref a, m, from, 0, cut, ref last, ref score, ref gone))
            {
                float follow = float.MinValue;
                foreach (var n2 in Next)
                {
                    if (n2.What == BotMacro.Kind.Dodge && (a.DodgeCooldown || a.Dodging)) continue;
                    var b = a; var l = last; ulong g2 = gone; float s2 = 0f;
                    if (Run(world, ref b, n2, 0, cut, Horizon, ref l, ref s2, ref g2) && goal is Vector2 to) s2 -= 0.5f * ArrowPath.Distance(b.Pos, to);
                    if (n2.What == BotMacro.Kind.Dodge) s2 -= 70f;
                    if (s2 > follow) follow = s2;
                }
                score += follow;
            }
            if (score > best) { best = score; chosen = m; at = from; aimed = target; }
        }
        if (at == 0) { current = chosen; clock = 0; }
        if (current.What == BotMacro.Kind.Shoot && at == 0) { shotAt = aimed; shotWait = 40; shots++; }
        if (sinceLog >= 60)
        {
            sinceLog = 0;
            Console.WriteLine($"[Hyperfold] co-op bot P{me.PlayerIndex + 1}: {current} = {best:0}, at {me.X:0},{me.Y:0} arrows {me.Arrows.Count}, monsters and blows {foes.Count}, goal {why} {goal?.X:0},{goal?.Y:0}, shots {shots}");
        }
    }
}
