using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using FortRise;
using HarmonyLib;
using Microsoft.Extensions.Logging;
using Monocle;
using TowerFall;

namespace TfBotsE2E;

/// <summary>Test-only (E2E_COOP=seconds of play): the first Quest played by seats 2 and 3 (a Quest takes two archers), then how long the game's updates took.
/// They are whatever the mods put there. Nobody runs out of lives. It knows nothing about TF.Bots.</summary>
public sealed class CoopMod : Mod
{
    internal static readonly int Seconds = int.TryParse(Environment.GetEnvironmentVariable("E2E_COOP"), out int n) ? n : 0;
    /// <summary>E2E_VERSUS=1: a Versus match of the same two seats instead, without end.</summary>
    internal static readonly bool Versus = Environment.GetEnvironmentVariable("E2E_VERSUS") == "1";
    public CoopMod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        if (Seconds <= 0) return;
        context.Harmony.PatchAll(typeof(CoopMod).Assembly);
        Say($"ready, {Seconds} s");
    }
    internal static void Say(string line) => Console.WriteLine("[coop] " + line);
}

[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.Update))]
static class StartPatch
{
    static bool begun; static int ticks;
    static void Postfix(MainMenu __instance)
    {
        if (begun || __instance.State != MainMenu.MenuState.Main || ++ticks < 60) return;
        begun = true;
        for (int i = 0; i < 4; i++) { TFGame.Players[i] = i is 1 or 2; TFGame.Characters[i] = i; }
        CoopMod.Say("seats: " + string.Join(", ", TFGame.PlayerInputs.Take(3).Select(p => p?.GetType().Name ?? "none")));
        MainMenu.CurrentMatchSettings = CoopMod.Versus ? MatchSettings.GetDefaultVersus() : MatchSettings.GetDefaultQuest();
        new Session(MainMenu.CurrentMatchSettings).StartGame();
    }
}

/// <summary>No winner: rounds go on until enough updates are timed.</summary>
[HarmonyPatch(typeof(Session), nameof(Session.GetWinner))]
static class EndlessPatch { static void Postfix(ref int __result) { if (CoopMod.Versus) __result = -1; } }

/// <summary>The whole of the game's update: what a frame waits for.</summary>
[HarmonyPatch(typeof(TFGame), "Update")]
static class TimePatch
{
    static long from; static int gc0, gc1, gc2, all, moving; static double worstMoving; static double compiled; static readonly List<double> took = new(); static bool done;
    [HarmonyPriority(Priority.First)] static void Prefix()
    {
        gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2);
        compiled = System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds; from = Stopwatch.GetTimestamp();
    }
    [HarmonyPriority(Priority.Last)]
    static void Postfix()
    {
        if (done || TFGame.Instance?.Scene is not Level { Paused: false, Frozen: false } level) return;
        if (level.Session.RoundLogic is QuestRoundLogic logic) for (int i = 0; i < 4; i++) logic.ExtraLives[i] = 5; else if (!CoopMod.Versus) return;
        // Only with both of the others alive: a dead bot costs nothing.
        if (level.GetPlayer(1) is not { Dead: false } || level.GetPlayer(2) is not { Dead: false }) return;
        double ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds; took.Add(ms); all++;
        // Where a long one comes from: the game's code compiled on first use, or a collection.
        if (ms >= 16) CoopMod.Say(FormattableString.Invariant($"long update {all}, round {level.Session.RoundIndex + 1}{(level.GetPlayer(1).State == Player.PlayerStates.Frozen ? " before the bots move" : "")}, frame {(int)level.FrameCounter}: {ms:0.0} ms, of which {System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds - compiled:0.0} compiling; collections {GC.CollectionCount(0) - gc0}/{GC.CollectionCount(1) - gc1}/{GC.CollectionCount(2) - gc2}"));
        if (level.GetPlayer(1).State != Player.PlayerStates.Frozen) { moving++; worstMoving = Math.Max(worstMoving, ms); }
        if (moving < CoopMod.Seconds * 60) return;
        done = true; took.Sort();
        string At(double q) => took[(int)(q * (took.Count - 1))].ToString("0.00", CultureInfo.InvariantCulture);
        CoopMod.Say($"updates {took.Count}: median {At(.5)} ms, 90 % {At(.9)}, 99 % {At(.99)}, worst {At(1)}, mean {took.Average().ToString("0.00", CultureInfo.InvariantCulture)}; worst of the {moving} once the bots move {worstMoving.ToString("0.0", CultureInfo.InvariantCulture)}");
        Console.WriteLine("[e2e] exit"); Engine.Instance.Exit();
    }
}
