using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Arrow kinds, numbered as the game's ArrowTypes (Toy is listed but never spawned).
/// docs/bot.md, "Special arrows in the arena" and "Special arrows in the search".</summary>
internal enum ArrowKind { Normal, Bomb, SuperBomb, Laser, Bramble, Drill, Bolt, Toy, Feather, Trigger, Prism }

/// <summary>The special arrows' flight and bramble rules, shared by Bot.Arena's arena (Specials
/// forwards to them; its header lists what is modelled and approximated) and the search
/// (BotSearch.ModelsSpecials), as BotBlast shares the bombs' blasts:
/// - Laser: 5 px a frame, no gravity, bounces off solid tiles (per axis) <see cref="LaserBounces"/> times, then sticks.
/// - Drill: a normal arrow that goes through the first solid it meets (3 px a frame inside it).
/// - Bramble: flies as a normal arrow; where it sticks, a patch (a diamond of <see cref="BrambleRadius"/>
///   px around that point) from <see cref="BrambleDelay"/> frames on, deadly to any archer not dodging.
/// - Bolt: 4 px a frame, no gravity; turns toward an archer within 80 px and 30° by 1° a frame, and
///   snaps 90° toward one within 160 px and 24° of the turned direction (then every 5 frames).
/// - Feather: 6 px a frame, no gravity, turns toward an archer within 70 px and 40° by 3° a frame,
///   and wiggles sideways (0.4 px × a 30-frame sine).
/// Every other kind flies as a normal arrow (BotSim.ArrowStep).</summary>
internal static class BotSpecials
{
    public const int BrambleDelay = 8, BrambleLife = 600, LaserBounces = 8;
    public const float BrambleRadius = 28f;

    /// <summary>A shot of kind <paramref name="k"/> along <paramref name="dir"/> (unit): its speed.</summary>
    public static Vector2 ShotSpeed(ArrowKind k, Vector2 dir) => dir * (k switch { ArrowKind.Laser => 5f, ArrowKind.Feather => 6f, _ => 4f });

    static bool Solid(BotWorld w, Vector2 p) => w.SolidAt(p.X, p.Y);

    /// <summary>One frame of a flying arrow of any kind; <paramref name="targets"/> are the archers it
    /// may seek (bolt, feather). <paramref name="bounces"/>: a laser's bounces so far;
    /// <paramref name="drill"/>: a drill's state (0 not yet, 1 inside a solid, 2 done). Returns false
    /// once it sticks (pos stays where it was).</summary>
    public static bool Fly(BotWorld w, ArrowKind kind, ref Vector2 pos, ref Vector2 speed, ref float counter, ref int bounces, ref int drill, int age, ReadOnlySpan<Vector2> targets, ref int turnCd)
    {
        switch (kind)
        {
            case ArrowKind.Laser:
            {
                var nx = new Vector2(BotWorld.WrapX(pos.X + speed.X), pos.Y);
                if (Solid(w, nx)) { speed.X = -speed.X; if (++bounces >= LaserBounces) return false; nx = pos; }
                var ny = new Vector2(nx.X, BotWorld.WrapY(nx.Y + speed.Y));
                if (Solid(w, ny)) { speed.Y = -speed.Y; if (++bounces >= LaserBounces) return false; ny = nx; }
                pos = ny;
                return true;
            }
            case ArrowKind.Bolt:
            {
                float sp = 4f;
                // No target within the snap's 160 px: neither turn can happen (only the cooldown runs).
                if (!AnyWithin(pos, targets, 160f)) { if (turnCd > 0) turnCd--; return StraightStep(w, ref pos, speed); }
                if (Seek(pos, ref speed, targets, 80f, MathF.PI / 6f, MathF.PI / 180f, sp)) { }
                else if (turnCd > 0) turnCd--;
                else if (Snap(pos, ref speed, targets, sp, true) || Snap(pos, ref speed, targets, sp, false)) turnCd = 5;
                return StraightStep(w, ref pos, speed);
            }
            case ArrowKind.Feather:
            {
                if (AnyWithin(pos, targets, 70f)) Seek(pos, ref speed, targets, 70f, 0.6981317f, MathF.PI / 60f, 6f);
                float len = speed.Length();
                var perp = len > 0f ? new Vector2(-speed.Y / len, speed.X / len) : default;
                float wiggle = MathF.Sin(age * 2f * MathF.PI / 30f) * 0.4f;
                return StraightStep(w, ref pos, speed + perp * wiggle);
            }
            case ArrowKind.Drill:
            {
                if (drill == 1)
                {
                    // Inside a solid: 3 px a frame along its flight until out of it.
                    float l = speed.Length();
                    var d = l > 0f ? speed * (3f / l) : default;
                    pos = new Vector2(BotWorld.WrapX(pos.X + d.X), BotWorld.WrapY(pos.Y + d.Y));
                    if (!Solid(w, pos)) drill = 2;
                    return true;
                }
                var keep = pos; var ks = speed; float kc = counter;
                if (BotSim.ArrowStep(w, ref pos, ref speed, ref counter)) return true;
                if (drill == 0 && counter > 0f) { drill = 1; pos = keep; speed = ks; counter = kc; return Fly(w, kind, ref pos, ref speed, ref counter, ref bounces, ref drill, age, targets, ref turnCd); }
                return false;
            }
            default:
                return BotSim.ArrowStep(w, ref pos, ref speed, ref counter);
        }
    }

