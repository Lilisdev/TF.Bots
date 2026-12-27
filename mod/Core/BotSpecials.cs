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
/// - Drill: a normal arrow that goes through the first solid it meets: 1.2 px a frame there, 0.05 more each frame up to 3, then
///   out at 4 px a frame for 15 frames before gravity.
/// - Bramble: flies as a normal arrow; where it sticks, a patch (a diamond of <see cref="BrambleRadius"/>
///   px around that point) from <see cref="BrambleDelay"/> frames on, deadly to any archer not dodging.
/// - Bolt: 4 px a frame, no gravity; turns toward an archer within 80 px and 30° by 1° a frame, and
///   snaps 90° toward one within 160 px and 24° of the turned direction (then every 5 frames).
/// - Feather: 6 px a frame, no gravity, turns toward an archer within 70 px and 40° by 3° a frame,
///   and wiggles sideways (0.4 px × a 30-frame sine).
/// Every other kind flies as a normal arrow (BotSim.ArrowStep). And every arrow homes: before gravity takes it, it turns toward
/// an archer it sees within 70 px and 40 degrees by 2 degrees a frame (a laser by 1), whoever shot it not included.</summary>
internal static class BotSpecials
{
    /// <summary>From where an arrow sticks to where it hurts: 8 frames of delay at the least, then 20 of growing.</summary>
    public const int BrambleGrowth = 20, BrambleDelay = 8 + BrambleGrowth, BrambleLife = 600, LaserBounces = 8;
    public const float BrambleRadius = 28f;
    /// <summary>Any arrow's homing (Arrow.UpdateSeeking), a bolt's first frames without a sharp turn, and how a drill goes through a wall.</summary>
    internal const float HomeRadius = 70f, BoltRadius = 160f, DrillStart = 0.3f, DrillMax = 3f, DrillGain = 0.05f;
    /// <summary>An angle an arrow turns by, its sine and cosine worked out once: a plan asks for them thousands of times.</summary>
    readonly struct Turn { public readonly float Cos, Sin; public Turn(float angle) { Cos = MathF.Cos(angle); Sin = MathF.Sin(angle); }
        Turn(float cos, float sin) { Cos = cos; Sin = sin; }
        public Turn Twice() => new(Cos * Cos - Sin * Sin, 2f * Sin * Cos); }
    static readonly Turn HomeTurn = new(MathF.PI / 90f), LaserTurn = new(MathF.PI / 180f), FeatherTurn = new(MathF.PI / 60f);
    /// <summary>Cosines of the angles an arrow sees within: any arrow's 40 degrees, a bolt's 30, and 24 for its sharp turn.</summary>
    static readonly float HomeCone = MathF.Cos(0.6981317f), BoltCone = MathF.Cos(MathF.PI / 6f), SnapCone = MathF.Cos(MathF.PI * 2f / 15f);

