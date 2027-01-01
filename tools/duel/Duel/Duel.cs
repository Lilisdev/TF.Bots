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

/// <summary>TFBOTS_DUEL="A ID,B ID,first pair,number of pairs,seed[,reaction ms of A,of B[,goal]]": rounds of Last Man Standing between two bots, in the real
/// game. A pair is one level and one draw played twice, the seats exchanged. With a goal, a pair is two whole matches as Quick Play's: the first to
/// that many rounds takes the tower, the first to two towers the match, each tower drawn, with the tournament's rules. Every update is a whole 60 Hz frame, whatever time it takes;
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
    internal static int Goal => goal;
    const int MostFrames = 60 * 180, UpdatesATick = 200;
    static readonly string a = DuelMod.Order![0], b = DuelMod.Order[1];
    static readonly int first = Int(2), pairs = Int(3), seed = Int(4), reactionA = DuelMod.Order!.Length > 5 ? Int(5) : -1, reactionB = DuelMod.Order!.Length > 6 ? Int(6) : -1, goal = DuelMod.Order!.Length > 7 ? Int(7) : 0;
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
        if (goal > 0) { Match(draw); return; }
        var rng = new Random(draw); var (tower, level) = levels[rng.Next(levels.Count)]; levelNow = level;
        Start(tower, draw);
    }

    static void Start(VersusTowerData tower, int draw)
    {
        bool swapped = round % 2 == 1;
        for (int i = 0; i < 4; i++) { TFGame.Players[i] = i < 2; TFGame.Characters[i] = i; }
        TFGame.PlayerInputs[0] = Bot(swapped ? b : a, swapped ? reactionB : reactionA, 0); TFGame.PlayerInputs[1] = Bot(swapped ? a : b, swapped ? reactionA : reactionB, 1);
        var settings = MatchSettings.GetDefaultVersus();
        settings.Mode = Modes.LastManStanding; settings.MatchLength = goal > 0 ? MatchSettings.MatchLengths.Standard : MatchSettings.MatchLengths.Instant; settings.LevelSystem = tower.GetLevelSystem(); settings.Variants.DisableAll();
        if (goal > 0) settings.Variants.TournamentRules();
        MainMenu.VersusMatchSettings = MainMenu.CurrentMatchSettings = settings;
        Draw(draw);
        new Session(settings).StartGame();
    }

    static void Draw(int draw) { Calc.Random = new Random(draw); decided = false; frames = 0f; updates = 0; drawn = 0; drawOf = draw; }

    // A whole match. A tower that never ends goes to who leads after MostRounds rounds, or to nobody.
    const int TowersToWin = 2, MostRounds = 40;
    static List<VersusTowerData> towers = new(); static readonly List<string> left = new(); static string last = "";
    static readonly int[] towersWon = new int[2], roundsWon = new int[2], before = new int[2];   // by seat
    static int towerAt, towerRounds, matchRounds, matchDraw; static float matchFrames;

    static List<T> Shuffled<T>(IEnumerable<T> all, Random rng) { var l = all.ToList(); for (int i = l.Count - 1; i > 0; i--) { int j = rng.Next(i + 1); (l[i], l[j]) = (l[j], l[i]); } return l; }

    static void Match(int draw)
    {
        matchDraw = draw; towers = Shuffled(levels.Select(l => l.Tower).Distinct(), new Random(draw));
        Array.Clear(towersWon); Array.Clear(roundsWon); towerAt = 0; matchRounds = 0; matchFrames = 0f;
        Tower();
    }

    static void Tower()
    {
        left.Clear(); last = ""; towerRounds = 0; Array.Clear(before);
        NextLevel(); Start(towers[towerAt], RoundDraw());
    }

    static int RoundDraw() => unchecked(matchDraw * 31 + towerAt * 1009 + towerRounds * 9176 + 1);

    /// <summary>As the game does: every level of the tower once in a drawn order, the first one fixed where the tower says so, never one twice in a row.</summary>
    static void NextLevel()
    {
        var tower = towers[towerAt];
        if (left.Count == 0)
        {
            var all = tower.GetLevels(MatchSettings.GetDefaultVersus()); var rng = new Random(unchecked(RoundDraw() * 17 + 3));
            if (tower.FixedFirst && last == "") { left.Add(all[0]); left.AddRange(Shuffled(all.Skip(1), rng)); }
            else { left.AddRange(Shuffled(all, rng)); if (left[0] == last) { left.RemoveAt(0); left.Add(last); } }
        }
        last = levelNow = left[0]; left.RemoveAt(0);
    }

    static void RoundOver(Session session, bool late)
    {
        bool swapped = round % 2 == 1; int pair = first + round / 2, side = swapped ? 1 : 0;
        string Side(int seat) => (seat == 0) != swapped ? "a" : "b";
        int one = session.Scores[0] - before[0], two = session.Scores[1] - before[1];
        Say(FormattableString.Invariant($"round {pair} {side} {(one == two ? "draw" : Side(one > two ? 0 : 1))} {(int)frames} {System.IO.Path.GetFileNameWithoutExtension(levelNow)} {session.MatchSettings.LevelSystem.ID.X}{(late ? " late" : "")}"));
        for (int i = 0; i < 2; i++) { roundsWon[i] += Math.Max(0, session.Scores[i] - before[i]); before[i] = session.Scores[i]; }
        matchFrames += frames; matchRounds++; towerRounds++;
        int winner = before[0] == before[1] ? -1 : before[0] > before[1] ? 0 : 1;
        if ((winner < 0 || before[winner] < goal) && towerRounds < MostRounds) { NextLevel(); Draw(RoundDraw()); session.GotoNextRound(); return; }
        if (winner >= 0) towersWon[winner]++;
        towerAt++;
        if (towersWon.Max() < TowersToWin && towerAt < TowersToWin * 2 - 1) { Tower(); return; }
        int best = towersWon[0] == towersWon[1] ? -1 : towersWon[0] > towersWon[1] ? 0 : 1, a = swapped ? 1 : 0;
        Say(FormattableString.Invariant($"match {pair} {side} {(best < 0 ? "draw" : Side(best))} {(int)matchFrames} {towersWon[a]}-{towersWon[1 - a]}:{roundsWon[a]}-{roundsWon[1 - a]} {matchRounds}"));
        round++; Next();
    }

    static int drawOf, drawn;
    /// <summary>What the game asks for as "new Random()", set on the clock: the same in both rounds of a pair.</summary>
    internal static Random Fixed() => running ? new Random(unchecked(drawOf * 31 + ++drawn)) : new Random();

    static readonly Type host = AppDomain.CurrentDomain.GetAssemblies().First(x => x.GetName().Name is "TF.BotLoader" or "TF.Bots").GetType("TF.Bots.BotHost")!;
    /// <summary>"ebe1kenobi.TYPE": an AI of another author's loader (LoaderAI by ebe1kenobi, with his AINova, AIJimmy or AIKepler installed as he publishes
    /// them), put on the seat by that loader's own public API. It has no reaction time of its own: it reads the level as it is.</summary>
    const string Other = "ebe1kenobi.";
    static PlayerInput Loaded(string type, int seat)
    {
        var api = AppDomain.CurrentDomain.GetAssemblies().Select(x => x.GetType("TFModFortRiseLoaderAI.ApiImplementation")).FirstOrDefault(t => t != null)
            ?? throw new InvalidOperationException("LoaderAI is not installed, no bot " + Other + type);
        var it = Activator.CreateInstance(api)!;
        if (!(bool)api.GetMethod("SetPlayerType")!.Invoke(it, [seat, type])!) throw new InvalidOperationException("LoaderAI has no agent " + type + " (" + string.Join(" ", (string[])api.GetMethod("GetAgentTypes")!.Invoke(it, null)!) + ")");
        return TFGame.PlayerInputs[seat];
    }

    static PlayerInput Bot(string id, int reaction, int seat)
    {
        if (id.StartsWith(Other, StringComparison.Ordinal)) return Loaded(id[Other.Length..], seat);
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
        decided = true;
        if (goal > 0) { RoundOver(session, late); return; }
        bool swapped = round % 2 == 1; int one = session.Scores[0], two = session.Scores[1];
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
[HarmonyPatch(typeof(MatchSettings), nameof(MatchSettings.GoalScore), MethodType.Getter)]
static class GoalPatch { static void Postfix(ref int __result) { if (Duel.Goal > 0) __result = Duel.Goal; } }
