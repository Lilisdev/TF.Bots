using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace TF.Bots.Core;

/// <summary>What a boss kills with besides monsters and blows: its beams, and its shield, which covers one side of it.</summary>
internal sealed class BotBeams
{
    /// <summary>A beam's half width, with 2 px more: its boss drifts while it burns.</summary>
    const float Half = 6f;
    /// <summary>How far a shield reaches, and how wide it opens on each side of its direction (86 degrees).</summary>
    const float Reach = 36f, Open = MathF.PI * 43f / 90f;
    struct Beam { public Vector2 At, Way; public bool Both; public int From; }
    readonly List<Beam> beams = new();
    internal int Count => beams.Count;
    internal void Clear() => beams.Clear();

    /// <summary>A beam from <paramref name="at"/>, to both sides or one, that burns from frame <paramref name="from"/> on. It does not wrap.</summary>
    internal void Add(Vector2 at, Vector2 way, bool both, int from) => beams.Add(new Beam { At = at, Way = way, Both = both, From = from });

    internal bool Kills(Vector2 archer, bool ducking, int t)
    {
        foreach (var b in beams)
        {
            if (t < b.From) continue;
            float top = ducking ? 2f : -6f, middle = (top + 8f) / 2f, tall = (8f - top) / 2f;
            float dx = archer.X - b.At.X, dy = archer.Y + middle - b.At.Y;
            if (Math.Abs(dy * b.Way.X - dx * b.Way.Y) > Half + 4f * Math.Abs(b.Way.Y) + tall * Math.Abs(b.Way.X)) continue;
            if (b.Both || dx * b.Way.X + dy * b.Way.Y > -4f * Math.Abs(b.Way.X) - tall * Math.Abs(b.Way.Y)) return true;
        }
        return false;
    }

    /// <summary>Is <paramref name="away"/> (from the boss to an archer) on the side its shield covers?</summary>
    internal static bool Covered(Vector2 away, float shield)
    {
        float d = (MathF.Atan2(away.Y, away.X) - shield) % (2f * MathF.PI);
        if (d > MathF.PI) d -= 2f * MathF.PI; else if (d < -MathF.PI) d += 2f * MathF.PI;
        return Math.Abs(d) < Open;
    }

    internal static bool ShieldKills(Vector2 away, float shield) => away.X * away.X + away.Y * away.Y <= Reach * Reach && Covered(away, shield);
}
