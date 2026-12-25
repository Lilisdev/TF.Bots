using System;
using System.Collections.Generic;
using HarmonyLib;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>Check of the blocks' and dangers' predictions against the game (TFBOTS_BOT_CHECK=1): twice a second the level is
/// read, and <see cref="After"/> frames later each moving thing is looked for among the boxes predicted for that frame. One line
/// a kind in the console now and then: how many were compared, the worst distance in pixels, and those over 3.</summary>
[HarmonyPatch(typeof(Level), nameof(Level.Update))]
internal static class BotDecorCheck
{
    static readonly bool on = Environment.GetEnvironmentVariable("TFBOTS_BOT_CHECK") == "1";
    const int After = 20;
    static readonly BotHazards hazards = new(); static readonly BotBoxes blocks = new();
    static Level? of; static float readAt; static bool pending;
    static readonly Dictionary<string, (int n, int far, float worst)> found = new(); static int told;
    static readonly HashSet<Entity> there = new();

    static void Postfix(Level __instance)
    {
        if (!on) return;
        try { Run(__instance); }
        catch (Exception e) { Console.WriteLine("[TF.Bots] bot check: decor " + e.Message); }
    }

    static IEnumerable<Entity> Things(Level level)
    {
        foreach (var e in level[GameTags.Solid]) if (e is MovingPlatform or ShiftBlock or SensorBlock) yield return e;
        foreach (var e in level[GameTags.PlayerCollider]) if (e is Spikeball or Orb || e is Icicle ice && BotHazards.Falls(ice)) yield return e;
        foreach (var e in level[GameTags.LightSource]) if (e is Lava { Collidable: true }) yield return e;
    }

    /// <summary>Where a body that blows up was said to be, 50, 30 and 10 frames before.</summary>
    static readonly Dictionary<PlayerCorpse, List<(int left, float at, Microsoft.Xna.Framework.Vector2 where)>> bodies = new();
    static void Bodies(Level level)
    {
        if (!ReferenceEquals(of, level)) bodies.Clear();
        foreach (var e in level[GameTags.Corpse])
            if (e is PlayerCorpse body && BotHazards.BodyBlast(level, BotWorld.For(level), body, out var where) is (50 or 30 or 10) and var left)
            {
                if (!bodies.TryGetValue(body, out var said)) bodies[body] = said = new();
                said.Add((left, level.FrameCounter, where));
            }
    }
    internal static void Exploded(PlayerCorpse body)
    {
        if (!on || body.Level is not { } level || !bodies.Remove(body, out var said)) return;
        foreach (var (left, at, where) in said)
            Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot check: body {left} frames ahead: {WrapMath.WrapDistance(where, body.Position):0.0} px away, {level.FrameCounter - at - left:0} frames late"));
    }

    static void Run(Level level)
    {
        Bodies(level);
        if (level.Paused || level.Frozen || Engine.TimeMult != 1f || !ReferenceEquals(of, level)) { of = level; pending = false; if (level.Paused || level.Frozen || Engine.TimeMult != 1f) return; }
        float since = level.FrameCounter - readAt;
        if (pending && since == After) { Compare(level); pending = false; }
        if (pending && since < After || level.FrameCounter % 30f != 0f) return;
        var world = BotWorld.For(level); world.MoversInto(blocks);
        hazards.Read(level, world, null);
        there.Clear(); foreach (var e in Things(level)) there.Add(e);
        readAt = level.FrameCounter; pending = true;
    }

    static void Compare(Level level)
    {
        foreach (var e in Things(level))
        {
            if (!there.Contains(e) || e.Collider == null) continue;
            // Box t of what moves before the archers in an update, and of the lava, is after t + 1 updates; of the rest, after t.
            var boxes = e is Solid ? blocks : hazards.Boxes; int t = e is Solid or Spikeball ? After : After - 1;
            float best = 999f;
            for (int m = 0; m < boxes.Count; m++)
            {
                float d = e switch
                {
                    Lava { Side: Lava.LavaSide.Bottom } => Math.Abs(boxes.Top(m, t) - e.Y), Lava { Side: Lava.LavaSide.Top } => Math.Abs(boxes.Bottom(m, t) - e.Y),
                    Lava { Side: Lava.LavaSide.Left } => Math.Abs(boxes.Right(m, t) - e.X), Lava => Math.Abs(boxes.Left(m, t) - e.X),
                    _ => Math.Max(Math.Abs(boxes.Left(m, t) - e.Collider.AbsoluteLeft), Math.Abs(boxes.Top(m, t) - e.Collider.AbsoluteTop)),
                };
                best = Math.Min(best, d);
            }
            var f = found.GetValueOrDefault(e.GetType().Name);
            found[e.GetType().Name] = (f.n + 1, f.far + (best > 3f ? 1 : 0), Math.Max(f.worst, best));
        }
        if (++told % 20 != 0) return;
        foreach (var (kind, f) in found) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot check: decor {kind} {After} frames ahead: {f.n} compared, {f.far} over 3 px, worst {f.worst:0.0} px"));
    }
}

[HarmonyPatch(typeof(Player), nameof(Player.Die), new[] { typeof(DeathCause), typeof(int), typeof(bool), typeof(bool) })]
internal static class BotGuardDeath
{
    static void Prefix(Player __instance, DeathCause deathCause)
    {
        if (__instance.Dead) return;
        // Empty unless NeuralBot records (TFBOTS_BOT_CHECK=1).
        var ring = NeuralBot.Rings[__instance.PlayerIndex];
        if (ring.Count == 0) return;
        Console.WriteLine(FormattableString.Invariant($"[TF.Bots] trace death {deathCause} at {__instance.X:0.00},{__instance.Y:0.00} {__instance.State}"));
        for (int k = Math.Max(0, ring.Count - 30); k < ring.Count; k++) Console.WriteLine("[TF.Bots] trace " + ring[k]);
        ring.Clear();
    }
}

[HarmonyPatch(typeof(PlayerCorpse), "Explode")]
internal static class BotBodyCheck
{
    static void Prefix(PlayerCorpse __instance) => BotDecorCheck.Exploded(__instance);
}