    /// <summary>How near an archer must be for an arrow of this kind to turn to it at all.</summary>
    internal static float SeekReach(ArrowKind kind) => kind == ArrowKind.Bolt ? BoltRadius : HomeRadius;
    internal const int BoltFirstTurn = 6, DrillAfter = 15;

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
                Seek(w, pos, ref speed, targets, HomeRadius, HomeCone, LaserTurn, 5f);
                var nx = new Vector2(BotWorld.WrapX(pos.X + speed.X), pos.Y);
                if (Solid(w, nx)) { nx = UpTo(w, pos, speed.X, true); speed.X = -speed.X; if (++bounces >= LaserBounces) return false; }
                var ny = new Vector2(nx.X, BotWorld.WrapY(nx.Y + speed.Y));
                if (Solid(w, ny) || speed.Y > 0f && w.ThruUnder(nx.X, nx.Y, speed.Y)) { ny = UpTo(w, nx, speed.Y, false); speed.Y = -speed.Y; if (++bounces >= LaserBounces) return false; }
                pos = ny;
                return true;
            }
            case ArrowKind.Bolt:
            {
                float sp = 4f;
                // No target within the snap's 160 px: neither turn can happen (only the cooldown runs).
                if (!AnyWithin(pos, targets, BoltRadius)) { if (turnCd > 0) turnCd--; return StraightStep(w, ref pos, speed); }
                if (Seek(w, pos, ref speed, targets, 80f, BoltCone, LaserTurn, sp)) { }
                else if (turnCd > 0) turnCd--;
                else if (Snap(w, pos, ref speed, targets, sp, true) || Snap(w, pos, ref speed, targets, sp, false)) turnCd = 5;
                return StraightStep(w, ref pos, speed);
            }
            case ArrowKind.Feather:
            {
                Seek(w, pos, ref speed, targets, HomeRadius, HomeCone, FeatherTurn, 6f);
                float len = speed.Length();
                var perp = len > 0f ? new Vector2(-speed.Y / len, speed.X / len) : default;
                float wiggle = MathF.Sin(age * 2f * MathF.PI / 30f) * 0.4f;
                return StraightStep(w, ref pos, speed + perp * wiggle);
            }
            case ArrowKind.Drill:
            {
                if (drill == 1)
                {
                    // Inside a solid, along its flight until its 6 x 6 box is out of it.
                    float l = speed.Length();
                    if (l <= 0f) return false;
                    if (l < DrillMax) { float faster = Math.Min(l + DrillGain, DrillMax); speed *= faster / l; l = faster; }
                    Seek(w, pos, ref speed, targets, HomeRadius, HomeCone, HomeTurn, l, through: true);
                    pos = new Vector2(BotWorld.WrapX(pos.X + speed.X), BotWorld.WrapY(pos.Y + speed.Y));
                    if (!w.SolidBox(pos.X - 3f, pos.Y - 3f, pos.X + 3f, pos.Y + 3f)) { drill = w.DrillsOn ? 0 : 2; speed *= 4f / l; counter = DrillAfter; }
                    return true;
                }
                if (counter > 0f) Seek(w, pos, ref speed, targets, HomeRadius, HomeCone, HomeTurn, 4f, through: drill == 0);
                if (BotSim.ArrowStep(w, ref pos, ref speed, ref counter)) return true;
                if (drill != 0) return false;
                // Up to the wall, then into it.
                float gone = speed.Length();
                var one = gone > 0f ? speed / gone : default;
                for (int k = 0; k < (int)gone && !Solid(w, new Vector2(BotWorld.WrapX(pos.X + one.X), BotWorld.WrapY(pos.Y + one.Y))); k++) pos = new Vector2(BotWorld.WrapX(pos.X + one.X), BotWorld.WrapY(pos.Y + one.Y));
                drill = 1; speed *= DrillStart;
                return gone > 0f;
            }
            default:
                if (counter > 0f) Seek(w, pos, ref speed, targets, HomeRadius, HomeCone, HomeTurn, 4f);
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

    /// <summary>As far as an arrow gets along one axis before what stops it, pixel by pixel (Actor.MoveH, MoveV): a laser bounces from there.</summary>
    static Vector2 UpTo(BotWorld w, Vector2 pos, float move, bool across)
    {
        float one = Math.Sign(move);
        for (int k = (int)Math.Abs(move); k > 0; k--)
        {
            var next = across ? new Vector2(BotWorld.WrapX(pos.X + one), pos.Y) : new Vector2(pos.X, BotWorld.WrapY(pos.Y + one));
            // Its box is 2 x 2 px: on the left and above it reaches a pixel further than its point.
            float edge = one < 0f ? 1f : 0f;
            if (w.SolidAt(across ? BotWorld.WrapX(next.X - edge) : next.X, across ? next.Y : BotWorld.WrapY(next.Y - edge)) || !across && one > 0f && w.ThruUnder(pos.X, pos.Y, 1f)) break;
            pos = next;
        }
        return pos;
    }

    static bool StraightStep(BotWorld w, ref Vector2 pos, Vector2 v)
    {
        var next = new Vector2(BotWorld.WrapX(pos.X + v.X), BotWorld.WrapY(pos.Y + v.Y));
        if (Solid(w, next) || v.Y > 0f && w.ThruUnder(next.X, pos.Y, v.Y)) return false;
        pos = next;
        return true;
    }

    static Vector2 Rel(Vector2 from, Vector2 to) => new(BotWorld.Delta(to.X - from.X, BotWorld.Width), BotWorld.Delta(to.Y - from.Y, BotWorld.Height));

    static bool AnyWithin(Vector2 pos, ReadOnlySpan<Vector2> targets, float radius)
    {
        foreach (var t in targets)
        {
            var d = Rel(pos, t);
            if (Math.Abs(d.X) <= radius && Math.Abs(d.Y) <= radius && d.Length() <= radius) return true;
        }
        return false;
    }

    /// <summary>What homes sees its target by cells (BotWorld.TilesClear); across a corner, both borders at once, it sees nobody.</summary>
    static bool Finds(BotWorld w, Vector2 from, Vector2 to, Vector2 d, float dist)
    {
        if (Math.Abs(to.X - from.X) > BotWorld.Width / 2f && Math.Abs(to.Y - from.Y) > BotWorld.Height / 2f) return false;
        return w.TilesClear(from, d) && w.OthersClear(from, d, Math.Max(1, (int)(dist / 5f)));
    }

    /// <summary>Turns <paramref name="speed"/> toward the target nearest to its heading (Arrow.FindSeekTarget) among those it sees
    /// within <paramref name="radius"/> and the cone of <paramref name="cosCone"/>, by at most <paramref name="turn"/> (straight at it
    /// when within the turn); a drill arrow sees <paramref name="through"/> the solids. Angles by dot and cross products, no atan2: the search flies a
    /// seeking shot again in every pair.</summary>
    static bool Seek(BotWorld w, Vector2 pos, ref Vector2 speed, ReadOnlySpan<Vector2> targets, float radius, float cosCone, Turn turn, float sp, bool through = false)
    {
        // Most often nobody is near: said before anything is divided.
        var u = default(Vector2); bool any = false;
        float best = float.MaxValue, bestCos = 0f, bestCross = 0f; var bestD = default(Vector2);
        foreach (var t in targets)
        {
            var d = Rel(pos, t);
            if (Math.Abs(d.X) > radius || Math.Abs(d.Y) > radius) continue;
            float dist = d.Length();
            if (!(dist <= radius) || dist <= 0f) continue;
            if (!any)
            {
                float len = speed.Length();
                if (len <= 0f) return false;
                u = speed / len; any = true;
            }
            float c = (u.X * d.X + u.Y * d.Y) / dist;
            if (c < cosCone || (best < float.MaxValue && c <= bestCos) || (!through && !Finds(w, pos, t, d, dist))) continue;
            best = dist; bestCos = c; bestCross = u.X * d.Y - u.Y * d.X; bestD = d;
        }
        if (best == float.MaxValue) return false;
        if (w.SeekTurn > 1f) turn = turn.Twice();
        if (bestCos >= turn.Cos) { speed = bestD * (sp / best); return true; }
        float s = bestCross >= 0f ? turn.Sin : -turn.Sin, co = turn.Cos;
        speed = new Vector2(u.X * co - u.Y * s, u.X * s + u.Y * co) * sp;
        return true;
    }

    /// <summary>Room for a bolt that turns sharply: a box of 6 px every 3 px of the way meets no solid, but for its two ends
    /// (BoltArrow.SightCheckTarget).</summary>
    static bool Fits(BotWorld w, Vector2 from, Vector2 d, float dist)
    {
        var step = d * (3f / dist);
        for (int i = 2, last = (int)(dist / 3f) - 1; i < last; i++)
        {
            float x = BotWorld.WrapX(from.X + step.X * i), y = BotWorld.WrapY(from.Y + step.Y * i);
            if (w.SolidBox(x - 3f, y - 3f, x + 3f, y + 3f)) return false;
        }
        return true;
    }

    /// <summary>Snaps <paramref name="speed"/> straight at the first target within 160 px and 24° of
    /// its heading turned 90° one way, 10 px away at least and in sight (<paramref name="plus"/>: +90°, y down) or the other.</summary>
    static bool Snap(BotWorld w, Vector2 pos, ref Vector2 speed, ReadOnlySpan<Vector2> targets, float sp, bool plus)
    {
        float len = speed.Length();
        if (len <= 0f) return false;
        var u = plus ? new Vector2(-speed.Y / len, speed.X / len) : new Vector2(speed.Y / len, -speed.X / len);
        foreach (var t in targets)
        {
            var d = Rel(pos, t);
            float dist = d.Length();
            if (dist > BoltRadius || dist < 10f || (u.X * d.X + u.Y * d.Y) / dist < SnapCone || !Finds(w, pos, t, d, dist) || !Fits(w, pos, d, dist)) continue;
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
