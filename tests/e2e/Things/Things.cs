using System;
using System.Collections.Generic;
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

/// <summary>Test-only (E2E_THINGS=rounds): seats 2 and 3 play Versus against each other. E2E_LEVELS: a folder of levels, one a round
/// (none: the game's). E2E_ARROWS: the kinds given, one a round (Trigger,Prism...), six to each. E2E_WORN: what both wear, one of
/// them a round (boots, wings, shield, wings+boots, -). E2E_QUEST=seconds: the first Quest's waves on those levels, that long on each, lives
/// given back, instead of Versus. It says what became of each round and knows nothing about TF.Bots.</summary>
public sealed class ThingsMod : Mod
{
    internal static readonly int Rounds = int.TryParse(Environment.GetEnvironmentVariable("E2E_THINGS"), out int n) ? n : 0;
    static string[] List(string name) => (Environment.GetEnvironmentVariable(name) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
    internal static readonly string[] Arrows = List("E2E_ARROWS"), Worn = List("E2E_WORN");
    internal static readonly string[] Levels = Environment.GetEnvironmentVariable("E2E_LEVELS") is { Length: > 0 } dir ? Directory.GetFiles(dir, "*.xml").Order(StringComparer.Ordinal).ToArray() : [];

    public ThingsMod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        if (Rounds <= 0) return;
        context.Harmony.PatchAll(typeof(ThingsMod).Assembly);
        Say($"ready, {Rounds} rounds, {Levels.Length} levels"); StepPatch.Watch();
    }
    internal static void Say(string line) => Console.WriteLine("[things] " + line);
    internal static readonly int Quest = int.TryParse(Environment.GetEnvironmentVariable("E2E_QUEST"), out int s) ? s : 0;
    internal static void Begin()
    {
        MainMenu.CurrentMatchSettings = Quest > 0 ? MatchSettings.GetDefaultQuest() : MatchSettings.GetDefaultVersus();
        // E2E_BODIES=1: every body blows up a second after the death.
        if (Environment.GetEnvironmentVariable("E2E_BODIES") == "1") { MainMenu.CurrentMatchSettings.Variants.ExplodingCorpses.Value = true; Say("bodies blow up: " + MainMenu.CurrentMatchSettings.Variants.ExplodingCorpses[1]); }
        // E2E_VARIANTS: these on, by their names in MatchVariants, for every archer.
        foreach (string name in (Environment.GetEnvironmentVariable("E2E_VARIANTS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
            if (typeof(MatchVariants).GetField(name)?.GetValue(MainMenu.CurrentMatchSettings.Variants) is Variant variant) { variant.Value = true; Say($"variant {name}: {variant[1] && variant[2]}"); }
        // E2E_GHOSTS=1: dead archers come back as ghosts.
        if (Environment.GetEnvironmentVariable("E2E_GHOSTS") == "1") { MainMenu.CurrentMatchSettings.Variants.ReturnAsGhosts.Value = true; Say("ghosts: " + MainMenu.CurrentMatchSettings.Variants.ReturnAsGhosts[1]); }
        new Session(MainMenu.CurrentMatchSettings).StartGame();
    }
    internal static T? Turn<T>(T[] of, int round) => of.Length == 0 ? default : of[round % of.Length];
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
        ThingsMod.Say("seats: " + string.Join(", ", TFGame.PlayerInputs.Take(3).Select(p => p?.GetType().Name ?? "none")));
        ThingsMod.Begin();
    }
}

/// <summary>A game drawn without a graphics card steps by uneven parts of a frame, and most plans want whole ones: every update is
/// one frame here, as soon as the machine is ready for it, and one in eight is drawn.</summary>
[HarmonyPatch(typeof(TFGame), "Update")]
static class StepPatch
{
    /// <summary>E2E_HZ: the screen pretended (60).</summary>
    static readonly int Hz = int.TryParse(Environment.GetEnvironmentVariable("E2E_HZ"), out int n) ? n : 60;
    static int updates;
    internal static volatile string At = "before the first update"; static long since = Environment.TickCount64;
    internal static void Mark(string at) { At = at; System.Threading.Volatile.Write(ref since, Environment.TickCount64); }

    /// <summary>Says where the game was when its updates stopped, and that it still runs when nothing else is said.</summary>
    internal static void Watch()
    {
        var t = new System.Threading.Thread(() =>
        {
            bool said = false;
            while (true)
            {
                System.Threading.Thread.Sleep(5000); long still = Environment.TickCount64 - System.Threading.Volatile.Read(ref since);
                if (still < 20000) { said = false; continue; }
                if (!said) { said = true; ThingsMod.Say($"STUCK for {still / 1000} s: {At}, update {updates}; memory {GC.GetTotalMemory(false) >> 20} MB, load {System.IO.File.ReadAllText("/proc/loadavg").Trim()}"); }
            }
        }) { IsBackground = true };
        t.Start();
    }

    static void Prefix(ref GameTime __0) { __0 = new GameTime(__0.TotalGameTime, TimeSpan.FromTicks(166667L * 60 / Hz)); Mark("in an update"); }
    static void Postfix() { Mark("between two updates"); if (updates % 3600 == 3599) ThingsMod.Say($"still running, update {updates + 1}, {TFGame.Instance.Scene?.GetType().Name}, frozen {(TFGame.Instance.Scene as Level)?.Frozen}, round started {(TFGame.Instance.Scene as Level)?.Session.RoundLogic?.RoundStarted}"); updates++; if (TFGame.Instance.Scene is Level && updates % 8 != 0) TFGame.Instance.SuppressDraw(); }
}

/// <summary>No winner, and no score: at the goal the game would go to overtime and leave the others out of the next round.</summary>
[HarmonyPatch(typeof(Session), nameof(Session.GetWinner))]
static class EndlessPatch { static void Postfix(Session __instance, ref int __result) { __result = -1; Array.Clear(__instance.Scores); } }

[HarmonyPatch]
static class OwnLevelPatch
{
    static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[] { AccessTools.Method(typeof(VersusLevelSystem), nameof(VersusLevelSystem.GetNextRoundLevel)), AccessTools.Method(typeof(QuestLevelSystem), nameof(QuestLevelSystem.GetNextRoundLevel)) };
    static int given;
    static void Postfix(ref XmlElement __result, ref int randomSeed)
    {
        if (ThingsMod.Levels.Length == 0) return;
        string file = ThingsMod.Levels[given++ % ThingsMod.Levels.Length];
        var doc = new XmlDocument(); doc.Load(file); __result = doc["level"]!; randomSeed = given;
        ThingsMod.Say("level " + Path.GetFileNameWithoutExtension(file));
    }
}

[HarmonyPatch(typeof(Level), nameof(Level.Update))]
static class RoundPatch
{
    sealed class Seat { public Vector2 From; public float Far; public int Shot, Set, Moved; public string End = "alive"; public readonly HashSet<(int, int)> Cells = new(); public Vector2 Was; }
    static Level? seen; static readonly Seat[] seats = { new(), new() }; static float frames, played; static int round; static bool exited, told = true;
    static Seat? Of(int player) => player is 1 or 2 ? seats[player - 1] : null;

    static void Postfix() => StepPatch.Mark("after the level's update");
    static void Prefix(Level __instance)
    {
        StepPatch.Mark("in the level's update");
        if (exited) return;
        if (!ReferenceEquals(seen, __instance))
        {
            if (__instance.GetPlayer(1) is not { } a || __instance.GetPlayer(2) is not { } b) return;
            Tell(); seen = __instance; told = false; frames = played = 0f;
            for (int k = 0; k < 2; k++) { var p = k == 0 ? a : b; seats[k] = new Seat { From = p.Position, Was = p.Position }; Give(p); }
            round++;
        }
        if (__instance.Paused || __instance.Frozen || !(__instance.Session.RoundLogic?.RoundStarted ?? false)) return;
        if (__instance.GetPlayer(1) is { Dead: false } && __instance.GetPlayer(2) is { Dead: false }) frames += Engine.TimeMult;
        for (int k = 0; k < 2; k++)
        {
            if (__instance.GetPlayer(k + 1) is not { Dead: false } p) continue;
            var s = seats[k]; s.Far = Math.Max(s.Far, WrapMath.WrapDistance(s.From, p.Position));
            if (p.Position != s.Was) s.Moved++; s.Was = p.Position; s.Cells.Add(((int)p.X / 10, (int)p.Y / 10));
        }
        if (ThingsMod.Quest > 0 && __instance.Session.RoundLogic is QuestRoundLogic quest)
        {
            for (int i = 0; i < 4; i++) quest.ExtraLives[i] = 5;
            if ((played += Engine.TimeMult) < 60f * ThingsMod.Quest) return;
            if (round < ThingsMod.Rounds) { played = float.MinValue; ThingsMod.Begin(); return; }
            Tell();
        }
        else if (round <= ThingsMod.Rounds) return;
        exited = true; ThingsMod.Say("done"); Console.WriteLine("[e2e] exit"); Engine.Instance.Exit();
    }

    static void Give(Player p)
    {
        if (ThingsMod.Turn(ThingsMod.Arrows, round) is { } kind && Enum.TryParse<ArrowTypes>(kind, out var type)) { p.Arrows.Arrows.Clear(); for (int n = 0; n < 6; n++) p.Arrows.AddArrows(type); }
        string worn = ThingsMod.Turn(ThingsMod.Worn, round) ?? "";
        if (worn.Contains("boots")) p.HasSpeedBoots = true;
        if (worn.Contains("wings")) p.HasWings = true;
        if (worn.Contains("shield")) p.HasShield = true;
    }

    static void Tell()
    {
        if (told) return;
        told = true;
        for (int k = 0; k < 2; k++)
            ThingsMod.Say($"round {round} seat {k + 2} ({TFGame.PlayerInputs[k + 1]?.GetType().Name ?? "nobody"}) arrows {ThingsMod.Turn(ThingsMod.Arrows, round - 1) ?? "own"}: {(int)frames} frames, went {(int)seats[k].Far} px over {seats[k].Cells.Count} cells, moved {seats[k].Moved}, shot {seats[k].Shot}, detonated {seats[k].Set}, end {seats[k].End}");
    }

    internal static void Shot(int player) { if (Of(player) is { } s) s.Shot++; }
    internal static void Set(int player, int many) { if (Of(player) is { } s) { s.Set++; ThingsMod.Say($"detonation by seat {player + 1}, {many} arrow(s)"); } }
    internal static void Died(int player, string how) { if (Of(player) is { End: "alive" } s) s.End = how; }
}

[HarmonyPatch(typeof(Player), nameof(Player.Update))]
static class WherePatch
{
    static void Prefix(Player __instance) => StepPatch.Mark($"in archer {__instance.PlayerIndex + 1}'s update");
    static void Postfix(Player __instance) => StepPatch.Mark($"after archer {__instance.PlayerIndex + 1}'s update");
}

[HarmonyPatch(typeof(Player), "ShootArrow")]
static class ShotPatch { static void Prefix(Player __instance) { if (__instance.Arrows.HasArrows) RoundPatch.Shot(__instance.PlayerIndex); } }

[HarmonyPatch(typeof(Player), nameof(Player.DetonateTriggerArrows))]
static class SetPatch
{
    static void Prefix(Player __instance, out int __state) => __state = __instance.AmountOfTriggerArrowsActive;
    static void Postfix(Player __instance, int __state) { if (__state > 0 && __instance.AmountOfTriggerArrowsActive == 0) RoundPatch.Set(__instance.PlayerIndex, __state); }
}

[HarmonyPatch(typeof(Player), nameof(Player.Hurt), new[] { typeof(Explosion), typeof(Vector2) })]
static class BlastPatch
{
    internal static string? By;
    static void Prefix(Explosion explosion) => By = explosion.TriggerBomb ? "trigger blast" : explosion.BombTrap ? "chest bomb" : "blast";
    static void Finalizer() => By = null;
}

[HarmonyPatch(typeof(Player), nameof(Player.Die), new[] { typeof(DeathCause), typeof(int), typeof(bool), typeof(bool) })]
static class DeathPatch
{
    static void Prefix(Player __instance, DeathCause deathCause, int killerIndex)
    {
        if (__instance.Dead) return;
        RoundPatch.Died(__instance.PlayerIndex, (BlastPatch.By ?? deathCause.ToString()) + (killerIndex < 0 ? " of the level" : killerIndex == __instance.PlayerIndex ? " by itself" : $" by seat {killerIndex + 1}"));
    }
}
