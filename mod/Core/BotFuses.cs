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
    internal int Count => fuses.Count;
    internal void Clear() => fuses.Clear();

    /// <summary>A blast at <paramref name="at"/> in <paramref name="frames"/> frames, perhaps <paramref name="early"/> sooner; one frame late is allowed for.</summary>
    internal void Add(Vector2 at, int frames, bool super = false, int early = 1) => fuses.Add(new Fuse { At = at, From = Math.Max(0, frames - early), To = Math.Max(0, frames) + 1, Super = super });

    /// <summary>The archer, where it is after its move <paramref name="t"/>, dies in one of them.</summary>
    internal bool Kills(BotWorld w, Vector2 archer, bool ducking, int t)
    {
        foreach (var f in fuses)
            if (t >= f.From && t <= f.To && BotBlast.Near(f.At, archer, f.Super) && BotBlast.Kills(w, f.At, archer, f.Super, ducking)) return true;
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
