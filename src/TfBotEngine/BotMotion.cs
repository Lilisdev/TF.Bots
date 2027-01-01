using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Where the moving things of a level will be, by the game's own rules (re-derived): into
/// <c>path</c>, its position now, then after 1, 2... frames. The readers are in BotWorld.Game.cs (blocks) and
/// BotHazards.Game.cs (dangers).</summary>
internal static class BotMotion
{
    public static float CubeIn(float t) => t * t * t;
    public static float CubeInOut(float t) => t <= 0.5f ? 4f * t * t * t : 1f - 4f * (1f - t) * (1f - t) * (1f - t);

    public static void Constant(Vector2 pos, Vector2 speed, Span<Vector2> path)
    {
        for (int k = 0; k < path.Length; k++) { path[k] = pos; pos += speed; }
    }

    /// <summary>MovingPlatform: a rest of <paramref name="wait"/> frames, 0.4 px a frame to its target, 120 frames of rest, back.</summary>
    public static void Platform(Vector2 pos, float wait, Vector2 target, Vector2 other, Span<Vector2> path)
    {
        for (int k = 0; k < path.Length; k++)
        {
            path[k] = pos;
            if (wait > 0f) { wait -= 1f; continue; }
            var d = target - pos; float len = d.Length();
            if (len <= 0.4f) { pos = target; (target, other) = (other, target); wait = 120f; }
            else pos += d / len * 0.4f;
        }
    }

    /// <summary>ShiftBlock.States, in the game's order.</summary>
    public enum Shift { Waiting, Shaking, Moving, PostMove }

    /// <summary>ShiftBlock (the editor's CRUSHER): 170 frames still, 30 shaking, then 40 to its other place, faster and faster
    /// (the cube of the time), 10 shaking. <paramref name="to"/>: where it goes, now or next.</summary>
    public static void Crusher(Shift state, float counter, float lerp, Vector2 pos, Vector2 from, Vector2 to, Span<Vector2> path)
    {
        if (state != Shift.Moving) from = pos;
        for (int k = 0; k < path.Length; k++)
        {
            path[k] = pos;
            if (state == Shift.Moving)
            {
                lerp = Math.Min(lerp + 0.025f, 1f);
                pos = from + (to - from) * CubeIn(lerp);
                if (lerp >= 1f) { state = Shift.PostMove; counter = 10f; (from, to) = (to, from); }
                continue;
            }
            counter -= 1f;
            if (counter > 0f) continue;
            state = state == Shift.PostMove ? Shift.Waiting : state == Shift.Waiting ? Shift.Shaking : Shift.Moving;
            counter = state == Shift.Waiting ? 170f : 30f; lerp = 0f;
        }
    }

    /// <summary>SensorBlock: something moved under it (<paramref name="armed"/>: not yet); it shakes 40 frames, falls in 20
    /// (the cube of the time), stays 20 (shaking for 10), goes back up in 60. The game keeps no clock to read: on its way,
    /// where it is tells the time. <paramref name="rising"/>: it was seen going up.</summary>
    public static void Sensor(Vector2 pos, Vector2 start, Vector2 low, bool armed, float shake, bool rising, Span<Vector2> path)
    {
        float way = low.Y - start.Y, done = way > 0f ? Math.Clamp((pos.Y - start.Y) / way, 0f, 1f) : 0f;
        // Above, and not shaking: it has been back up for a while.
        if (armed || way <= 0f || (done <= 0f && shake <= 0f)) { Constant(pos, Vector2.Zero, path); return; }
        float wait = done <= 0f ? shake : done >= 1f ? Math.Max(0f, shake) + 10f : 0f;
        bool up = done >= 1f || rising;
        float left = 1f - done;
        float t = !up ? 20f * MathF.Cbrt(done) : 60f * (left <= 0.5f ? MathF.Cbrt(left / 4f) : 1f - MathF.Cbrt((1f - left) / 4f));
        for (int k = 0; k < path.Length; k++)
        {
            path[k] = pos;
            if (wait > 0f) { wait -= 1f; continue; }
            t += 1f;
            float at = up ? 1f - CubeInOut(Math.Min(t / 60f, 1f)) : CubeIn(Math.Min(t / 20f, 1f));
            pos = start + (low - start) * at;
            if (!up && t >= 20f) { up = true; t = 0f; wait = 20f; }
        }
    }

    /// <summary>Spikeball: round its pivot in 180 frames (at rate 1), slower at the top. <paramref name="turn"/>: its rotatePercent.</summary>
    public static void Spikeball(Vector2 pivot, float radius, float turn, float rate, int dir, Span<Vector2> path)
    {
        for (int k = 0; k < path.Length; k++)
        {
            float angle = (CubeInOut(turn) * 0.4f + turn * 0.6f) * MathF.PI * 2f;
            angle = dir > 0 ? angle - MathF.PI / 2f : -MathF.PI / 2f - angle;
            path[k] = pivot + new Vector2(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius);
            turn = (turn + 0.005555555f * rate) % 1f;
        }
    }

