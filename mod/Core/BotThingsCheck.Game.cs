using System;
using System.Collections.Generic;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>Check of the arrows' and archers' rules against the game (TFBOTS_BOT_CHECK=1). Each arrow is flown beside the real one
/// by BotSpecials.Fly, the archers where they really are, and straight as well; each archer's next frame is worked out by BotSim
/// from what it was and the buttons it played. One line a kind now and then.</summary>
internal static class BotThingsCheck
{
    internal static readonly bool On = Environment.GetEnvironmentVariable("TFBOTS_BOT_CHECK") == "1";
    sealed class Beside { public Vector2 Pos, Speed, Flat, FlatSpeed; public float Counter, FlatCounter, Worst, FlatWorst; public int Bounces, Drill, TurnCd, Age; public bool Out, FlatOut; }
    static readonly Dictionary<Arrow, Beside> beside = new();
    static readonly SortedDictionary<string, (int N, int Far, float Worst, int Flat)> arrows = new(), archers = new();
    static readonly Vector2[] targets = new Vector2[4]; static Level? of; static int told;
    /// <summary>An arrow's first frames, where everything about it is settled; past this many pixels it is wrong.</summary>
    const int Follow = 40; const float Off = 4f;

    internal static bool Steady(Level level) => !level.Paused && !level.Frozen && Math.Abs(Engine.TimeMult - 1f) < 0.001f;

    internal static void Arrows(Level level)
    {
        if (!ReferenceEquals(of, level) || !Steady(level)) { of = level; beside.Clear(); if (!Steady(level)) return; }
        var world = BotWorld.For(level);
        foreach (var e in level[GameTags.Arrow])
        {
            if (e is not Arrow a) continue;
            var kind = BotSearch.KindOf(a); bool flying = ArrowPath.Flying(a) || a.State == Arrow.ArrowStates.Drilling;
            if (!beside.TryGetValue(a, out var b))
            {
                if (flying) beside[a] = new Beside { Pos = a.Position, Speed = a.Speed, Flat = a.Position, FlatSpeed = a.Speed, Counter = ArrowPath.ShootingCounter(a), FlatCounter = ArrowPath.ShootingCounter(a), Bounces = BotSearch.BouncesOf(a), Drill = BotSearch.DrillOf(a), TurnCd = BotSearch.TurnOf(a) };
                continue;
            }
            if (b.Age < 0) continue;
            int n = 0; if (BotSearch.Homes(level, a)) foreach (var p in level[GameTags.Player]) if (p is Player { Dead: false } at && at.PlayerIndex != a.PlayerIndex && n < 4) targets[n++] = at.Position + at.SeekOffset;
            b.Age++;
            if (!b.Out) b.Out = !BotSpecials.Fly(world, kind, ref b.Pos, ref b.Speed, ref b.Counter, ref b.Bounces, ref b.Drill, b.Age, targets.AsSpan(0, n), ref b.TurnCd);
            if (!b.FlatOut) b.FlatOut = !BotSim.ArrowStep(world, ref b.Flat, ref b.FlatSpeed, ref b.FlatCounter);
            if (flying) { b.Worst = Math.Max(b.Worst, ArrowPath.Distance(b.Pos, a.Position)); b.FlatWorst = Math.Max(b.FlatWorst, ArrowPath.Distance(b.Flat, a.Position)); }
            if (flying && b.Age < Follow) continue;
            if (b.Age > 3) { string name = kind.ToString(); var f = arrows.GetValueOrDefault(name); arrows[name] = (f.N + 1, f.Far + (b.Worst > Off ? 1 : 0), Math.Max(f.Worst, b.Worst), f.Flat + (b.FlatWorst > Off ? 1 : 0)); }
            b.Age = -1;
        }
        if (++told % 600 == 0) Tell();
    }

    internal static void Archer(string what, float off)
    {
        var f = archers.GetValueOrDefault(what); archers[what] = (f.N + 1, f.Far + (off > 1.5f ? 1 : 0), Math.Max(f.Worst, off), 0);
    }

    static void Tell()
    {
        foreach (var (kind, f) in arrows) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot check: flight {kind}: {f.N} arrows followed {Follow} frames, {f.Far} over {Off:0} px (worst {f.Worst:0.0}), {f.Flat} if they flew straight"));
        foreach (var (what, f) in archers) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot check: archer {what}: {f.N} frames worked out, {f.Far} over 1.5 px (worst {f.Worst:0.0})"));
    }
}

[HarmonyPatch(typeof(Level), nameof(Level.Update))]
internal static class BotFlightCheckPatch
{
    static bool Prepare() => BotThingsCheck.On;
    static void Postfix(Level __instance) { try { BotThingsCheck.Arrows(__instance); } catch (Exception e) { Console.WriteLine("[TF.Bots] bot check: flight " + e.Message); } }
}

[HarmonyPatch(typeof(Player), nameof(Player.Update))]
internal static class BotArcherCheckPatch
{
    static readonly System.Reflection.FieldInfo? played = AccessTools.Field(typeof(Player), "input");
    static bool Prepare() => BotThingsCheck.On;

    static void Prefix(Player __instance, out (SimArcher A, int State, bool Ok) __state)
    {
        __state = default;
        try
        {
            if (__instance.Dead || !BotThingsCheck.Steady(__instance.Level) || __instance.State is not (Player.PlayerStates.Normal or Player.PlayerStates.Ducking or Player.PlayerStates.Dodging or Player.PlayerStates.LedgeGrab)) return;
            __state = (BotSearch.SnapshotFull(__instance), (int)__instance.State, true);
        }
        catch (Exception e) { Console.WriteLine("[TF.Bots] bot check: archer " + e.Message); }
    }

    static void Postfix(Player __instance, (SimArcher A, int State, bool Ok) __state)
    {
        if (!__state.Ok || __instance.Dead || __instance.Level == null || __instance.State is Player.PlayerStates.Dying or Player.PlayerStates.Frozen) return;
        try
        {
            if (played?.GetValue(__instance) is not InputState i) return;
            var a = __state.A; string what = a.CageLeft > 0 ? "caged" : a.Wings ? a.Boots ? "wings and boots" : "wings" : a.Boots ? "boots" : "plain";
            BotSim.Step(BotWorld.For(__instance.Level), ref a, new SimInput { MoveX = i.MoveX, MoveY = i.MoveY, Aim = i.AimAxis, Jump = i.JumpCheck, JumpPressed = i.JumpPressed, DodgeCheck = i.DodgeCheck, DodgePressed = i.DodgePressed, Shoot = i.ShootCheck }, out _);
            BotThingsCheck.Archer(what, ArrowPath.Distance(a.Pos, __instance.Position));
        }
        catch (Exception e) { Console.WriteLine("[TF.Bots] bot check: archer " + e.Message); }
    }
}
