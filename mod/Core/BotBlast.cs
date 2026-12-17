using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>The blast a shot or a lit arrow makes: none (a normal arrow), a bomb's, a super bomb's.</summary>
internal enum BlastKind : byte { None, Bomb, Super }

/// <summary>Bomb blasts (TowerFall's Explosion, re-derived from its behaviour): a bomb arrow goes
/// off <see cref="BombFuse"/> frames after it was shot, wherever it is; the blast kills every
/// archer, dodging or not, with a corner of its body within <see cref="Kill"/> px of the centre
/// and no solid tile on the line (sampled every 4 px); a super bomb's blast is a cross: within
/// <see cref="SuperAxis"/> px of the centre on one axis and <see cref="SuperKill"/> px away at
/// most. Pushes reach <see cref="Push"/> (<see cref="SuperPush"/>) px. Shared by Bot.Arena's
/// arena (Specials) and the search (BotSearch.ModelsBlasts).</summary>
internal static class BotBlast
{
    public const int BombFuse = 50;
    public const float Kill = 35f, Push = 45f, SuperKill = 55f, SuperPush = 75f, SuperAxis = 15f;
    /// <summary>The game's blast centre is this many pixels behind the arrow's tip, along its
    /// flight (BombArrow.Explode; the arena blasts at the tip).</summary>
    public const float GameBackPx = 10f;
    /// <summary>A blast after the search's horizon: the archer is taken to get this many pixels
    /// a frame farther from the centre between the horizon's last frame and the blast (a run from
    /// standing covers ~24 px in 21 frames).</summary>
    public const float EscapePxPerFrame = 1f;

    static bool Solid(BotWorld w, Vector2 p) => w.SolidTile((int)Math.Floor(p.X / BotWorld.Cell), (int)Math.Floor(p.Y / BotWorld.Cell));
    static Vector2 Rel(Vector2 from, Vector2 to) => new(BotWorld.Delta(to.X - from.X, BotWorld.Width), BotWorld.Delta(to.Y - from.Y, BotWorld.Height));

    /// <summary>A blast at <paramref name="centre"/> kills an archer at <paramref name="archer"/>
    /// (dodging or not), checking the body's four corners as the game does.</summary>
    public static bool Kills(BotWorld w, Vector2 centre, Vector2 archer, bool super, bool ducking = false) =>
        Reaches(w, centre, archer, super, ducking, super ? SuperKill : Kill);

    public static bool Pushes(BotWorld w, Vector2 centre, Vector2 archer, bool super, bool ducking = false) =>
        Reaches(w, centre, archer, super, ducking, super ? SuperPush : Push);

    /// <summary>A blast <paramref name="framesLeft"/> frames after the archer was at
    /// <paramref name="archer"/> still kills it: the archer moved <see cref="EscapePxPerFrame"/>
    /// a frame straight away from the centre (sideways when on it) by then.</summary>
    public static bool KillsLate(BotWorld w, Vector2 centre, Vector2 archer, bool super, bool ducking, int framesLeft)
    {
        if (framesLeft > 0)
        {
            var d = Rel(centre, archer);
            float l = d.Length();
            var away = l > 0.5f ? d / l : new Vector2(1f, 0f);
            archer = new Vector2(BotWorld.WrapX(archer.X + away.X * EscapePxPerFrame * framesLeft), BotWorld.WrapY(archer.Y + away.Y * EscapePxPerFrame * framesLeft));
        }
        return Reaches(w, centre, archer, super, ducking, super ? SuperKill : Kill);
    }

    /// <summary>The game's blast centre for an arrow at <paramref name="tip"/> flying along
    /// <paramref name="heading"/>: <paramref name="backPx"/> behind the tip, floored, or the tip when that
    /// point is in a solid.</summary>
    public static Vector2 Centre(BotWorld w, Vector2 tip, Vector2 heading, float backPx)
    {
        if (backPx <= 0f) return tip;
        float l = heading.Length();
        if (l <= 0f) return tip;
        var at = new Vector2(BotWorld.WrapX((float)Math.Floor(tip.X - heading.X / l * backPx)), BotWorld.WrapY((float)Math.Floor(tip.Y - heading.Y / l * backPx)));
        return Solid(w, at) ? tip : at;
    }

    /// <summary>An archer at <paramref name="archer"/> may be in reach of a blast at
    /// <paramref name="centre"/>: a cheap distance bound (the body's corners are within 9 px of
    /// its centre) before <see cref="Kills"/> / <see cref="KillsLate"/> (escaping only adds distance).</summary>
    public static bool Near(Vector2 centre, Vector2 archer, bool super)
    {
        float reach = (super ? SuperKill : Kill) + 9f, dx = BotWorld.Delta(archer.X - centre.X, BotWorld.Width), dy = BotWorld.Delta(archer.Y - centre.Y, BotWorld.Height);
        return dx * dx + dy * dy <= reach * reach;
    }

    static bool Reaches(BotWorld w, Vector2 centre, Vector2 archer, bool super, bool ducking, float radius)
    {
        float top = ducking ? 2f : -6f, bottom = 7f;
        Span<Vector2> corners = stackalloc Vector2[4] { new(-4f, top), new(3f, top), new(-4f, bottom), new(3f, bottom) };
        foreach (var c in corners)
        {
            var at = archer + c;
            var d = Rel(centre, at);
            if (super && Math.Abs(d.X) > SuperAxis && Math.Abs(d.Y) > SuperAxis) continue;
            if (d.LengthSquared() > radius * radius) continue;
            if (LineClear(w, centre, d)) return true;
        }
        return false;
    }

    static bool LineClear(BotWorld w, Vector2 from, Vector2 d)
    {
        int n = Math.Max(1, (int)(d.Length() / 4f));
        for (int i = 1; i < n; i++)
            if (Solid(w, new Vector2(BotWorld.WrapX(from.X + d.X * i / n), BotWorld.WrapY(from.Y + d.Y * i / n)))) return false;
        return true;
    }
}
