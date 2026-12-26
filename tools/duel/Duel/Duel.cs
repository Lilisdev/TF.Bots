using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Xml;
using FortRise;
using HarmonyLib;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TfBotsDuel;

/// <summary>TFBOTS_DUEL="A ID,B ID,first pair,number of pairs,seed[,reaction ms of A,of B]": rounds of Last Man Standing between two bots, in the real
/// game. A pair is one level and one draw played twice, the seats exchanged. Every update is a whole 60 Hz frame, whatever time it takes;
/// nothing is drawn. Lines start with "[duel] ".</summary>
public sealed class DuelMod : Mod
{
    internal static readonly string[]? Order = Environment.GetEnvironmentVariable("TFBOTS_DUEL")?.Split(',');
    public DuelMod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        if (Order != null) context.Harmony.PatchAll(typeof(DuelMod).Assembly);
    }
}

internal static class Duel
{
    const int MostFrames = 60 * 180, UpdatesATick = 200;
    static readonly string a = DuelMod.Order![0], b = DuelMod.Order[1];
    static readonly int first = Int(2), pairs = Int(3), seed = Int(4), reactionA = DuelMod.Order!.Length > 5 ? Int(5) : -1, reactionB = DuelMod.Order!.Length > 6 ? Int(6) : -1;
    static int Int(int i) => int.Parse(DuelMod.Order![i], CultureInfo.InvariantCulture);
    static readonly List<(VersusTowerData Tower, string Level)> levels = new();
    static int round; static bool running, stopped, decided; static float frames; static int updates;
    static string levelNow = "";
    internal static bool Fast; static bool inside;

    internal static void Say(string line) => Console.WriteLine("[duel] " + line);
    internal static void Safe(Action what) { try { what(); } catch (Exception e) { if (!stopped) Say("FAIL " + e.ToString().Replace("\n", " | ")); Stop(); } }
    static void Stop() { if (stopped) return; stopped = true; Fast = false; Say("done"); Engine.Instance.Exit(); }

    static readonly MethodInfo update = AccessTools.Method(typeof(TFGame), "Update");
    static readonly MethodInfo active = typeof(Game).GetProperty("IsActive")!.GetSetMethod(true)!;
    static readonly GameTime frame = new(TimeSpan.Zero, TimeSpan.FromTicks(166667));
    static readonly object[] args = { frame };

    /// <summary>Many updates for one of the window's.</summary>
    internal static void Again(TFGame game)
    {
        if (inside || !Fast) return;
        inside = true;
        // A window without the focus pauses the game: a virtual display never gives it.
        if (!game.IsActive) active.Invoke(game, [true]);
        try { for (int k = 0; k < UpdatesATick && Fast; k++) update.Invoke(game, args); }
        finally { inside = false; }
        // Skips Present too: an update may leave a level's own render target bound.
        game.SuppressDraw();
    }

    internal static void Menu(MainMenu menu)
    {
        if (running || stopped || !TFGame.GameLoaded || menu.State is not (MainMenu.MenuState.PressStart or MainMenu.MenuState.Main) || menu.Transitioning) return;
        running = true;
        var settings = MatchSettings.GetDefaultVersus();
        // The game lists the levels with room for the players joined.
        for (int i = 0; i < 4; i++) TFGame.Players[i] = i < 2;
        foreach (var tower in GameData.VersusTowers)
        {
            if (tower.Procedural) continue;
            foreach (var level in tower.GetLevels(settings).Distinct().Order(StringComparer.Ordinal)) levels.Add((tower, level));
        }
        if (levels.Count == 0) throw new InvalidOperationException("no level");
        Say($"{a} against {b}: {pairs} pairs from {first}, seed {seed}, {levels.Count} levels");
        Fast = true; Next();
    }

    static void Next()
    {
        if (round >= pairs * 2) { Stop(); return; }
        int pair = first + round / 2, draw = unchecked(seed * 1000003 + pair * 7919); bool swapped = round % 2 == 1;
        var rng = new Random(draw); var (tower, level) = levels[rng.Next(levels.Count)]; levelNow = level;
        for (int i = 0; i < 4; i++) { TFGame.Players[i] = i < 2; TFGame.Characters[i] = i; }
        TFGame.PlayerInputs[0] = Bot(swapped ? b : a, swapped ? reactionB : reactionA); TFGame.PlayerInputs[1] = Bot(swapped ? a : b, swapped ? reactionA : reactionB);
        var settings = MatchSettings.GetDefaultVersus();
        settings.Mode = Modes.LastManStanding; settings.MatchLength = MatchSettings.MatchLengths.Instant; settings.LevelSystem = tower.GetLevelSystem(); settings.Variants.DisableAll();
        MainMenu.VersusMatchSettings = MainMenu.CurrentMatchSettings = settings;
        Calc.Random = new Random(draw); decided = false; frames = 0f; updates = 0; drawn = 0; drawOf = draw;
        new Session(settings).StartGame();
    }

    static int drawOf, drawn;
    /// <summary>What the game asks for as "new Random()", set on the clock: the same in both rounds of a pair.</summary>
    internal static Random Fixed() => running ? new Random(unchecked(drawOf * 31 + ++drawn)) : new Random();

    static readonly Type host = AppDomain.CurrentDomain.GetAssemblies().First(x => x.GetName().Name == "TF.Bots").GetType("TF.Bots.BotHost")!;
    static PlayerInput Bot(string id, int reaction)
    {
        var bot = (PlayerInput)host.GetMethod("Create")!.Invoke(null, [id])!;
        host.GetMethod("SetReaction")!.Invoke(null, [bot, reaction]);
        // An id nobody registered would silently be played by another bot.
        if (host.GetMethod("KindId")!.Invoke(null, [bot]) as string != id) throw new InvalidOperationException("no bot " + id);
        return bot;
    }

