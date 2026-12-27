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
    sealed class Beside { public Vector2 Pos, Speed, Flat, FlatSpeed; public float Counter, FlatCounter, Worst, FlatWorst; public int Bounces, Drill, TurnCd, Age; public float Travel; public string From = ""; public bool Out, FlatOut; }
    static readonly Dictionary<Arrow, Beside> beside = new();
    static readonly SortedDictionary<string, (int N, int Far, float Worst, int Flat)> arrows = new(), archers = new();
    static readonly Vector2[] targets = new Vector2[4]; static Level? of; static int told, lost;
    /// <summary>An arrow's first frames, where everything about it is settled; past this many pixels it is wrong.</summary>
    const int Follow = 40; const float Off = 4f;

    /// <summary>The rules count in whole frames; a step this near to one adds less than a pixel in the frames followed.</summary>
    internal static bool Steady(Level level) => !level.Paused && !level.Frozen && Math.Abs(Engine.TimeMult - 1f) <= 0.02f;
    static int steady, all;

    internal static void Arrows(Level level)
    {
        if (!level.Paused && !level.Frozen) { all++; if (Steady(level)) steady++; }
        if (++told % 900 == 0) Tell();
        if (!ReferenceEquals(of, level) || !Steady(level)) { of = level; beside.Clear(); if (!Steady(level)) return; }
        var world = BotWorld.For(level);
        foreach (var e in level[GameTags.Arrow])
        {
            if (e is not Arrow a) continue;
            var kind = BotSearch.KindOf(a); bool flying = ArrowPath.Flying(a) || a.State == Arrow.ArrowStates.Drilling;
            // The game uses its arrows again: one that has flown less than before is another.
            if (!beside.TryGetValue(a, out var b) || a.TravelFrames < b.Travel)
            {
                if (flying) beside[a] = new Beside { Pos = a.Position, Speed = a.Speed, Flat = a.Position, FlatSpeed = a.Speed, Counter = ArrowPath.ShootingCounter(a), FlatCounter = ArrowPath.ShootingCounter(a), Bounces = BotSearch.BouncesOf(a), Drill = BotSearch.DrillOf(a), TurnCd = BotSearch.TurnOf(a), Travel = a.TravelFrames, From = FormattableString.Invariant($"{a.X:0},{a.Y:0} speed {a.Speed.X:0.00},{a.Speed.Y:0.00}") }; else beside.Remove(a);
                continue;
            }
            b.Travel = a.TravelFrames;
            if (b.Age < 0) continue;
            int n = 0; if (BotSearch.Homes(level, a)) foreach (var p in level[GameTags.Player]) if (p is Player { Dead: false } at && at.PlayerIndex != a.PlayerIndex && n < 4) targets[n++] = at.Position + at.SeekOffset;
            b.Age++;
            if (!b.Out) b.Out = !BotSpecials.Fly(world, kind, ref b.Pos, ref b.Speed, ref b.Counter, ref b.Bounces, ref b.Drill, b.Age, targets.AsSpan(0, n), ref b.TurnCd);
            if (!b.FlatOut) b.FlatOut = !BotSim.ArrowStep(world, ref b.Flat, ref b.FlatSpeed, ref b.FlatCounter);
            if (flying && b.Worst <= Off && ArrowPath.Distance(b.Pos, a.Position) > Off && lost++ < 30)
                Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot check: miss {kind} from {b.From}, after {b.Age} frames: game {a.X:0},{a.Y:0} speed {a.Speed.X:0.00},{a.Speed.Y:0.00} {a.State}, model {b.Pos.X:0},{b.Pos.Y:0} speed {b.Speed.X:0.00},{b.Speed.Y:0.00}{(b.Out ? " stuck" : "")}; archers {string.Join(" ", System.Linq.Enumerable.Select(targets.AsSpan(0, n).ToArray(), t => $"{t.X:0},{t.Y:0}"))}"));
            if (flying) { b.Worst = Math.Max(b.Worst, ArrowPath.Distance(b.Pos, a.Position)); b.FlatWorst = Math.Max(b.FlatWorst, ArrowPath.Distance(b.Flat, a.Position)); }
            if (flying && b.Age < Follow) continue;
            if (b.Age > 3) { string name = kind.ToString(); var f = arrows.GetValueOrDefault(name); arrows[name] = (f.N + 1, f.Far + (b.Worst > Off ? 1 : 0), Math.Max(f.Worst, b.Worst), f.Flat + (b.FlatWorst > Off ? 1 : 0)); }
            b.Age = -1;
        }
    }

    static int shown;
    /// <summary>One frame of an archer: what it was, what it is, what was worked out.</summary>
    internal static void Archer(string what, in SimArcher was, in SimArcher worked, Player now, in InputState i)
    {
        float off = ArrowPath.Distance(worked.Pos, now.Position), fast = (worked.Speed - now.Speed).Length(); var f = archers.GetValueOrDefault(what);
        archers[what] = (f.N + 1, f.Far + (off > 1.5f ? 1 : 0), Math.Max(f.Worst, off), f.Flat + (fast > 0.25f ? 1 : 0));
        if ((off > 1.5f || fast > 0.25f) && shown++ < 60)
            Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot check: miss {what} at {was.Pos.X:0.0},{was.Pos.Y:0.0} speed {was.Speed.X:0.00},{was.Speed.Y:0.00} ground {was.OnGround} dodging {was.Dodging} ledge {was.Ledge} duck {was.Ducking} move {i.MoveX},{i.MoveY} jump {i.JumpCheck}/{i.JumpPressed} dodge {i.DodgePressed}: game {now.X:0.0},{now.Y:0.0} speed {now.Speed.X:0.00},{now.Speed.Y:0.00} {now.State}, model {worked.Pos.X:0.0},{worked.Pos.Y:0.0} speed {worked.Speed.X:0.00},{worked.Speed.Y:0.00}"));
    }

    static void Tell()
    {
        Console.WriteLine($"[TF.Bots] bot check: steps of one frame: {steady} of {all}");
        foreach (var (kind, f) in arrows) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot check: flight {kind}: {f.N} arrows followed {Follow} frames, {f.Far} over {Off:0} px (worst {f.Worst:0.0}), {f.Flat} if they flew straight"));
        foreach (var (what, f) in archers) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot check: archer {what}: {f.N} frames worked out, {f.Far} over 1.5 px (worst {f.Worst:0.0}), {f.Flat} with another speed"));
    }
}

// No Prepare() in a patch class: in a browser the patches are made before the game starts, where a choice made at start is refused.
[HarmonyPatch(typeof(Level), nameof(Level.Update))]
internal static class BotFlightCheckPatch
{
    static void Postfix(Level __instance) { if (!BotThingsCheck.On) return; try { BotThingsCheck.Arrows(__instance); } catch (Exception e) { Console.WriteLine("[TF.Bots] bot check: flight " + e.Message); } }
}

[HarmonyPatch(typeof(Player), nameof(Player.Update))]
internal static class BotArcherCheckPatch
{
    static readonly System.Reflection.FieldInfo? played = AccessTools.Field(typeof(Player), "input");

    static void Prefix(Player __instance, out (SimArcher A, int State, bool Ok) __state)
    {
        __state = default;
        if (!BotThingsCheck.On) return;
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
            BotThingsCheck.Archer(what, __state.A, a, __instance, i);
        }
        catch (Exception e) { Console.WriteLine("[TF.Bots] bot check: archer " + e.Message); }
    }
}
