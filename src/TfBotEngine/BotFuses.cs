using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Blasts still to come, for a brain that plays its moves forward by itself (the co-op one): where and when each goes off.
/// A blast kills a dodging archer too (BotBlast).</summary>
internal sealed class BotFuses
{
    /// <summary>Quest's monsters that blow up, in frames: the exploder once armed or killed, a bomb bat and a techno mage once killed.</summary>
    internal const int Exploder = 30, Bat = 10, Mage = 60;
    /// <summary>What an exploder loses of its speed each frame, armed then killed; a dead bat falls.</summary>
    internal const float ArmedSlowing = 0.02f, KilledSlowing = 0.15f, BatFall = 0.225f, BatMaxFall = 2.7f;

    struct Fuse { public Vector2 At; public int From, To; public bool Super; }
    readonly List<Fuse> fuses = new();
    /// <summary>What flies and blows up when an archer touches it, dodging or not: a missile, the King Reaper's bomb.</summary>
    struct Flyer { public Vector2[] Path; public int Frames, Safe; }
    readonly List<Flyer> flyers = new(); readonly List<Vector2[]> paths = new();
    /// <summary>Where blasts go off nobody can foresee one by one (a dying boss): a place to keep out of, not a death.</summary>
    struct Zone { public Vector2 At; public float Radius; }
    readonly List<Zone> zones = new();
    internal int Count => fuses.Count + flyers.Count;
    internal bool AnyZone => zones.Count > 0;
    internal void Clear() { fuses.Clear(); flyers.Clear(); zones.Clear(); }

    /// <summary>Blasts to come with their centres within <paramref name="spread"/> px of <paramref name="at"/>, when and where unknown.</summary>
    internal void Around(Vector2 at, float spread) => zones.Add(new Zone { At = at, Radius = spread + BotBlast.Kill + 12f });

    /// <summary>How far inside such places an archer is, in pixels (0: outside all).</summary>
    internal float Inside(Vector2 archer)
    {
        float deepest = 0f;
        foreach (var z in zones)
        {
            float dx = BotWorld.Delta(z.At.X - archer.X, BotWorld.Width), dy = BotWorld.Delta(z.At.Y - archer.Y, BotWorld.Height);
            deepest = Math.Max(deepest, z.Radius - MathF.Sqrt(dx * dx + dy * dy));
        }
        return deepest;
    }

    Vector2[] NewPath(int frames)
    {
        if (flyers.Count == paths.Count) paths.Add(new Vector2[frames]);
        if (paths[flyers.Count].Length < frames) paths[flyers.Count] = new Vector2[frames];
        return paths[flyers.Count];
    }

    /// <summary>A missile's turn each frame, in radians: a techno mage's, Cataclysm's.</summary>
    internal const float MageTurn = MathF.PI / 360f, CataclysmTurn = 0.013962634f;
    const float MissileSpeed = 2.5f, MissileGain = 0.05f, ReaperSlowing = 0.032f;
    const int ReaperWait = 20;

    /// <summary>A missile over the next <paramref name="frames"/> frames: it turns slowly toward <paramref name="target"/> (as if that one
    /// stood still), slides along the walls for <paramref name="slides"/> more frames, then blows up on one. No touch sets it off
    /// for <paramref name="safe"/> more frames.</summary>
    internal void Missile(BotWorld w, Vector2 at, Vector2 heading, float speed, int slides, int safe, float turn, Vector2? target, int frames)
    {
        var path = NewPath(frames); int n = 0;
        for (; n < frames; n++)
        {
            if (target is Vector2 to)
            {
                float mine = MathF.Atan2(heading.Y, heading.X), d = MathF.IEEERemainder(MathF.Atan2(to.Y - at.Y, to.X - at.X) - mine, 2f * MathF.PI);
                mine += Math.Clamp(d, -turn, turn); heading = new Vector2(MathF.Cos(mine), MathF.Sin(mine)) * heading.Length();
            }
            speed = Math.Min(MissileSpeed, speed + MissileGain);
            var next = at + heading * speed;
            if (n < slides)
            {
                if (Hits(w, new Vector2(next.X, at.Y))) { next.X = at.X; heading = Unit(new Vector2(0f, heading.Y)); next.Y = at.Y + heading.Y * speed; }
                if (Hits(w, next)) { next.Y = at.Y; heading = Unit(new Vector2(heading.X, 0f)); }
            }
            else if (Hits(w, next)) { Add(at, n); break; }
            path[n] = at = new Vector2(BotWorld.WrapX(next.X), BotWorld.WrapY(next.Y));
        }
        flyers.Add(new Flyer { Path = path, Frames = n, Safe = safe });
    }

