using System;
using System.IO;
using System.Linq;
using System.Xml;
using FortRise;
using HarmonyLib;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TfBotsE2E;

/// <summary>Test-only (E2E_DECOR=a level file, E2E_ROUNDS=how many): the bot of seat 2 alone with a level's dangers. It knows
/// nothing about TF.Bots. Goes with the Player1 mod, which walks through the menus.</summary>
public sealed class DecorMod : Mod
{
    internal static readonly string? File_ = Environment.GetEnvironmentVariable("E2E_DECOR");
    internal static readonly int Rounds = int.TryParse(Environment.GetEnvironmentVariable("E2E_ROUNDS"), out int n) ? n : 20;

    public DecorMod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        if (string.IsNullOrEmpty(File_)) return;
        context.Harmony.PatchAll(typeof(DecorMod).Assembly);
        Say($"ready, {Rounds} rounds on {Path.GetFileName(File_)}");
    }

    internal static void Say(string line) => Console.WriteLine("[decor] " + line);
}

[HarmonyPatch(typeof(VersusLevelSystem), nameof(VersusLevelSystem.GetNextRoundLevel))]
static class OwnLevelPatch
{
    static void Postfix(ref XmlElement __result, ref int randomSeed)
    {
        if (string.IsNullOrEmpty(DecorMod.File_)) return;
        var doc = new XmlDocument(); doc.Load(DecorMod.File_);
        __result = doc["level"]!; randomSeed = 1;
    }
}

/// <summary>No winner before the rounds asked for are played.</summary>
[HarmonyPatch(typeof(Session), nameof(Session.GetWinner))]
static class WinnerPatch { static void Postfix(ref int __result) { if (!string.IsNullOrEmpty(DecorMod.File_)) __result = -1; } }

[HarmonyPatch(typeof(Level), nameof(Level.Update))]
static class RoundPatch
{
    static Level? seen; static bool over, exited; static float alive; static readonly int[] steps = new int[6];
    static void Prefix(Level __instance)
    {
        if (string.IsNullOrEmpty(DecorMod.File_)) return;
        var bot = __instance.GetPlayer(1);
        if (!ReferenceEquals(seen, __instance))
        {
            var me = __instance.GetPlayer(0);
            if (me == null || bot == null) return;
            if (seen != null && !over) DecorMod.Say($"bot lived: {(int)alive} frames");
            seen = __instance; over = false; alive = 0f;
            // Both of its spawns are the same to the game: the cell is seat 1's.
            var cell = __instance.GetXMLPositions("Cell")[0]; var open = __instance.GetXMLPositions("Open");
            me.Position = cell; bot.Position = open[__instance.Session.RoundIndex % open.Count];
            DecorMod.Say($"round {__instance.Session.RoundIndex + 1}: {__instance[GameTags.Solid].Count - 1} blocks, {__instance[GameTags.PlayerCollider].Count(e => e is Spikeball)} spikeballs");
        }
        if (!over && !__instance.Paused && !__instance.Frozen && bot is { Dead: false } && (__instance.Session.RoundLogic?.RoundStarted ?? false)) alive += Engine.TimeMult;
        float tm = Engine.TimeMult; steps[tm < .5f ? 0 : tm < .95f ? 1 : tm < .999f ? 2 : tm <= 1.001f ? 3 : tm <= 1.0084f ? 4 : 5]++;
        if (__instance.Session.RoundIndex < DecorMod.Rounds || exited) return;
        exited = true;
        DecorMod.Say($"steps of the game, in frames: under 0.5 {steps[0]}, to 0.95 {steps[1]}, to 0.999 {steps[2]}, 1 {steps[3]}, to 1.0084 {steps[4]}, more {steps[5]}");
        if (!over) DecorMod.Say($"bot lived: {(int)alive} frames");
        DecorMod.Say("done"); Console.WriteLine("[e2e] exit"); Engine.Instance.Exit();
    }

    internal static void Died(int seat, DeathCause cause, int killer)
    {
        if (seat != 1 || over) return;
        over = true;
        DecorMod.Say($"bot died: cause {cause} by {killer + 1} after {(int)alive} frames");
    }
}

[HarmonyPatch(typeof(Player), nameof(Player.Die), new[] { typeof(DeathCause), typeof(int), typeof(bool), typeof(bool) })]
static class DeathPatch
{
    static void Prefix(Player __instance, DeathCause deathCause, int killerIndex) { if (!string.IsNullOrEmpty(DecorMod.File_) && !__instance.Dead) RoundPatch.Died(__instance.PlayerIndex, deathCause, killerIndex); }
}