    internal static XmlElement Level(out int randomSeed)
    {
        randomSeed = unchecked((int)(uint)(seed * 31 + first + round / 2)) & 0xffff;
        return Calc.LoadXML(levelNow)["level"]!;
    }

    internal static void Played(Level level)
    {
        if (!running || decided) return;
        updates++; if (level.Session.RoundLogic?.RoundStarted ?? false) frames += Engine.TimeMult;
        // A round that never starts is the tool's failure, not a draw.
        if (frames < 2f && updates > 3600) throw new InvalidOperationException("the round does not start on " + levelNow);
        if (frames > MostFrames || updates > MostFrames * 2) Over(level.Session, true);
    }

    /// <summary>Who died, of what, by whom (a, b or - for the level): "[duel] death PAIR SIDE WHO CAUSE BY FRAME".</summary>
    internal static void Death(int who, DeathCause cause, int by)
    {
        if (!running || decided) return;
        bool swapped = round % 2 == 1; string Name(int i) => i is not (0 or 1) ? "-" : (i == 0) != swapped ? "a" : "b";
        Say(FormattableString.Invariant($"death {first + round / 2} {(swapped ? 1 : 0)} {Name(who)} {cause} {Name(by)} {(int)frames}"));
    }

    /// <summary>The round is over by the game's own rules (or by the clock).</summary>
    internal static void Over(Session session, bool late)
    {
        if (!running || decided) return;
        decided = true; bool swapped = round % 2 == 1; int one = session.Scores[0], two = session.Scores[1];
        string who = late || one == two ? "draw" : one > two != swapped ? "a" : "b";
        Say(FormattableString.Invariant($"round {first + round / 2} {(swapped ? 1 : 0)} {who} {(int)frames} {System.IO.Path.GetFileNameWithoutExtension(levelNow)} {session.MatchSettings.LevelSystem.ID.X}{(late ? " late" : "")}"));
        round++; Next();
    }
}

[HarmonyPatch(typeof(TFGame), "Update")]
static class FastPatch
{
    [HarmonyPriority(Priority.Last)] static void Postfix(TFGame __instance) => Duel.Safe(() => Duel.Again(__instance));
}
[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.Update))]
static class MenuPatch { static void Postfix(MainMenu __instance) => Duel.Safe(() => Duel.Menu(__instance)); }
[HarmonyPatch(typeof(VersusLevelSystem), nameof(VersusLevelSystem.GetNextRoundLevel))]
static class LevelPatch { static bool Prefix(ref XmlElement __result, ref int randomSeed) { __result = Duel.Level(out randomSeed); return false; } }
[HarmonyPatch(typeof(Level), nameof(Level.Update))]
static class PlayedPatch { [HarmonyPriority(Priority.Last)] static void Postfix(Level __instance) => Duel.Safe(() => Duel.Played(__instance)); }
[HarmonyPatch(typeof(Session), nameof(Session.EndRound))]
static class OverPatch { static bool Prefix(Session __instance) { Duel.Safe(() => Duel.Over(__instance, false)); return false; } }
[HarmonyPatch(typeof(Player), nameof(Player.Die), typeof(DeathCause), typeof(int), typeof(bool), typeof(bool))]
static class DeathPatch { static void Prefix(Player __instance, DeathCause __0, int __1) => Duel.Safe(() => Duel.Death(__instance.PlayerIndex, __0, __1)); }
/// <summary>The archers' places, the treasures and the way the spiked balls turn: the game draws them with generators set on the clock.</summary>
[HarmonyPatch]
static class FixedPatch
{
    static IEnumerable<MethodBase> TargetMethods() =>
        AccessTools.GetDeclaredConstructors(typeof(TreasureSpawner)).Concat(AccessTools.GetDeclaredConstructors(typeof(Spikeball))).Where(Draws).Cast<MethodBase>()
            .Append(AccessTools.Method(typeof(RoundLogic), "SpawnPlayersFFA"));
    static readonly ConstructorInfo clock = AccessTools.Constructor(typeof(Random), Type.EmptyTypes);
    static bool Draws(MethodBase m) => PatchProcessor.GetOriginalInstructions(m).Any(i => i.Is(OpCodes.Newobj, clock));
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code, MethodBase original)
    {
        int found = 0;
        foreach (var i in code)
        {
            if (i.Is(OpCodes.Newobj, clock)) { found++; i.opcode = OpCodes.Call; i.operand = AccessTools.Method(typeof(Duel), nameof(Duel.Fixed)); }
            yield return i;
        }
        Duel.Say($"fixed draws: {found} in {original.DeclaringType!.Name}.{original.Name}");
    }
}
/// <summary>The first round's title waits for somebody to press CONFIRM: two bots never do.</summary>
[HarmonyPatch(typeof(MenuInput), nameof(MenuInput.Confirm), MethodType.Getter)]
static class ConfirmPatch { static void Postfix(ref bool __result) { if (Duel.Fast) __result = true; } }
/// <summary>So does the page about trigger arrows, shown once in a save.</summary>
[HarmonyPatch(typeof(TriggerArrowScreen), nameof(TriggerArrowScreen.ShouldShow), MethodType.Getter)]
static class TriggerPagePatch { static bool Prefix(ref bool __result) { __result = false; return false; } }
