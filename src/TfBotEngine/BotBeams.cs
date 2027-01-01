using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace TF.Bots.Core;

/// <summary>What a boss kills with besides monsters and blows: its beams, its shield, which covers one side of it, and Dreadwood's tentacles.</summary>
internal sealed class BotBeams
{
    /// <summary>A beam's half width, with 2 px more: its boss drifts while it burns.</summary>
    const float Half = 6f;
    /// <summary>How far a shield reaches, and how wide it opens on each side of its direction (86 degrees).</summary>
    const float Reach = 36f, Open = MathF.PI * 43f / 90f;
    struct Beam { public Vector2 At, Way; public bool Both; public int From; }
    readonly List<Beam> beams = new();
    struct Root { public float X, Floor; public int From; }
    readonly List<Root> roots = new();
    internal int Count => beams.Count + roots.Count;
    internal void Clear() { beams.Clear(); roots.Clear(); }

    /// <summary>A tentacle's times, in frames from when it shoots out: up for 60, then down, and it kills for 30 more.</summary>
    internal const int RootUp = 60, RootOut = 90;

    /// <summary>A tentacle at <paramref name="x"/> that comes out of <paramref name="floor"/> at frame <paramref name="from"/> (below 0: it is out already).
    /// How high it goes is drawn by the game (111 to 140 px): taken as the highest.</summary>
    internal void Rise(float x, float floor, int from) => roots.Add(new Root { X = x, Floor = floor, From = from });

    bool Rooted(Vector2 archer, int t)
    {
        foreach (var r in roots)
        {
            int s = t - r.From;
            if (s < 0 || s > RootOut || Math.Abs(archer.X - r.X) >= 6f + 4f + 2f) continue;
            float left = 1f - Math.Min(s, RootUp) / (float)RootUp, back = Math.Max(0, s - RootUp) / 60f;
            float up = 24f + 116f * (1f - left * left * left); up *= 1f - back * back * back;
            if (archer.Y + 8f > r.Floor - up + 10f - 2f) return true;
        }
        return false;
    }

    /// <summary>A beam from <paramref name="at"/>, to both sides or one, that burns from frame <paramref name="from"/> on. It does not wrap.</summary>
    internal void Add(Vector2 at, Vector2 way, bool both, int from) => beams.Add(new Beam { At = at, Way = way, Both = both, From = from });

    internal bool Kills(Vector2 archer, bool ducking, int t)
    {
        if (Rooted(archer, t)) return true;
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
