using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of ArrowPath: paths of the running level's arrows.</summary>
internal static partial class ArrowPath
{
    static readonly FieldInfo? shootingCounter = typeof(Arrow).GetField("shootingCounter", BindingFlags.Instance | BindingFlags.NonPublic);

    internal static bool Flying(Arrow arrow) =>
        arrow.State == Arrow.ArrowStates.Shooting || arrow.State == Arrow.ArrowStates.Gravity;

    /// <summary>The frames of straight flight left (the game's shooting counter; 0 once gravity took over).</summary>
    internal static float ShootingCounter(Arrow arrow) =>
        arrow.State == Arrow.ArrowStates.Shooting && shootingCounter?.GetValue(arrow) is Counter c ? c.Value : 0f;

    /// <summary>Predicted centre positions for the next game updates 1..frames (fewer if it hits a
    /// solid). Each update moves by TimeMult (1 at 60 updates/s; 0.25 at 240/s).</summary>
    internal static List<Vector2> Predict(Level level, Arrow arrow, int frames = Horizon, float tm = 0f, List<Vector2>? into = null)
    {
        bool shooting = arrow.State == Arrow.ArrowStates.Shooting;
        float counter = shooting && shootingCounter?.GetValue(arrow) is Counter c ? c.Value : 0f;
        // Arrows no player shot (enemies, traps in Quest / Dark World) have PlayerIndex -1.
        bool antiGravity = arrow.PlayerIndex >= 0 && level.Session.MatchSettings.Variants.AntiGravityArrows[arrow.PlayerIndex];
        return Predict(level, arrow.Position, arrow.Speed, shooting, counter, antiGravity, frames, tm, into);
    }

    /// <summary>An arrow about to be shot from <paramref name="from"/> at <paramref name="angle"/>
    /// (the game's StartSpeed 4 and shooting counter 25).</summary>
    internal static List<Vector2> PredictShot(Level level, int playerIndex, Vector2 from, float angle, int frames, float tm = 0f)
    {
        var speed = Calc.AngleToVector(angle, 4f);
        if (Math.Abs(speed.Y) <= 0.01f) speed.Y = 0f;
        bool antiGravity = level.Session.MatchSettings.Variants.AntiGravityArrows[playerIndex];
        return Predict(level, from, speed, true, 25f, antiGravity, frames, tm);
    }

    /// <summary>A jump-through's top within <paramref name="down"/> px under an arrow's bottom: it sticks there (BotWorld.ThruUnder).</summary>
    static bool OnThru(Level level, float x, float bottom, float down)
    {
        foreach (var e in level[GameTags.JumpThru])
            if (e.Collidable && e.Top >= bottom && e.Top < bottom + down && x + 1f > e.Left && x - 1f < e.Right) return true;
        return false;
    }

    /// <summary><paramref name="into"/>, when given, is cleared and filled instead of a new list
    /// (the search reuses one buffer).</summary>
    internal static List<Vector2> Predict(Level level, Vector2 pos, Vector2 speed, bool shooting, float counter, bool antiGravity, int frames, float tm, List<Vector2>? into = null)
    {
        if (tm <= 0f) tm = Engine.TimeMult > 0f ? Engine.TimeMult : 1f;
        var path = into ?? new List<Vector2>(frames);
        path.Clear();
        for (int f = 0; f < frames; f++)
        {
            if (shooting)
            {
                // ShootUpdate: the counter counts down first, then gravity takes over the same frame.
                if (!antiGravity)
                {
                    counter -= tm;
                    if (counter <= 0f) shooting = false;
                }
            }
            if (!shooting)
            {
                speed.X = Calc.Approach(speed.X, 0f, 0.03f * tm);
                speed.Y = Math.Min(speed.Y + 0.2f * tm, 5.5f);
            }
            var next = Wrap(pos + speed * tm);
            if (level.CollideCheck(next, GameTags.Solid) || speed.Y > 0f && OnThru(level, next.X, pos.Y + 1f, speed.Y * tm)) break;
            pos = next;
            path.Add(pos);
        }
        return path;
    }
}

/// <summary>Check of ArrowPath against the game (TFBOTS_BOT_CHECK=1): each new flying arrow's
/// predicted path is kept, then compared with where the arrow really is, frame by frame, while it
/// flies. One line per arrow in the console: frames compared and worst error in pixels.</summary>
[HarmonyPatch(typeof(Level), nameof(Level.Update))]
internal static class ArrowPathCheck
{
    static readonly bool on = Environment.GetEnvironmentVariable("TFBOTS_BOT_CHECK") == "1";
    sealed class Track { public List<Vector2> Path = new(); public int Frame; public float Worst; public bool Done; }
    static readonly Dictionary<Arrow, Track> tracks = new();
    static int reported;

    static void Postfix(Level __instance)
    {
        if (!on) return;
        try { Run(__instance); }
        catch (Exception e) { Console.WriteLine("[TF.Bots] bot check: " + e.Message); }
    }

    static void Run(Level level)
    {
        var seen = new HashSet<Arrow>();
        foreach (var entity in level[GameTags.Arrow])
        {
            if (entity is not Arrow arrow) continue;
            seen.Add(arrow);
            if (!tracks.TryGetValue(arrow, out var t))
            {
                if (!ArrowPath.Flying(arrow)) continue;
                tracks[arrow] = new Track { Path = ArrowPath.Predict(level, arrow, 120) };
                if (reported < 6) Console.WriteLine($"[TF.Bots] bot check: new arrow at {arrow.X:0.0},{arrow.Y:0.0} speed {arrow.Speed.X:0.00},{arrow.Speed.Y:0.00} {arrow.State} path {tracks[arrow].Path.Count}");
                continue;
            }
            if (t.Done) continue;
            if (!ArrowPath.Flying(arrow) || t.Frame >= t.Path.Count) { Finish(arrow, t); continue; }
            t.Worst = Math.Max(t.Worst, ArrowPath.Distance(t.Path[t.Frame], arrow.Position));
            if (reported < 6 && t.Frame % 10 == 0)
                Console.WriteLine($"[TF.Bots] bot check: f{t.Frame} predicted {t.Path[t.Frame].X:0.0},{t.Path[t.Frame].Y:0.0} real {arrow.X:0.0},{arrow.Y:0.0} speed {arrow.Speed.X:0.00},{arrow.Speed.Y:0.00} {arrow.State} tm {Engine.TimeMult:0.00}");
            t.Frame++;
        }
        foreach (var gone in new List<Arrow>(tracks.Keys))
            if (!seen.Contains(gone)) { if (!tracks[gone].Done) Finish(gone, tracks[gone]); tracks.Remove(gone); }
    }

    static void Finish(Arrow arrow, Track t)
    {
        t.Done = true;
        if (reported++ < 200)
            Console.WriteLine($"[TF.Bots] bot check: arrow {arrow.GetType().Name} {t.Frame}/{t.Path.Count} frames, worst {t.Worst:0.0} px, now {arrow.State}");
    }
}
