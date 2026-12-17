using System;
using HarmonyLib;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>Each bot death logged with its cause, where, and what killed it (user, 09/12: "the bot
/// still dies too much"): "[Hyperfold] bot death P2: Arrow by P1 at 120,80 (arrows 2, dodging no)".
/// The tally of causes says what to fix first.</summary>
[HarmonyPatch(typeof(Player), nameof(Player.Die), [typeof(DeathCause), typeof(int), typeof(bool), typeof(bool)])]
internal static class BotDeathCauses
{
    static int logged;

    static string Who(int seat) => TFGame.PlayerInputs[seat] switch
    {
        null => "remote",
        { } input when input.GetType().Name == "TouchInput" => "touch",
        KeyboardInput => "keyboard",
        _ => "gamepad",
    };

    [HarmonyPriority(Priority.First)]
    static void Prefix(Player __instance, DeathCause deathCause, int killerIndex)
    {
        try
        {
            int i = __instance.PlayerIndex;
            if (i < 0 || i >= TFGame.PlayerInputs.Length || __instance.Dead) return;
            // A kill by a bot (user, 09/12: "analyse all games, especially against humans"): the
            // same line for the archer the bot killed, so tools/bot_report.py counts both sides.
            if (TFGame.PlayerInputs[i] is not BotInput)
            {
                if (killerIndex >= 0 && killerIndex < TFGame.PlayerInputs.Length && killerIndex != i && TFGame.PlayerInputs[killerIndex] is BotInput && logged++ <= 400)
                    Console.WriteLine($"[Hyperfold] bot kill P{killerIndex + 1}: P{i + 1} ({Who(i)}) {deathCause} at {__instance.X:0},{__instance.Y:0} (arrows {__instance.Arrows.Count}, state {__instance.State}, ground {__instance.OnGround})");
                return;
            }
            if (logged++ > 400) return;
            string by = killerIndex < 0 ? "" : killerIndex == i ? " by itself" : " by P" + (killerIndex + 1);
            Console.WriteLine($"[Hyperfold] bot death P{i + 1}: {deathCause}{by} at {__instance.X:0},{__instance.Y:0} (arrows {__instance.Arrows.Count}, state {__instance.State}, ground {__instance.OnGround})");
        }
        catch (Exception e) { Console.WriteLine("[Hyperfold] bot death log: " + e.Message); }
    }
}
