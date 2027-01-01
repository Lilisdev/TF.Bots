using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>What a level does to an archer besides its walls, its miasma and its brambles.</summary>
internal enum HazardKind : byte
{
    /// <summary>Kills an archer that touches it without dodging; a dodging one is thrown away from it (Player.Hurt).</summary>
    Deadly,
    /// <summary>The same, throwing a dodging archer straight off it: up, down, right, left.</summary>
    LavaBelow, LavaAbove, LavaLeft, LavaRight,
    /// <summary>An exploding spikeball: it goes off when touched, and a blast kills a dodging archer too.</summary>
    Explosive,
    /// <summary>A falling orb: only from above (Orb.OnPlayerCollide).</summary>
    FallingOrb,
    /// <summary>A falling icicle: only from above (Icicle.OnPlayerCollide).</summary>
    FallingIcicle,
    /// <summary>A hanging orb: the archer bounces off it, once (the orb falls).</summary>
    Orb,
    /// <summary>A dead archer come back as a ghost (a variant): kills as the first, but the archer that lands on it kills it and bounces.</summary>
    Ghost,
}

/// <summary>The dangers of a level over the horizon, frame t being where a thing is when the archer has made its move t + 1.
/// Read by BotHazards.Game.cs, met by BotSearch's runs.</summary>
internal sealed partial class BotHazards
{
    internal readonly BotBoxes Boxes = new();
    HazardKind[] kind = new HazardKind[8];
    uint[] spares = new uint[8];
    /// <summary>A hanging exploding orb: the frames it falls once touched, and where it goes off (0: it does not).</summary>
    int[] fuse = new int[8];
    Vector2[] blast = new Vector2[8];
    int count;

    public bool Any => count > 0;
    public HazardKind KindOf(int box) => kind[Boxes.SourceOf(box)];
    /// <summary>It does nothing to the archer of this seat.</summary>
    public bool Spares(int box, int seat) => seat >= 0 && (spares[Boxes.SourceOf(box)] >> seat & 1u) != 0;

    /// <summary>The archer the level's homing ghost (ChaliceGhost) goes for (-1: no ghost), where it is and how it flies.</summary>
    public int GhostTarget = -1;
    public Vector2 GhostAt, GhostSpeed;
    public float GhostPush, GhostMax;

    public void Clear() { Boxes.Clear(); count = 0; GhostTarget = -1; }

    /// <summary><paramref name="at"/>[t]: where it is at frame t (gone from its end on); its sides from there.</summary>
    public void Add(HazardKind what, ReadOnlySpan<Vector2> at, float l, float t, float r, float b, uint sparedSeats = 0, int fuseFrames = 0, Vector2 blastAt = default)
    {
        if (at.Length == 0) return;
        if (count == kind.Length) { Array.Resize(ref kind, count * 2); Array.Resize(ref spares, count * 2); Array.Resize(ref fuse, count * 2); Array.Resize(ref blast, count * 2); }
        kind[count] = what; spares[count] = sparedSeats; fuse[count] = fuseFrames; blast[count] = blastAt;
        Boxes.Add(at, l, t, r, b, count++);
    }

    /// <summary>What a run remembers of the dangers it met.</summary>
    internal struct Met
    {
        /// <summary>Orbs already dropped (a bit each).</summary>
        public ulong Dropped;
        /// <summary>The blast of an exploding orb it dropped: its frame (0: none) and centre.</summary>
        public int BlastAt; public Vector2 Blast;
        public Vector2 Ghost, GhostSpeed;
    }

    /// <summary>Archer positions are whole pixels in the game and not in the model: a danger this near touches.</summary>
    const float Near = 1f;
    const float Push = 3.2f;

    /// <summary>A bomb that goes off at <paramref name="blastAt"/> after <paramref name="frame"/> frames, for the brains that have no
    /// blast of their own to look at (the search does: BotSearch.AddBlast): a box as wide as the blast kills, walls left out, there
    /// around that frame only.</summary>
    public void AddBomb(Vector2 blastAt, int frame)
    {
        if (frame >= BotBoxes.Horizon) return;
        Span<Vector2> path = stackalloc Vector2[Math.Min(BotBoxes.Horizon, frame + 2)];
        for (int k = 0; k < path.Length; k++) path[k] = k >= frame - 1 ? blastAt : new Vector2(blastAt.X, -1000f);
        Add(HazardKind.Explosive, path, -BombHalf, -BombHalf, BombHalf, BombHalf);
    }
    /// <summary>The blast is round (BotBlast.Kill): the side of a box between the one inside it and the one around it.</summary>
    const float BombHalf = 30f;