    /// <summary>A flying arrow's centres for the next <paramref name="frames"/> frames into
    /// <paramref name="into"/> (cleared; fewer when it sticks), by <see cref="Fly"/> with fixed
    /// seek <paramref name="targets"/> (the archers where they are now: approximated).
    /// <paramref name="age"/>: frames it has flown. Returns true when it stuck within the frames.</summary>
    public static bool Predict(BotWorld w, ArrowKind kind, Vector2 pos, Vector2 speed, float counter, int bounces, int drill, int age, int turnCd, ReadOnlySpan<Vector2> targets, int frames, List<Vector2> into)
    {
        into.Clear();
        int keep = w.T; bool stuck = false;
        for (int t = 0; t < frames && !stuck; t++)
        {
            w.T = t;
            stuck = !Fly(w, kind, ref pos, ref speed, ref counter, ref bounces, ref drill, age + t + 1, targets, ref turnCd);
            if (!stuck) into.Add(pos);
        }
        w.T = keep;
        return stuck;
    }

    /// <summary>A seeking arrow (bolt, feather) against one archer that follows <paramref name="track"/>
    /// (its centre after its move at each frame: the arena flies arrows after the archers): the
    /// arrow's centres into <paramref name="into"/> frame by frame. <paramref name="age"/>: frames
    /// it has flown. Returns the frames it flew (fewer than the track's when it sticks). The search
    /// flies the bolt and feather shots of each pair by it (BotSearch.SeekingShot). <paramref name="from"/>: the track's first
    /// frame of the horizon (where the blocks are).</summary>
    public static int Track(BotWorld w, ArrowKind kind, Vector2 pos, Vector2 speed, float counter, int age, int turnCd, ReadOnlySpan<Vector2> track, Span<Vector2> into, int from = 0)
    {
        int bounces = 0, drill = 0, keep = w.T, flew = 0;
        for (; flew < track.Length; flew++)
        {
            w.T = from + flew;
            if (!Fly(w, kind, ref pos, ref speed, ref counter, ref bounces, ref drill, age + flew + 1, track.Slice(flew, 1), ref turnCd)) break;
            into[flew] = pos;
        }
        w.T = keep;
        return flew;
    }

    static bool StraightStep(BotWorld w, ref Vector2 pos, Vector2 v)
    {
        var next = new Vector2(BotWorld.WrapX(pos.X + v.X), BotWorld.WrapY(pos.Y + v.Y));
        if (Solid(w, next)) return false;
        pos = next;
        return true;
    }

    static Vector2 Rel(Vector2 from, Vector2 to) => new(BotWorld.Delta(to.X - from.X, BotWorld.Width), BotWorld.Delta(to.Y - from.Y, BotWorld.Height));

    static bool AnyWithin(Vector2 pos, ReadOnlySpan<Vector2> targets, float radius)
    {
        foreach (var t in targets) if (Rel(pos, t).Length() <= radius) return true;
        return false;
    }

    /// <summary>Turns <paramref name="speed"/> toward the nearest target within <paramref name="radius"/>
    /// and <paramref name="cone"/> of its heading, by at most <paramref name="turn"/> (straight at it
    /// when within the turn). Angles by dot and cross products, no atan2: the search flies a
    /// seeking shot again in every pair.</summary>
    static bool Seek(Vector2 pos, ref Vector2 speed, ReadOnlySpan<Vector2> targets, float radius, float cone, float turn, float sp)
    {
        float len = speed.Length();
        if (len <= 0f) return false;
        var u = speed / len;
        float cosCone = MathF.Cos(cone), best = float.MaxValue, bestCos = 0f, bestCross = 0f; var bestD = default(Vector2);
        foreach (var t in targets)
        {
            var d = Rel(pos, t);
            float dist = d.Length();
            if (dist > radius || dist <= 0f || dist >= best) continue;
            float c = (u.X * d.X + u.Y * d.Y) / dist;
            if (c < cosCone) continue;
            best = dist; bestCos = c; bestCross = u.X * d.Y - u.Y * d.X; bestD = d;
        }
        if (best == float.MaxValue) return false;
        if (bestCos >= MathF.Cos(turn)) { speed = bestD * (sp / best); return true; }
        float s = bestCross >= 0f ? MathF.Sin(turn) : -MathF.Sin(turn), co = MathF.Cos(turn);
        speed = new Vector2(u.X * co - u.Y * s, u.X * s + u.Y * co) * sp;
        return true;
    }

    /// <summary>Snaps <paramref name="speed"/> straight at the first target within 160 px and 24° of
    /// its heading turned 90° one way (<paramref name="plus"/>: +90°, y down) or the other.</summary>
    static bool Snap(Vector2 pos, ref Vector2 speed, ReadOnlySpan<Vector2> targets, float sp, bool plus)
    {
        float len = speed.Length();
        if (len <= 0f) return false;
        var u = plus ? new Vector2(-speed.Y / len, speed.X / len) : new Vector2(speed.Y / len, -speed.X / len);
        float cosMax = MathF.Cos(MathF.PI * 2f / 15f);
        foreach (var t in targets)
        {
            var d = Rel(pos, t);
            float dist = d.Length();
            if (dist > 160f || dist <= 0f || (u.X * d.X + u.Y * d.Y) / dist < cosMax) continue;
            speed = d * (sp / dist);
            return true;
        }
        return false;
    }

    /// <summary>An archer's centre in a bramble patch of <paramref name="radius"/> grown around <paramref name="centre"/>.</summary>
    public static bool InBrambles(Vector2 centre, Vector2 archer, float radius = BrambleRadius)
    {
        var d = Rel(centre, archer);
        return Math.Abs(d.X) + Math.Abs(d.Y) <= radius;
    }
}
