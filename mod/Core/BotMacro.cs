using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>A macro-action: a short script of buttons held for a few frames (4-12), then a
/// continuation (keep running the same way, or let go) until the end of the search horizon.
/// Both the search (BotSim) and the real controller (BotInput) read buttons from the same
/// <see cref="Input"/>, so what is simulated is what is pressed.</summary>
internal readonly struct BotMacro
{
    /// <summary>JumpDodge, DodgeChain and HyperLong are the composite aerial macros (docs/bot.md,
    /// "Aerial macros (11/12)"): only in <see cref="WithAerial"/>'s candidate sets, never in <see cref="All"/>. ShootOn: shoot from a
    /// hyperdash and keep going (K: 0 left, 2 right; the aim held in the air keeps the speed), added by BotParams.Across.</summary>
    public enum Kind : byte { Idle, Walk, JumpHeld, Hop, Drop, Dodge, Hyper, Shoot, JumpDodge, DodgeChain, HyperLong, WallJump, LedgeDrop, ShootOn, Skate, WallHyper }

    public readonly Kind What;
    public readonly sbyte Dx, Dy;
    /// <summary>JumpDodge: the frame its dodge is pressed (0 for every other kind).</summary>
    public readonly byte K;
    public BotMacro(Kind what, int dx = 0, int dy = 0, int k = 0) { What = what; Dx = (sbyte)dx; Dy = (sbyte)dy; K = (byte)k; }

    /// <summary>DodgeChain: the first dodge is cancelled (DODGE pressed again) at this frame, the
    /// earliest a new press can come (its upward speed then decays by gravity 0.3 a frame, not by
    /// the dodge's 15 %: the archer rises higher than with a full dodge); a second dodge at
    /// <see cref="ChainRedodge"/>, the first frame its 25-frame cooldown allows in BotSim, cancelled
    /// the same way.</summary>
    public const int ChainCancel = 2, ChainRedodge = ChainCancel + BotSim.DodgeCooldownTime;
    /// <summary>HyperLong: dodge down-diagonal on the ground, cancel it at this frame (the slide's
    /// speed is kept: holding the direction only slows it by 0.03 a frame), jump the frame after.</summary>
    public const int HyperCancel = 2;
    /// <summary>WallJump: the frame JUMP is pressed again (Jimmy's walljump figures: a jump to the
    /// wall, then the wall jump).</summary>
    public const int WallJumpAt = 9;
    /// <summary>WallHyper: dodge into a wall up to about 17 px away, and at this frame JUMP and DODGE together: the dodge starts again
    /// up and away from the wall, and is cancelled at once, its speed kept.</summary>
    public const int WallKickAt = 4;

    /// <summary>Frames the script itself lasts (the plan is re-made by then at the latest).</summary>
    public int Length => What switch
    {
        Kind.Idle => 6, Kind.Walk => 8, Kind.JumpHeld => 12, Kind.Hop => 8, Kind.Drop => 6,
        Kind.Dodge => 8, Kind.Hyper => 10, Kind.Shoot => 3,
        Kind.JumpDodge => K + 8, Kind.DodgeChain => ChainRedodge + ChainCancel + 1, Kind.HyperLong => HyperCancel + 13,
        Kind.WallJump => WallJumpAt + 12, Kind.LedgeDrop => 4, Kind.ShootOn => 8,
        Kind.Skate => HyperCancel + 8, Kind.WallHyper => WallKickAt + 10, _ => 6,
    };

    Vector2 Dir => Dx == 0 && Dy == 0 ? Vector2.Zero : Vector2.Normalize(new Vector2(Dx, Dy));

    /// <summary>Buttons held at frame <paramref name="t"/> of the macro (t ≥ Length: continuation).
    /// The Pressed edges are made from one frame to the next by the caller, as the game does.</summary>
    public SimInput Input(int t)
    {
        var i = new SimInput();
        switch (What)
        {
            case Kind.Walk:
                i.MoveX = Dx; break;
            case Kind.JumpHeld:
                i.MoveX = Dx; i.Jump = t < 12; break;
            case Kind.Hop:
                i.MoveX = Dx; i.Jump = t == 0; break;
            case Kind.Drop:
                // Down first (the archer ducks), then jump while ducking drops through a
                // jump-through; in the air, down falls faster.
                i.MoveY = 1; i.Jump = t == 1; break;
            case Kind.Dodge:
                // The aim gives the direction; down is left out of the move (on the ground it
                // would duck first and delay the dodge by a frame).
                if (t == 0) { i.Aim = Dir; i.MoveX = Dx; i.DodgeCheck = true; }
                break;
            case Kind.Hyper:
                // Dodge down-diagonal on the ground (a slide), jump the next frame, run on.
                if (t == 0) { i.Aim = Dir; i.MoveX = Dx; i.MoveY = 1; i.DodgeCheck = true; }
                else { i.MoveX = Dx; i.Jump = t < 10; }
                break;
            case Kind.Shoot:
                // Aim with SHOOT held one frame, release with the aim still held (the game shoots on release).
                if (t <= 1) { i.Aim = Dir; i.Shoot = t == 0; }
                break;
            case Kind.JumpDodge:
                // Jump (held, toward Dx), then the air dodge along (Dx, Dy) at frame K; drift toward Dx after.
                i.MoveX = Dx;
                if (t < K) i.Jump = true;
                else if (t == K) { i.Aim = Dir; i.DodgeCheck = true; }
                break;
            case Kind.DodgeChain:
                // Dodge, cancel it early (its upward speed carries on under gravity and the
                // cooldown starts at once), dodge again as soon as the cooldown is over.
                i.MoveX = Dx;
                if (t == 0 || t == ChainCancel || t == ChainRedodge || t == ChainRedodge + ChainCancel) { i.Aim = Dir; i.DodgeCheck = true; }
                break;
            case Kind.HyperLong:
                // Slide (dodge down-diagonal on the ground), cancel it, then jump with the
                // direction held: the jump keeps the slide's speed (Hyper's jump sets it to 2.8).
                i.MoveX = Dx;
                if (t == 0) { i.Aim = Dir; i.MoveY = 1; i.DodgeCheck = true; }
                else if (t == HyperCancel) i.DodgeCheck = true;
                else if (t > HyperCancel) i.Jump = t < HyperCancel + 13;
                break;
            case Kind.WallJump:
                // Jump toward Dx (a wall there: the archer reaches it and slides), let go of
                // JUMP, press it again at WallJumpAt: next to a wall that is a wall jump (the game
                // then holds the move away from the wall for 12 frames). Climbing a ledge and
                // kicking off it are JumpHeld (toward / away from the wall), already candidates.
                i.MoveX = Dx; i.Jump = t < WallJumpAt - 1 || t >= WallJumpAt;
                break;
            case Kind.LedgeDrop:
                // Let go of a ledge (down) and fall (Idle lets go too, but Drop's jump would
                // jump off it within the ledge's grace).
                if (t < 2) i.MoveY = 1;
                break;
            case Kind.Skate:
                // The slide of HyperLong, cancelled and never jumped out of: it speeds along the floor.
                i.MoveX = Dx;
                if (t == 0) { i.Aim = Dir; i.MoveY = 1; i.DodgeCheck = true; }
                else if (t == HyperCancel) i.DodgeCheck = true;
                break;
            case Kind.WallHyper:
                // Dx: toward the wall, then away from it.
                i.MoveX = t < WallKickAt ? Dx : -Dx;
                if (t == 0) { i.Aim = Dir; i.DodgeCheck = true; }
                else if (t == WallKickAt) { i.Jump = i.DodgeCheck = true; }
                else if (t > WallKickAt) i.Jump = t < WallKickAt + 10;
                break;
            case Kind.ShootOn:
                i.MoveX = K - 1;
                if (t <= 1) { i.Aim = Dir; i.Shoot = t == 0; }
                break;
        }
        return i;
    }

    public override string ToString() => What switch
    {
        Kind.Idle => "idle",
        Kind.Drop => "drop",
        Kind.JumpDodge => "jumpdodge " + DirName(Dx, Dy) + " k" + K,
        _ => What.ToString().ToLowerInvariant() + " " + DirName(Dx, Dy),
    };

    static string DirName(int dx, int dy) =>
        (dy < 0 ? "U" : dy > 0 ? "D" : "") + (dx < 0 ? "L" : dx > 0 ? "R" : "") is { Length: > 0 } s ? s : "-";

    // Before All: static fields are set in this order (Build reads Eight).
    public static readonly (int dx, int dy)[] Eight =
        { (1, 0), (-1, 0), (0, -1), (0, 1), (1, -1), (-1, -1), (1, 1), (-1, 1) };

    /// <summary>The bot's candidate set (fixed order: ties always break the same way).</summary>
    public static readonly BotMacro[] All = Build();

    static BotMacro[] Build()
    {
        var list = new System.Collections.Generic.List<BotMacro>
        {
            new(Kind.Idle), new(Kind.Walk, -1), new(Kind.Walk, 1),
            new(Kind.JumpHeld, 0), new(Kind.JumpHeld, -1), new(Kind.JumpHeld, 1),
            new(Kind.Hop, -1), new(Kind.Hop, 1), new(Kind.Drop),
            new(Kind.Hyper, -1, 1), new(Kind.Hyper, 1, 1),
        };
        foreach (var (dx, dy) in Eight) list.Add(new(Kind.Dodge, dx, dy));
        foreach (var (dx, dy) in Eight) list.Add(new(Kind.Shoot, dx, dy));
        return list.ToArray();
    }

    /// <summary>The aerial kinds <see cref="WithAerial"/> can add (docs/bot.md, "Aerial macros (11/12)").</summary>
    [Flags]
    public enum Aerial : byte { None = 0, JumpDodge = 1, DodgeChain = 2, HyperLong = 4 }

    /// <summary>Parses "jd,chain,hyper" (or "all"; empty: none).</summary>
    public static Aerial ParseAerial(string? s)
    {
        var a = Aerial.None;
        foreach (var part in (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            a |= part switch
            {
                "jd" => Aerial.JumpDodge, "chain" => Aerial.DodgeChain, "hyper" => Aerial.HyperLong,
                "all" => Aerial.JumpDodge | Aerial.DodgeChain | Aerial.HyperLong,
                _ => throw new ArgumentException("aerial kinds: jd, chain, hyper, all"),
            };
        return a;
    }

    static readonly BotMacro[] acrobat = WithAerial(Aerial.JumpDodge | Aerial.DodgeChain | Aerial.HyperLong),
        acrobatWalls = WithAerial(Aerial.JumpDodge | Aerial.DodgeChain | Aerial.HyperLong, walls: true);
    /// <summary>The candidates of BotParams.Acrobat.</summary>
    public static BotMacro[] Acrobat(bool walls) => walls ? acrobatWalls : acrobat;

    static readonly BotMacro[] skater = BuildSkater(false), skaterWalls = BuildSkater(true);
    /// <summary>The candidates of BotParams.Skate: the fast moves before the dodges and the shots, so that a budget cut-off never drops
    /// them; jump dodges at frame 6 only, to stay under BotSearch.MaxCand.</summary>
    public static BotMacro[] Skater(bool walls) => walls ? skaterWalls : skater;
    static BotMacro[] BuildSkater(bool walls)
    {
        var list = new System.Collections.Generic.List<BotMacro>(WithAerial(Aerial.JumpDodge | Aerial.DodgeChain | Aerial.HyperLong, walls));
        list.RemoveAll(m => m.What == Kind.HyperLong || m.What == Kind.JumpDodge && m.K != 6);
        int at = list.FindIndex(m => m.What == Kind.Dodge);
        list.InsertRange(at, new BotMacro[] { new(Kind.HyperLong, -1, 1), new(Kind.HyperLong, 1, 1), new(Kind.Skate, -1, 1), new(Kind.Skate, 1, 1) });
        if (walls) list.InsertRange(at + 4, new BotMacro[] { new(Kind.WallHyper, -1), new(Kind.WallHyper, 1) });
        return list.ToArray();
    }

    /// <summary><see cref="All"/> with the chosen aerial macros after it (last in the order: a
    /// budget cut-off drops them first, ties go to the older moves): JumpDodge up, up-diagonals
    /// and sideways at frames 6 and 12; DodgeChain up and up-diagonals; HyperLong left and right.</summary>
    public static BotMacro[] WithAerial(Aerial kinds, bool walls = false)
    {
        if (kinds == Aerial.None && !walls) return All;
        var list = new System.Collections.Generic.List<BotMacro>(All);
        if ((kinds & Aerial.JumpDodge) != 0)
            foreach (int k in new[] { 6, 12 })
                foreach (var (dx, dy) in new[] { (0, -1), (1, -1), (-1, -1), (1, 0), (-1, 0) })
                    list.Add(new(Kind.JumpDodge, dx, dy, k));
        if ((kinds & Aerial.DodgeChain) != 0)
            foreach (var (dx, dy) in new[] { (0, -1), (1, -1), (-1, -1) }) list.Add(new(Kind.DodgeChain, dx, dy));
        if ((kinds & Aerial.HyperLong) != 0) { list.Add(new(Kind.HyperLong, -1, 1)); list.Add(new(Kind.HyperLong, 1, 1)); }
        // Walls (docs/bot.md, "Walls and ledges (11/12)"): only with SimArcher.Walls in the model.
        if (walls)
        {
            list.Add(new(Kind.WallJump, -1)); list.Add(new(Kind.WallJump, 1)); list.Add(new(Kind.LedgeDrop));
        }
        return list.ToArray();
    }
}