    /// <summary>The King Reaper's bomb: it slows down, bounces, and blows up 20 frames after it stopped (<paramref name="left"/>: what is
    /// left of them, -1 while it moves).</summary>
    internal void ReaperBomb(BotWorld w, Vector2 at, Vector2 speed, int left, int frames)
    {
        var path = NewPath(frames); int n = 0;
        for (; n < frames; n++)
        {
            if (left < 0 && speed == Vector2.Zero) left = ReaperWait;
            if (left >= 0) { if (left-- == 0) { Add(at, n); break; } }
            else
            {
                float l = speed.Length(); speed = l <= ReaperSlowing ? Vector2.Zero : speed * ((l - ReaperSlowing) / l);
                if (Hits(w, new Vector2(at.X + speed.X, at.Y))) speed.X *= -0.5f; else at.X = BotWorld.WrapX(at.X + speed.X);
                if (Hits(w, new Vector2(at.X, at.Y + speed.Y))) speed.Y *= -0.5f; else at.Y = BotWorld.WrapY(at.Y + speed.Y);
            }
            path[n] = at;
        }
        flyers.Add(new Flyer { Path = path, Frames = n });
    }

    static Vector2 Unit(Vector2 v) { float l = v.Length(); return l > 0f ? v / l : v; }
    static bool Hits(BotWorld w, Vector2 at) => w.SolidBox(at.X - 4f, at.Y - 4f, at.X + 4f, at.Y + 4f);

    /// <summary>A blast at <paramref name="at"/> in <paramref name="frames"/> frames, perhaps <paramref name="early"/> sooner; one frame late is allowed for.</summary>
    internal void Add(Vector2 at, int frames, bool super = false, int early = 1) => fuses.Add(new Fuse { At = at, From = Math.Max(0, frames - early), To = Math.Max(0, frames) + 1, Super = super });

    /// <summary>The archer, where it is after its move <paramref name="t"/>, dies in one of them.</summary>
    internal bool Kills(BotWorld w, Vector2 archer, bool ducking, int t)
    {
        foreach (var f in fuses)
            if (t >= f.From && t <= f.To && BotBlast.Near(f.At, archer, f.Super) && BotBlast.Kills(w, f.At, archer, f.Super, ducking)) return true;
        foreach (var f in flyers)
        {
            if (t < f.Safe || t >= f.Frames) continue;
            // 8 by 8 pixels against the archer's 8 by 14, and one more for who moves first.
            float dx = BotWorld.Delta(f.Path[t].X - archer.X, BotWorld.Width), dy = BotWorld.Delta(f.Path[t].Y - archer.Y, BotWorld.Height);
            if (Math.Abs(dx) < 9f && dy > (ducking ? -3f : -11f) && dy < 13f) return true;
        }
        return false;
    }

    /// <summary>Where a body that only slows down is after <paramref name="frames"/> frames; a wall stops it.</summary>
    internal static Vector2 Slowing(BotWorld w, Vector2 at, Vector2 speed, float slowing, int frames)
    {
        for (int k = 0; k < frames && speed != Vector2.Zero; k++)
        {
            float l = speed.Length(); speed = l <= slowing ? Vector2.Zero : speed * ((l - slowing) / l);
            if (!Step(w, ref at, speed)) break;
        }
        return at;
    }

    /// <summary>Where a dead bat is after <paramref name="frames"/> frames of its fall.</summary>
    internal static Vector2 Falling(BotWorld w, Vector2 at, Vector2 speed, int frames)
    {
        for (int k = 0; k < frames; k++)
        {
            speed.Y = Math.Min(speed.Y + BatFall, BatMaxFall);
            if (!Step(w, ref at, speed)) break;
        }
        return at;
    }

    static bool Step(BotWorld w, ref Vector2 at, Vector2 speed)
    {
        var to = new Vector2(BotWorld.WrapX(at.X + speed.X), BotWorld.WrapY(at.Y + speed.Y));
        if (w.SolidAt(to.X, to.Y)) return false;
        at = to; return true;
    }
}
