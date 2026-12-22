using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Shared analysis, for any bot and any archer (user, 22/12: "savoir si on est en danger ou si
/// l'adversaire est en danger aussi"): what can kill this archer in the next <see cref="Look"/> frames,
/// from the arrows in flight, one enemy and the miasma. It decides nothing. Tiles only; special arrows
/// fly as normal ones here.</summary>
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

    internal struct Arrow { public Vector2 Pos, Speed; public float Counter; public bool Spares; }

    static readonly BotMacro[] Reactions =
    {
        new(BotMacro.Kind.Idle), new(BotMacro.Kind.Walk, -1), new(BotMacro.Kind.Walk, 1), new(BotMacro.Kind.JumpHeld, 0), new(BotMacro.Kind.JumpHeld, -1),
        new(BotMacro.Kind.JumpHeld, 1), new(BotMacro.Kind.Dodge, -1, 0), new(BotMacro.Kind.Dodge, 1, 0), new(BotMacro.Kind.Dodge, 0, -1),
    };
    internal const int ReactionCount = 9;

    /// <summary><paramref name="arrows"/>: those in flight (Spares: this one cannot hit this archer).</summary>
    internal static BotDanger Of(BotWorld w, in SimArcher archer, bool hasFoe, in SimArcher foe, ReadOnlySpan<Arrow> arrows)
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
            if (!arrow.Spares) Fly(w, arrow.Pos, arrow.Speed, arrow.Counter, pos, dodging, ducking, dead, ref d.ArrowIn);
        foreach (bool x in dead) if (x) d.Trapped++;
        if (!hasFoe) return d;
        if (foe.Arrows > 0 && !foe.Dodging && !foe.Ledge)
        {
            dead.Clear();
            foreach (var (dx, dy) in BotMacro.Eight)
                Fly(w, foe.Pos, Vector2.Normalize(new Vector2(dx, dy)) * 4f, 25f, pos, dodging, ducking, dead, ref d.ShotIn);
            foreach (bool x in dead) if (x) d.ShotCovers++;
        }
        var f = foe; f.Walls = true;
        for (int t = 0; t < Look && d.StompIn == None; t++)
        {
            BotSim.Step(w, ref f, new SimInput { MoveX = Math.Abs(f.Speed.X) > 0.5f ? Math.Sign(f.Speed.X) : 0 }, out _);
            if (!dodging[t] && !f.Dodging && BotSim.Stomps(f.Pos, f.Speed.Y, pos[t], vy[t])) d.StompIn = t + 1;
        }
        return d;
    }

    static void Fly(BotWorld w, Vector2 p, Vector2 s, float c, ReadOnlySpan<Vector2> pos, ReadOnlySpan<bool> dodging, ReadOnlySpan<bool> ducking, Span<bool> dead, ref int idle)
    {
        for (int t = 0; t < Look && BotSim.ArrowStep(w, ref p, ref s, ref c); t++)
            for (int r = 0; r < ReactionCount; r++)
            {
                int k = r * Look + t;
                if (dodging[k] || !BotSim.ArrowHits(pos[k], p, ducking[k])) continue;
                dead[r] = true;
                if (r == 0 && t + 1 < idle) idle = t + 1;
            }
    }
}