    /// <summary>A falling thing (box <paramref name="l"/>.. from its position): <paramref name="path"/> takes it after 1, 2... frames.
    /// Returns the frames before it breaks on a solid (or, with <paramref name="onThru"/>, on a jump-through), and where; the
    /// path's length at most when it is still falling after <paramref name="look"/> frames.</summary>
    public static int Fall(BotWorld w, Vector2 pos, float speed, float gravity, float max, float l, float t, float r, float b, bool onThru, int look, Span<Vector2> path, out Vector2 broke)
    {
        int keep = w.T;
        int k = 0;
        for (; k < look; k++)
        {
            speed = Math.Min(speed + gravity, max);
            float y = pos.Y + speed;
            w.T = Math.Min(k + 1, BotBoxes.Horizon - 1);
            if (w.SolidBox(pos.X + l, y + t, pos.X + r, y + b) || onThru && w.ThruCrossed(pos.X + l, pos.X + r, pos.Y + b, y + b, out _)) break;
            pos.Y = BotWorld.WrapY(y);
            if (k < path.Length) path[k] = pos;
        }
        w.T = keep; broke = pos;
        return k;
    }

    /// <summary>A ghost that keeps the way it goes: a dash slows to its fastest flight, a wall stops it (box 8 by 8).</summary>
    public static void Drift(BotWorld w, Vector2 at, Vector2 speed, Span<Vector2> path)
    {
        const float Fastest = 2.8f;
        int keep = w.T;
        for (int k = 0; k < path.Length; k++)
        {
            w.T = Math.Min(k, BotBoxes.Horizon - 1);
            float fast = speed.Length(); if (fast > Fastest) speed *= Math.Max(Fastest, fast - 0.4f) / fast;
            if (w.SolidBox(at.X + speed.X - 4f, at.Y - 4f, at.X + speed.X + 4f, at.Y + 4f)) speed.X = 0f; else at.X = BotWorld.WrapX(at.X + speed.X);
            if (w.SolidBox(at.X - 4f, at.Y + speed.Y - 4f, at.X + 4f, at.Y + speed.Y + 4f)) speed.Y = 0f; else at.Y = BotWorld.WrapY(at.Y + speed.Y);
            path[k] = at;
        }
        w.T = keep;
    }

    /// <summary>Where a body is after <paramref name="frames"/> frames: it slides, slows down and falls (its box 8 by 8, from its position
    /// down). The slip off a ledge and off another body are left out: a few pixels.</summary>
    public static Vector2 Body(BotWorld w, Vector2 at, Vector2 speed, int frames)
    {
        int keep = w.T;
        for (int k = 0; k < frames; k++)
        {
            w.T = Math.Min(k, BotBoxes.Horizon - 1);
            bool ground = Below(at.Y + 1f, out _);
            speed.X = Slow(speed.X, ground ? 0.2f : 0.02f);
            if (!ground) speed.Y = Math.Min(speed.Y + (Math.Abs(speed.Y) < 0.5f ? 0.15f : 0.3f), 2.8f);
            if (w.SolidBox(at.X + speed.X - 4f, at.Y, at.X + speed.X + 4f, at.Y + 8f)) speed.X = 0f; else at.X = BotWorld.WrapX(at.X + speed.X);
            if (ground && speed.Y >= 0f) { speed.Y = 0f; continue; }
            // A pixel at a time: it lands on the floor, not above it.
            for (float left = Math.Abs(speed.Y); left > 0f; left -= 1f)
            {
                float y = at.Y + Math.Sign(speed.Y) * Math.Min(1f, left);
                if (speed.Y > 0f ? Below(y, out _) : w.SolidBox(at.X - 4f, y, at.X + 4f, y + 8f)) { speed.Y = 0f; break; }
                at.Y = BotWorld.WrapY(y);
            }
        }
        w.T = keep; return at;

        bool Below(float y, out float top) { top = 0f; return w.SolidBox(at.X - 4f, y, at.X + 4f, y + 8f) || w.ThruCrossed(at.X - 4f, at.X + 4f, at.Y + 8f, y + 8f, out top); }
        static float Slow(float v, float by) => v > 0f ? Math.Max(0f, v - by) : Math.Min(0f, v + by);
    }

    /// <summary>One side of the lava: 0.35 px a frame to where it is going.</summary>
    public static float LavaStep(float at, float target) => at < target ? Math.Min(at + 0.35f, target) : Math.Max(at - 0.35f, target);
}
