using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Shared analysis, for any bot and any archer (user, 22/12: "savoir si on est en danger ou si
/// l'adversaire est en danger aussi"): what can kill this archer in the next <see cref="Look"/> frames,
/// from the arrows in flight, its enemies, the miasma and the moving blocks (foreseen <see cref="BotBoxes.Horizon"/> frames, then still).
/// It decides nothing. Special arrows fly by BotSpecials' rules, bombs blast (dodging does not save), brambles hurt.</summary>
internal struct BotDanger
{
    internal const int Look = 45, None = 999;
    /// <summary>Frames until an arrow already flying kills it if it lets go of the buttons (None: none does).</summary>
    public int ArrowIn;
    /// <summary>Of the nine reactions tried (stay, walk, jump, dodge), how many the flying arrows kill.</summary>
    public int Trapped;
    /// <summary>Frames until a shot the enemy could release now would hit it, buttons let go (None: no clear shot).</summary>
    public int ShotIn;
    /// <summary>Of the nine reactions, how many some shot of the enemy's now would kill.</summary>
    public int ShotCovers;
    /// <summary>Frames until the enemy, moving on as it does, lands on its head (None: it does not).</summary>
    public int StompIn;
    /// <summary>Frames until the miasma kills it if it lets go of the buttons (None: it does not).</summary>
    public int MiasmaIn;
    /// <summary>Frames until a moving block crushes it if it lets go of the buttons (None: none does). Not in <see cref="Risk"/>, fitted without blocks.</summary>
    public int CrushIn;
    /// <summary>It cannot dodge now.</summary>
    public bool NoDodge;
    /// <summary>All of it as one number: the chance (0..1) that this archer dies within 60 frames. Weights
    /// fitted on recorded human 1v1 matches (Bot.Arena tools/danger_score.py), checked on others.</summary>
    public float Risk;

    internal struct Arrow
    {
        public Vector2 Pos, Speed; public float Counter; public bool Spares;
        public ArrowKind Kind;
        /// <summary>A lit bomb's frames to its blast (-1: none); a laser's bounces; a drill that already drilled.</summary>
        public int Fuse, Bounces; public bool Drilled;
        /// <summary>It no longer flies (a lit bomb where it stuck).</summary>
        public bool Stuck;
    }

    /// <summary><see cref="Of"/> with every enemy: the soonest of each danger; the shots cover what the enemy that covers most does; the
    /// risk is that of the worst enemy, which is at most what all of them make (fitted with one enemy, never with more).</summary>
    internal static BotDanger OfAll(BotWorld w, in SimArcher archer, ReadOnlySpan<SimArcher> foes, ReadOnlySpan<ArrowKind> foeShots, ReadOnlySpan<Arrow> arrows, ReadOnlySpan<Vector2> brambles = default)
    {
        if (foes.Length == 0) return Of(w, archer, false, default, arrows, brambles);
        var d = Of(w, archer, true, foes[0], arrows, brambles, foeShots[0]);
        for (int k = 1; k < foes.Length; k++)
        {
            var o = Of(w, archer, true, foes[k], arrows, brambles, foeShots[k]);
            d.ShotIn = Math.Min(d.ShotIn, o.ShotIn); d.StompIn = Math.Min(d.StompIn, o.StompIn);
            d.ShotCovers = Math.Max(d.ShotCovers, o.ShotCovers); d.Risk = Math.Max(d.Risk, o.Risk);
        }
        return d;
    }

    /// <summary>A moving block the archer stands on takes it along; the box queries then answer for where the blocks will be.</summary>
    internal static void Ride(BotWorld w, ref SimArcher a, int t)
    {
        if (!w.HasMovers) return;
        if (t < BotBoxes.Horizon - 1 && w.RiddenBy(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f, t, out var carried) >= 0) a.Pos += carried;
        w.T = t + 1;
    }

    static readonly BotMacro[] Reactions =
    {
        new(BotMacro.Kind.Idle), new(BotMacro.Kind.Walk, -1), new(BotMacro.Kind.Walk, 1), new(BotMacro.Kind.JumpHeld, 0), new(BotMacro.Kind.JumpHeld, -1),
        new(BotMacro.Kind.JumpHeld, 1), new(BotMacro.Kind.Dodge, -1, 0), new(BotMacro.Kind.Dodge, 1, 0), new(BotMacro.Kind.Dodge, 0, -1),
    };
    internal const int ReactionCount = 9;

    /// <summary><paramref name="arrows"/>: those in flight and lit bombs (Spares: this one cannot hit this
    /// archer; its blast still can). <paramref name="brambles"/>: the centres of the grown bramble tiles. <paramref
    /// name="foeShot"/>: the kind the enemy shoots next.</summary>
    internal static BotDanger Of(BotWorld w, in SimArcher archer, bool hasFoe, in SimArcher foe, ReadOnlySpan<Arrow> arrows, ReadOnlySpan<Vector2> brambles = default, ArrowKind foeShot = ArrowKind.Normal)
    {
        var d = new BotDanger { ArrowIn = None, ShotIn = None, StompIn = None, MiasmaIn = None, CrushIn = None, NoDodge = archer.DodgeCooldown };
        int keep = w.T;
        // This archer under each reaction, played only as far as something can reach it.
        Span<Vector2> pos = stackalloc Vector2[ReactionCount * Look]; Span<bool> dodging = stackalloc bool[ReactionCount * Look], ducking = stackalloc bool[ReactionCount * Look];
        Span<float> vy = stackalloc float[Look]; Span<SimArcher> at = stackalloc SimArcher[ReactionCount]; Span<int> done = stackalloc int[ReactionCount];
        var me = new Futures(w, archer, pos, dodging, ducking, vy, at, done);
        for (int t = 0; t < Look && w.HasMiasma; t++) { me.Play(0, t); if (!dodging[t] && w.InMiasma(pos[t].X, t)) { d.MiasmaIn = t + 1; break; } }
        for (int t = 0; t < BotBoxes.Horizon - 1 && w.HasMovers; t++)
        {
            me.Play(0, t); var p = pos[t];
            if (w.MoverBox(p.X - 3f, p.Y - 5f, p.X + 3f, p.Y + 7f, t + 1)) { d.CrushIn = t + 1; break; }
        }
        Span<bool> dead = stackalloc bool[ReactionCount];
        foreach (var arrow in arrows)
            Fly(w, arrow, ref me, dead, ref d.ArrowIn);
        foreach (var patch in brambles)
            for (int r = 0; r < ReactionCount; r++)
                for (int t = 0; t < Look && !(dead[r] && r > 0); t++)
                {
                    if (!me.Near(r, t, patch, 8f, 12f)) continue;
                    var body = pos[r * Look + t];
                    // One bramble tile (8 x 8) against the body (8 x 14, or 8 x 6 ducking).
                    float by = BotWorld.Delta(patch.Y - body.Y, BotWorld.Height);
                    if (dodging[r * Look + t] || Math.Abs(BotWorld.Delta(body.X - patch.X, BotWorld.Width)) >= 8f || by >= 12f || by <= (ducking[r * Look + t] ? -2f : -10f)) continue;
                    dead[r] = true; if (r == 0) d.ArrowIn = Math.Min(d.ArrowIn, t + 1);
                    break;
                }
        foreach (bool x in dead) if (x) d.Trapped++;
        if (!hasFoe) { w.T = keep; d.Risk = RiskOf(d, archer, false, foe); return d; }
        if (foe.Arrows > 0 && !foe.Dodging && !foe.Ledge)
        {
            dead.Clear();
            foreach (var (dx, dy) in BotMacro.Eight)
            {
                var dir = Vector2.Normalize(new Vector2(dx, dy)); bool bomb = foeShot is ArrowKind.Bomb or ArrowKind.SuperBomb;
                Fly(w, new Arrow { Pos = foe.Pos, Speed = BotSpecials.ShotSpeed(foeShot, dir), Counter = 25f, Kind = foeShot, Fuse = bomb ? BotBlast.BombFuse : -1 }, ref me, dead, ref d.ShotIn);
            }
            foreach (bool x in dead) if (x) d.ShotCovers++;
        }
        var f = foe; f.Walls = true;
        for (int t = 0; t < Look && d.StompIn == None; t++)
        {
            me.Play(0, t); Ride(w, ref f, t);
            BotSim.Step(w, ref f, new SimInput { MoveX = Math.Abs(f.Speed.X) > 0.5f ? Math.Sign(f.Speed.X) : 0 }, out _);
            if (!dodging[t] && !f.Dodging && BotSim.Stomps(f.Pos, f.Speed.Y, pos[t], vy[t])) d.StompIn = t + 1;
        }
        w.T = keep;
        d.Risk = RiskOf(d, archer, true, foe);
        return d;
    }

    /// <summary>The archer under the nine reactions, each played frame by frame only when asked: most arrows
    /// never come near most of them.</summary>
    ref struct Futures
    {
        readonly BotWorld w; public readonly Span<Vector2> Pos; public readonly Span<bool> Dodging, Ducking; readonly Span<float> vy; readonly Span<SimArcher> at; readonly Span<int> done;

        public Futures(BotWorld w, in SimArcher archer, Span<Vector2> pos, Span<bool> dodging, Span<bool> ducking, Span<float> vy, Span<SimArcher> at, Span<int> done)
        {
            this.w = w; Pos = pos; Dodging = dodging; Ducking = ducking; this.vy = vy; this.at = at; this.done = done;
            at.Fill(archer); for (int r = 0; r < ReactionCount; r++) at[r].Walls = true;
            done.Clear();
        }

        /// <summary>Plays reaction <paramref name="r"/> up to frame <paramref name="t"/>.</summary>
        public void Play(int r, int t) { while (done[r] <= t) Next(r); }

        void Next(int r)
        {
            int t = done[r]++, k = r * Look + t; ref var a = ref at[r];
            var i = Reactions[r].Input(t); var last = t > 0 ? Reactions[r].Input(t - 1) : default;
            i.JumpPressed = i.Jump && !last.Jump; i.DodgePressed = i.DodgeCheck && !last.DodgeCheck;
            Ride(w, ref a, t);
            BotSim.Step(w, ref a, i, out _);
            Pos[k] = a.Pos; Dodging[k] = a.Dodging; Ducking[k] = a.Ducking;
            if (r == 0) vy[t] = a.Speed.Y;
        }

        /// <summary>Whether <paramref name="p"/> can be within (<paramref name="rx"/>, <paramref name="ry"/>) of
        /// reaction <paramref name="r"/> at frame <paramref name="t"/>: plays it on only while its top speed could
        /// bring it there. True: that frame has been played.</summary>
        public bool Near(int r, int t, Vector2 p, float rx, float ry)
        {
            while (done[r] <= t)
            {
                // A block may take it further than its own speed: no short cut.
                if (w.HasMovers) { Next(r); continue; }
                // Sideways 2 px a frame (a wall jump), up or down 3.5, or its speed if thrown faster; a dodge adds
                // 7.7 px a frame at most, 52 in all as it slows by 0.85; 10 px: a ledge grab's snap.
                ref var a = ref at[r]; int n = t + 1 - done[r];
                float dash = a.Dodging || done[r] == 0 ? Math.Min(8f * n, 52f) : 0f;
                if (Math.Abs(BotWorld.Delta(p.X - a.Pos.X, BotWorld.Width)) > rx + 10f + dash + n * Math.Max(2f, Math.Abs(a.Speed.X))
                    || Math.Abs(BotWorld.Delta(p.Y - a.Pos.Y, BotWorld.Height)) > ry + 10f + dash + n * Math.Max(3.5f, Math.Abs(a.Speed.Y))) return false;
                Next(r);
            }
            return true;
        }
    }

    /// <summary>The shooter's eight shots (<see cref="BotMacro.Eight"/>'s order) released now at one archer:
    /// frames until each hits it if it lets go of the buttons (None: it does not), and how many of the nine
    /// reactions each one kills. An archer that cannot shoot now still gets the answer: it is about the lines.</summary>
    internal static void Shots(BotWorld w, in SimArcher shooter, ArrowKind kind, in SimArcher target, Span<int> hitIn, Span<int> covers)
    {
        Span<Vector2> pos = stackalloc Vector2[ReactionCount * Look]; Span<bool> dodging = stackalloc bool[ReactionCount * Look], ducking = stackalloc bool[ReactionCount * Look];
        Span<float> vy = stackalloc float[Look]; Span<SimArcher> at = stackalloc SimArcher[ReactionCount]; Span<int> done = stackalloc int[ReactionCount];
        var me = new Futures(w, target, pos, dodging, ducking, vy, at, done);
        Span<bool> dead = stackalloc bool[ReactionCount]; bool bomb = kind is ArrowKind.Bomb or ArrowKind.SuperBomb; int keep = w.T;
        for (int k = 0; k < BotMacro.Eight.Length; k++)
        {
            var dir = Vector2.Normalize(new Vector2(BotMacro.Eight[k].dx, BotMacro.Eight[k].dy)); int idle = None; dead.Clear();
            Fly(w, new Arrow { Pos = shooter.Pos, Speed = BotSpecials.ShotSpeed(kind, dir), Counter = 25f, Kind = kind, Fuse = bomb ? BotBlast.BombFuse : -1 }, ref me, dead, ref idle);
            hitIn[k] = idle; covers[k] = 0; foreach (bool x in dead) if (x) covers[k]++;
        }
        w.T = keep;
    }

    static float RiskOf(in BotDanger d, in SimArcher me, bool hasFoe, in SimArcher foe)
    {
        static float Soon(int v) => v == None ? 0f : 1f - (v - 1f) / Look;
        float trapped = d.Trapped / (float)ReactionCount;
        float z = -3.837f + 2.27f * trapped + 1.46f * Soon(d.ArrowIn) + 0.99f * d.ShotCovers / ReactionCount - 0.21f * Soon(d.ShotIn) + 1.61f * Soon(d.StompIn) + 3.37f * Soon(d.MiasmaIn);
        if (d.NoDodge) z += 0.47f * trapped - 0.05f;
        if (me.Arrows == 0) z += 0.57f;
        if (me.Dodging) z += 0.48f;
        if (hasFoe)
        {
            float dx = BotWorld.Delta(foe.Pos.X - me.Pos.X, BotWorld.Width), dy = BotWorld.Delta(foe.Pos.Y - me.Pos.Y, BotWorld.Height), gap = MathF.Sqrt(dx * dx + dy * dy);
            float near = MathF.Exp(-gap / 40f), mid = MathF.Exp(-gap / 100f);
            z += 0.83f * near + 0.63f * mid;
            if (d.NoDodge) z += 0.12f * near;
            if (foe.Arrows > 0) z += 0.84f * mid + 0.92f * near - 0.54f;
            if (dy < -8f) z += 1.26f * near;
            if (foe.Aiming) z += 0.60f + 0.29f * mid;
        }
        return 1f / (1f + MathF.Exp(-z));
    }

    static void Fly(BotWorld w, in Arrow arrow, ref Futures me, Span<bool> dead, ref int idle)
    {
        var p = arrow.Pos; var s = arrow.Speed; float c = arrow.Counter; int bounces = arrow.Bounces, drill = arrow.Drilled ? 2 : 0, turn = 0, bramble = -1;
        bool flying = !arrow.Stuck, seeks = arrow.Kind is ArrowKind.Bolt or ArrowKind.Feather;
        for (int t = 0; t < Look; t++)
        {
            if (flying)
            {
                if (seeks) me.Play(0, t);
                w.T = t;
                // A seeking arrow is flown toward the archer where the first reaction leaves it.
                flying = BotSpecials.Fly(w, arrow.Kind, ref p, ref s, ref c, ref bounces, ref drill, t + 1, seeks ? me.Pos.Slice(t, 1) : default, ref turn);
                if (!flying && arrow.Kind == ArrowKind.Bramble) bramble = t + BotSpecials.BrambleDelay;
            }
            bool blast = arrow.Fuse >= 0 && t == arrow.Fuse, super = arrow.Kind == ArrowKind.SuperBomb;
            if (!flying && bramble < 0 && arrow.Fuse < 0) return;
            if (!blast && bramble < 0 && arrow.Spares) continue;
            if (blast) w.T = t;
            var centre = blast ? BotBlast.Centre(w, p, s, BotBlast.GameBackPx) : default;
            for (int r = 0; r < ReactionCount; r++)
            {
                // Already counted; the first one still tells how soon.
                if (dead[r] && (r > 0 || t + 1 >= idle)) continue;
                if (blast) me.Play(r, t); else if (!me.Near(r, t, p, bramble >= 0 ? BotSpecials.BrambleRadius + 1f : 5.1f, bramble >= 0 ? BotSpecials.BrambleRadius + 1f : 9.1f)) continue;
                if (blast) w.T = t;
                int k = r * Look + t; bool hit = blast && BotBlast.Kills(w, centre, me.Pos[k], super, me.Ducking[k]);
                if (!hit && !me.Dodging[k])
                    hit = flying && !arrow.Spares && BotSim.ArrowHits(me.Pos[k], p, me.Ducking[k])
                        || bramble >= 0 && t >= bramble && Math.Abs(BotWorld.Delta(me.Pos[k].X - p.X, BotWorld.Width)) + Math.Abs(BotWorld.Delta(me.Pos[k].Y - p.Y, BotWorld.Height)) <= BotSpecials.BrambleRadius;
                if (!hit) continue;
                dead[r] = true;
                if (r == 0 && t + 1 < idle) idle = t + 1;
            }
            if (blast) return;
        }
    }
}
