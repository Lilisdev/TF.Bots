using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Shared analysis, for any bot and any archer (user, 22/12: "savoir si on est en danger ou si
/// l'adversaire est en danger aussi"): what can kill this archer in the next <see cref="Look"/> frames,
/// from the arrows in flight, one enemy and the miasma. It decides nothing. Tiles only (no moving
/// blocks). Special arrows fly by BotSpecials' rules, bombs blast (dodging does not save), brambles hurt.</summary>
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
        var d = new BotDanger { ArrowIn = None, ShotIn = None, StompIn = None, MiasmaIn = None, NoDodge = archer.DodgeCooldown };
        // This archer under each reaction.
        Span<Vector2> pos = stackalloc Vector2[ReactionCount * Look]; Span<bool> dodging = stackalloc bool[ReactionCount * Look], ducking = stackalloc bool[ReactionCount * Look];
        Span<float> vy = stackalloc float[Look];
        for (int r = 0; r < ReactionCount; r++)
        {
            var a = archer; a.Walls = true; bool pj = false, pd = false;
            for (int t = 0; t < Look; t++)
            {
                var i = Reactions[r].Input(t);
                i.JumpPressed = i.Jump && !pj; i.DodgePressed = i.DodgeCheck && !pd; pj = i.Jump; pd = i.DodgeCheck;
                BotSim.Step(w, ref a, i, out _);
                pos[r * Look + t] = a.Pos; dodging[r * Look + t] = a.Dodging; ducking[r * Look + t] = a.Ducking;
                if (r == 0) { vy[t] = a.Speed.Y; if (d.MiasmaIn == None && !a.Dodging && w.HasMiasma && w.InMiasma(a.Pos.X, t)) d.MiasmaIn = t + 1; }
            }
        }
        Span<bool> dead = stackalloc bool[ReactionCount];
        foreach (var arrow in arrows)
            Fly(w, arrow, pos, dodging, ducking, dead, ref d.ArrowIn);
        foreach (var patch in brambles)
            for (int r = 0; r < ReactionCount; r++)
                for (int t = 0; t < Look; t++)
                {
                    var at = pos[r * Look + t];
                    // One bramble tile (8 x 8) against the body (8 x 14, or 8 x 6 ducking).
                    float by = BotWorld.Delta(patch.Y - at.Y, BotWorld.Height);
                    if (dodging[r * Look + t] || Math.Abs(BotWorld.Delta(at.X - patch.X, BotWorld.Width)) >= 8f || by >= 12f || by <= (ducking[r * Look + t] ? -2f : -10f)) continue;
                    dead[r] = true; if (r == 0) d.ArrowIn = Math.Min(d.ArrowIn, t + 1);
                    break;
                }
        foreach (bool x in dead) if (x) d.Trapped++;
        if (!hasFoe) { d.Risk = RiskOf(d, archer, false, foe); return d; }
        if (foe.Arrows > 0 && !foe.Dodging && !foe.Ledge)
        {
            dead.Clear();
            foreach (var (dx, dy) in BotMacro.Eight)
            {
                var dir = Vector2.Normalize(new Vector2(dx, dy)); bool bomb = foeShot is ArrowKind.Bomb or ArrowKind.SuperBomb;
                Fly(w, new Arrow { Pos = foe.Pos, Speed = BotSpecials.ShotSpeed(foeShot, dir), Counter = 25f, Kind = foeShot, Fuse = bomb ? BotBlast.BombFuse : -1 }, pos, dodging, ducking, dead, ref d.ShotIn);
            }
            foreach (bool x in dead) if (x) d.ShotCovers++;
        }
        var f = foe; f.Walls = true;
        for (int t = 0; t < Look && d.StompIn == None; t++)
        {
            BotSim.Step(w, ref f, new SimInput { MoveX = Math.Abs(f.Speed.X) > 0.5f ? Math.Sign(f.Speed.X) : 0 }, out _);
            if (!dodging[t] && !f.Dodging && BotSim.Stomps(f.Pos, f.Speed.Y, pos[t], vy[t])) d.StompIn = t + 1;
        }
        d.Risk = RiskOf(d, archer, true, foe);
        return d;
    }

    /// <summary>The shooter's eight shots (<see cref="BotMacro.Eight"/>'s order) released now at one archer:
    /// frames until each hits it if it lets go of the buttons (None: it does not), and how many of the nine
    /// reactions each one kills. An archer that cannot shoot now still gets the answer: it is about the lines.</summary>
    internal static void Shots(BotWorld w, in SimArcher shooter, ArrowKind kind, in SimArcher target, Span<int> hitIn, Span<int> covers)
    {
        Span<Vector2> pos = stackalloc Vector2[ReactionCount * Look]; Span<bool> dodging = stackalloc bool[ReactionCount * Look], ducking = stackalloc bool[ReactionCount * Look];
        for (int r = 0; r < ReactionCount; r++)
        {
            var a = target; a.Walls = true; bool pj = false, pd = false;
            for (int t = 0; t < Look; t++)
            {
                var i = Reactions[r].Input(t);
                i.JumpPressed = i.Jump && !pj; i.DodgePressed = i.DodgeCheck && !pd; pj = i.Jump; pd = i.DodgeCheck;
                BotSim.Step(w, ref a, i, out _);
                pos[r * Look + t] = a.Pos; dodging[r * Look + t] = a.Dodging; ducking[r * Look + t] = a.Ducking;
            }
        }
        Span<bool> dead = stackalloc bool[ReactionCount]; bool bomb = kind is ArrowKind.Bomb or ArrowKind.SuperBomb;
        for (int k = 0; k < BotMacro.Eight.Length; k++)
        {
            var dir = Vector2.Normalize(new Vector2(BotMacro.Eight[k].dx, BotMacro.Eight[k].dy)); int idle = None; dead.Clear();
            Fly(w, new Arrow { Pos = shooter.Pos, Speed = BotSpecials.ShotSpeed(kind, dir), Counter = 25f, Kind = kind, Fuse = bomb ? BotBlast.BombFuse : -1 }, pos, dodging, ducking, dead, ref idle);
            hitIn[k] = idle; covers[k] = 0; foreach (bool x in dead) if (x) covers[k]++;
        }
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

    static void Fly(BotWorld w, in Arrow arrow, ReadOnlySpan<Vector2> pos, ReadOnlySpan<bool> dodging, ReadOnlySpan<bool> ducking, Span<bool> dead, ref int idle)
    {
        var p = arrow.Pos; var s = arrow.Speed; float c = arrow.Counter; int bounces = arrow.Bounces, drill = arrow.Drilled ? 2 : 0, turn = 0, bramble = -1;
        bool flying = !arrow.Stuck, seeks = arrow.Kind is ArrowKind.Bolt or ArrowKind.Feather;
        for (int t = 0; t < Look; t++)
        {
            if (flying)
            {
                // A seeking arrow is flown toward the archer where the first reaction leaves it.
                flying = BotSpecials.Fly(w, arrow.Kind, ref p, ref s, ref c, ref bounces, ref drill, t + 1, seeks ? pos.Slice(t, 1) : default, ref turn);
                if (!flying && arrow.Kind == ArrowKind.Bramble) bramble = t + BotSpecials.BrambleDelay;
            }
            bool blast = arrow.Fuse >= 0 && t == arrow.Fuse, super = arrow.Kind == ArrowKind.SuperBomb;
            if (!flying && bramble < 0 && arrow.Fuse < 0) return;
            var centre = blast ? BotBlast.Centre(w, p, s, BotBlast.GameBackPx) : default;
            for (int r = 0; r < ReactionCount; r++)
            {
                int k = r * Look + t; bool hit = blast && BotBlast.Kills(w, centre, pos[k], super, ducking[k]);
                if (!hit && !dodging[k])
                    hit = flying && !arrow.Spares && BotSim.ArrowHits(pos[k], p, ducking[k])
                        || bramble >= 0 && t >= bramble && Math.Abs(BotWorld.Delta(pos[k].X - p.X, BotWorld.Width)) + Math.Abs(BotWorld.Delta(pos[k].Y - p.Y, BotWorld.Height)) <= BotSpecials.BrambleRadius;
                if (!hit) continue;
                dead[r] = true;
                if (r == 0 && t + 1 < idle) idle = t + 1;
            }
            if (blast) return;
        }
    }
}
