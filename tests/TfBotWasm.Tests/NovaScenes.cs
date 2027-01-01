using System;
using System.Collections.Generic;

namespace TF.Bots.Core;

/// <summary>Made-up matches for Nova: a map of blocks, an archer that follows the buttons roughly, enemies and arrows
/// that move, a miasma that closes in. The same seed gives the same frames to any Nova.</summary>
internal sealed class NovaScenes
{
    internal struct Flight { public ArrowKind Kind; public Vector2 At, Speed; public bool Flying, Lit; }

    ulong s;
    internal readonly bool[,] Solid = new bool[32, 24];
    internal readonly List<Flight> Arrows = new();
    internal readonly Vector2[] Foes; internal readonly bool[] FoeArmed, FoeAlive;
    readonly Vector2[] foeSpeed;
    internal Vector2 Pos, Speed; internal int DodgeLeft, Cooling, Quiver, Frame; internal bool Ground;
    internal float Miasma;

    internal NovaScenes(ulong seed, int foes)
    {
        s = seed; Foes = new Vector2[foes]; foeSpeed = new Vector2[foes]; FoeArmed = new bool[foes]; FoeAlive = new bool[foes];
        for (int k = 0; k < 14; k++) { int x = Int(32), y = Int(24), w = 2 + Int(6); for (int i = 0; i < w; i++) Solid[(x + i) % 32, y] = true; }
        Pos = Free();
        for (int f = 0; f < foes; f++) { Foes[f] = Free(); FoeAlive[f] = true; FoeArmed[f] = f % 2 == 0; }
        Quiver = 3;
    }

    int Int(int n) { s += 0x9E3779B97F4A7C15UL; ulong z = s; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL; return (int)((z ^ (z >> 31)) % (ulong)n); }
    float Part() => Int(1 << 20) / (float)(1 << 20);
    bool At(float x, float y) => Solid[Math.Clamp((int)(x / 10f), 0, 31), Math.Clamp((int)(y / 10f), 0, 23)];
    Vector2 Free() { while (true) { var p = new Vector2(Part() * 320f, Part() * 240f); if (!At(p.X, p.Y)) return p; } }
    static float Wrap(float v, float span) { if (v < 0f) v += span; if (v >= span) v -= span; return v; }

    /// <summary>One frame after the buttons; what the archer did does not need to be the game's rules, only the same for both.</summary>
    internal void Next(int moveX, int moveY, bool jump, bool dodge, bool shoot)
    {
        Frame++;
        if (DodgeLeft > 0) { DodgeLeft--; Speed *= 0.85f; if (DodgeLeft == 0) Cooling = 25; }
        else
        {
            if (Cooling > 0) Cooling--;
            if (dodge && Cooling == 0) { DodgeLeft = 20; Speed = new Vector2(moveX * 4f, moveY * 4f); }
            else Speed = new Vector2(Speed.X * 0.8f + moveX * 0.3f, jump && Ground ? -3.2f : Math.Min(2.8f, Speed.Y + 0.3f));
        }
        float nx = Wrap(Pos.X + Speed.X, 320f), ny = Wrap(Pos.Y + Speed.Y, 240f);
        if (At(nx, Pos.Y)) Speed.X = 0f; else Pos.X = nx;
        Ground = At(Pos.X, Wrap(Pos.Y + 8f, 240f)) && Speed.Y >= 0f;
        if (At(Pos.X, ny) || Ground) Speed.Y = 0f; else Pos.Y = ny;
        for (int f = 0; f < Foes.Length; f++)
        {
            if (Int(20) == 0) foeSpeed[f] = new Vector2((Part() - 0.5f) * 4f, (Part() - 0.5f) * 4f);
            Foes[f] = new Vector2(Wrap(Foes[f].X + foeSpeed[f].X, 320f), Wrap(Foes[f].Y + foeSpeed[f].Y, 240f));
            if (Int(200) == 0) FoeArmed[f] = !FoeArmed[f];
            if (Int(900) == 0) FoeAlive[f] = !FoeAlive[f];
        }
        if (shoot && Quiver > 0 && Int(3) > 0) Quiver--;
        if (Int(150) == 0) Quiver = Int(5);
        for (int k = Arrows.Count - 1; k >= 0; k--)
        {
            var a = Arrows[k];
            if (a.Flying) { a.At = new Vector2(Wrap(a.At.X + a.Speed.X, 320f), Wrap(a.At.Y + a.Speed.Y, 240f)); if (At(a.At.X, a.At.Y) || Int(80) == 0) { a.Flying = false; a.Lit = a.Kind is ArrowKind.Bomb or ArrowKind.SuperBomb; } }
            else if (Int(100) == 0) { Arrows.RemoveAt(k); continue; }
            Arrows[k] = a;
        }
        if (Arrows.Count < 10 && Int(25) == 0)
        {
            var from = Foes[Int(Foes.Length)]; float angle = Int(8) * (float)Math.PI / 4f;
            Arrows.Add(new Flight { Kind = (ArrowKind)Int(11), At = from, Speed = new Vector2((float)Math.Cos(angle) * 4f, (float)Math.Sin(angle) * 4f), Flying = true });
        }
        Miasma = Frame < 900 ? 0f : Math.Min(110f, (Frame - 900) * 0.2f);
    }

    internal static bool Collectible(ArrowKind k) => k is not (ArrowKind.Bolt or ArrowKind.Laser or ArrowKind.Bramble);

    /// <summary>FNV-1a over the buttons of a match.</summary>
    internal static ulong Hash(ulong h, int moveX, int moveY, bool jump, bool dodge, bool shoot)
    {
        foreach (int v in stackalloc[] { moveX + 1, moveY + 1, jump ? 1 : 0, dodge ? 1 : 0, shoot ? 1 : 0 }) h = (h ^ (uint)v) * 0x100000001b3UL;
        return h;
    }
}