    /// <summary>The archer of seat <paramref name="seat"/> after its move <paramref name="t"/> (0: the first): true when it dies.
    /// It may be thrown or bounce instead.</summary>
    public bool Meet(ref SimArcher a, int t, int seat, int moveX, ref Met met)
    {
        if (GhostTarget >= 0 && GhostTarget == seat && Ghost(a, ref met)) return true;
        float x0 = a.Pos.X - 4f, x1 = a.Pos.X + 4f, y0 = a.Pos.Y + (a.Ducking ? 2f : -6f), y1 = a.Pos.Y + 8f;
        if (Boxes.Count == 0) return false;
        ulong some = Boxes.Near(x0 - Near, y0 - Near, x1 + Near, y1 + Near);
        if (some == 0) return false;
        t = Math.Min(t, BotBoxes.Horizon - 1);
        for (int m = Boxes.Hit(some, x0 - Near, y0 - Near, x1 + Near, y1 + Near, t); m >= 0; m = Boxes.Hit(some, x0 - Near, y0 - Near, x1 + Near, y1 + Near, t, m + 1))
        {
            if (Spares(m, seat)) continue;
            var what = KindOf(m);
            if (what == HazardKind.Orb)
            {
                int o = Boxes.SourceOf(m);
                if (o < 64 && (met.Dropped >> o & 1ul) != 0) continue;
                if (!(x0 < Boxes.Right(m, t) && x1 > Boxes.Left(m, t) && y0 < Boxes.Bottom(m, t) && y1 > Boxes.Top(m, t))) continue;
                if (o < 64) met.Dropped |= 1ul << o;
                if (fuse[o] > 0 && met.BlastAt == 0) { met.BlastAt = t + fuse[o]; met.Blast = blast[o]; }
                float top = Boxes.Top(m, t);
                // From above it lands on it, else it bounces where it is (Player.Bounce).
                if (a.Speed.Y >= 0f && y1 - a.Speed.Y <= top + 10f) a.Pos.Y += Math.Clamp(top - y1, -4f, 4f);
                BotSim.Bounce(ref a, moveX);
                return false;
            }
            if (what == HazardKind.Ghost)
            {
                int g = Boxes.SourceOf(m);
                if (g < 64 && (met.Dropped >> g & 1ul) != 0) continue;
                // Enemy.PlayerBounceCheck: from above, by where the ghost was before it moved.
                float head = Boxes.Top(m, Math.Max(0, t - 1));
                if (y1 - a.Speed.Y - head <= 6f)
                {
                    if (g < 64) met.Dropped |= 1ul << g;
                    a.Pos.Y += Math.Clamp(Boxes.Top(m, t) - y1, -4f, 4f); BotSim.Bounce(ref a, moveX);
                    return false;
                }
            }
            if (what == HazardKind.FallingOrb && a.Pos.Y <= Boxes.Top(m, t) + 6f) continue;
            if (what == HazardKind.FallingIcicle && Boxes.Bottom(m, Math.Max(0, t - 1)) >= a.Pos.Y - a.Speed.Y - 2f) continue;
            if (what == HazardKind.Explosive || !a.Dodging) return true;
            if (what is HazardKind.FallingOrb or HazardKind.FallingIcicle) continue;   // they let a dodging archer through
            a.Speed = what switch
            {
                HazardKind.LavaBelow => new Vector2(0f, -Push), HazardKind.LavaAbove => new Vector2(0f, Push),
                HazardKind.LavaLeft => new Vector2(Push, 0f), HazardKind.LavaRight => new Vector2(-Push, 0f),
                _ => Away(a.Pos, new Vector2((Boxes.Left(m, t) + Boxes.Right(m, t)) / 2f, (Boxes.Top(m, t) + Boxes.Bottom(m, t)) / 2f)),
            };
            a.AutoBounce = true;
            return false;
        }
        return false;
    }

    static Vector2 Away(Vector2 from, Vector2 danger)
    {
        var d = from - danger; float l = d.Length();
        return l > 0f ? d * (Push / l) : Vector2.Zero;
    }

    /// <summary>ChaliceGhost: it turns its speed toward the archer (GhostPush a frame, GhostMax at most) wherever the archer goes; box 14 x 14.</summary>
    bool Ghost(in SimArcher a, ref Met met)
    {
        float dx = BotWorld.Delta(a.Pos.X - met.Ghost.X, BotWorld.Width), dy = BotWorld.Delta(a.Pos.Y - met.Ghost.Y, BotWorld.Height);
        bool touch = !a.Dodging && Math.Abs(dx) < 11f + Near && dy < (a.Ducking ? 5f : 13f) + Near && dy > -15f - Near;
        float l = MathF.Sqrt(dx * dx + dy * dy);
        var want = l > 0f ? new Vector2(dx * GhostMax / l, dy * GhostMax / l) : Vector2.Zero;
        var turn = want - met.GhostSpeed; float n = turn.Length();
        met.GhostSpeed = n <= GhostPush ? want : met.GhostSpeed + turn * (GhostPush / n);
        met.Ghost = new Vector2(BotWorld.WrapX(met.Ghost.X + met.GhostSpeed.X), BotWorld.WrapY(met.Ghost.Y + met.GhostSpeed.Y));
        return touch;
    }

    public Met Start() => new() { Ghost = GhostAt, GhostSpeed = GhostSpeed };
}
