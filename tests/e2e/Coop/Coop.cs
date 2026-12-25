using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.IO;
using System.Linq;
using FortRise;
using HarmonyLib;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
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
        if (Environment.GetEnvironmentVariable("E2E_JIT") == "1") Compiled.Listener = new Compiled();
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
        MainMenu.CurrentMatchSettings = CoopMod.Versus ? MatchSettings.GetDefaultVersus() : Chosen();
        new Session(MainMenu.CurrentMatchSettings).StartGame();
    }
    /// <summary>E2E_TOWER=quest:N or dark:N; the first Quest without it.</summary>
    static MatchSettings Chosen()
    {
        var tower = (Environment.GetEnvironmentVariable("E2E_TOWER") ?? "quest:0").Split(':');
        int n = int.Parse(tower[1], CultureInfo.InvariantCulture);
        CoopMod.Say($"tower {tower[0]} {n}");
        if (tower[0] == "dark")
        {
            var match = new MatchSettings(GameData.DarkWorldTowers[n].GetLevelSystem(), Modes.DarkWorld, MatchSettings.MatchLengths.Standard);
            // dark:N:boss: its last level, where the boss is.
            if (tower.Length > 2) ((DarkWorldLevelSystem)match.LevelSystem).StartOnLevel(GameData.DarkWorldTowers[n][match.DarkWorldDifficulty].Count - 1);
            return match;
        }
        return new MatchSettings(GameData.QuestLevels[n].GetLevelSystem(), Modes.Quest, MatchSettings.MatchLengths.Standard);
    }
}

/// <summary>No winner: rounds go on until enough updates are timed.</summary>
[HarmonyPatch(typeof(Session), nameof(Session.GetWinner))]
static class EndlessPatch { static void Postfix(ref int __result) { if (CoopMod.Versus) __result = -1; } }

/// <summary>E2E_JIT=1: which methods were compiled on the game's thread during each long update, said at the end.</summary>
sealed class Compiled : EventListener
{
    internal static Compiled? Listener;
    static readonly List<(DateTime At, long Thread, string Name)> methods = new();
    static readonly List<(int Update, DateTime From, DateTime To, long Thread)> spans = new();
    protected override void OnEventSourceCreated(EventSource source)
    {
        if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Verbose, (EventKeywords)0x10);
    }
    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (e.EventName?.StartsWith("MethodJittingStarted") != true || e.PayloadNames is not { } names || e.Payload is not { } values) return;
        string Of(string key) => names.IndexOf(key) is >= 0 and int i ? values[i]?.ToString() ?? "" : "";
        lock (methods) methods.Add((e.TimeStamp.ToUniversalTime(), e.OSThreadId, Of("MethodNamespace") + ":" + Of("MethodName")));
    }
    internal static void Long(int update, DateTime from, DateTime to) { if (Listener != null) spans.Add((update, from, to, ThreadTimes.Id)); }
    internal static void Report()
    {
        if (Listener == null) return;
        System.Threading.Thread.Sleep(500);   // the events come late
        lock (methods)
            foreach (var s in spans)
            {
                var named = methods.Where(m => m.Thread == s.Thread && m.At >= s.From && m.At <= s.To).Select(m => m.Name).ToList();
                if (named.Count > 0) CoopMod.Say($"compiled in update {s.Update} ({named.Count}): {string.Join(" ", named.Take(60))}");
            }
    }
}

/// <summary>What the game's thread did with a long update: ran, or waited for a core (Linux; NaN elsewhere).</summary>
static class ThreadTimes
{
    static long id;
    internal static long Id => id != 0 ? id : id = File.Exists("/proc/thread-self/stat") ? long.Parse(File.ReadAllText("/proc/thread-self/stat").Split(' ')[0], CultureInfo.InvariantCulture) : 0;
    internal static (double Ran, double Waited) Read()
    {
        try
        {
            var f = File.ReadAllText("/proc/thread-self/schedstat").Split(' ');
            return (double.Parse(f[0], CultureInfo.InvariantCulture) / 1e6, double.Parse(f[1], CultureInfo.InvariantCulture) / 1e6);
        }
        catch (Exception e) when (e is IOException or FormatException) { return (double.NaN, double.NaN); }
    }
}

/// <summary>The whole of the game's update: what a frame waits for.</summary>
[HarmonyPatch(typeof(TFGame), "Update")]
static class TimePatch
{
    static long from; static int gc0, gc1, gc2, all, moving; static double worstMoving; static double compiled, compiledMoving; static readonly List<double> took = new(); static bool done;
    static (double Ran, double Waited) thread; static DateTime began; static int slow;
    [HarmonyPriority(Priority.First)] static void Prefix()
    {
        thread = ThreadTimes.Read(); began = DateTime.UtcNow;
        gc0 = GC.CollectionCount(0); gc1 = GC.CollectionCount(1); gc2 = GC.CollectionCount(2);
        compiled = System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds; from = Stopwatch.GetTimestamp();
    }
    [HarmonyPriority(Priority.Last)]
    static void Postfix()
    {
        if (done || TFGame.Instance?.Scene is not Level { Paused: false, Frozen: false } level) return;
        if (Stats.On) { Stats.Update(level); return; }
        if (level.Session.RoundLogic is QuestRoundLogic logic) for (int i = 0; i < 4; i++) logic.ExtraLives[i] = 5; else if (!CoopMod.Versus) return;
        // Only with both of the others alive: a dead bot costs nothing.
        if (level.GetPlayer(1) is not { Dead: false } || level.GetPlayer(2) is not { Dead: false }) return;
        double ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds; took.Add(ms); all++;
        var after = ThreadTimes.Read(); double compiling = System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds - compiled;
        bool moves = level.GetPlayer(1).State != Player.PlayerStates.Frozen;
        // Named: the long ones, and those that compiled for a while once the bots move.
        if (ms >= 16 || moves && compiling >= 2) Compiled.Long(all, began, DateTime.UtcNow);
        if (moves) compiledMoving += compiling;
        // Where a long one comes from: the game's code compiled on first use, or a collection.
        if (ms >= 16) CoopMod.Say(FormattableString.Invariant($"long update {all}, round {level.Session.RoundIndex + 1}{(level.GetPlayer(1).State == Player.PlayerStates.Frozen ? " before the bots move" : "")}, frame {(int)level.FrameCounter}: {ms:0.0} ms, of which {System.Runtime.JitInfo.GetCompilationTime(true).TotalMilliseconds - compiled:0.0} compiling; collections {GC.CollectionCount(0) - gc0}/{GC.CollectionCount(1) - gc1}/{GC.CollectionCount(2) - gc2}; its thread ran {after.Ran - thread.Ran:0.0} ms and waited for a core {after.Waited - thread.Waited:0.0} ms"));
        if (level.GetPlayer(1).State != Player.PlayerStates.Frozen) { moving++; worstMoving = Math.Max(worstMoving, ms); if (ms > 16.7) slow++; }
        if (moving < CoopMod.Seconds * 60) return;
        done = true; took.Sort();
        string At(double q) => took[(int)(q * (took.Count - 1))].ToString("0.00", CultureInfo.InvariantCulture);
        CoopMod.Say($"updates {took.Count}: median {At(.5)} ms, 90 % {At(.9)}, 99 % {At(.99)}, worst {At(1)}, mean {took.Average().ToString("0.00", CultureInfo.InvariantCulture)}; worst of the {moving} once the bots move {worstMoving.ToString("0.0", CultureInfo.InvariantCulture)}; over 16.7 ms once they move {slow}, compiling then {compiledMoving.ToString("0", CultureInfo.InvariantCulture)} ms");
        Compiled.Report();
        Console.WriteLine("[e2e] exit"); Engine.Instance.Exit();
    }
}

/// <summary>E2E_STATS=1: a level of Quest or Dark World (E2E_TOWER=quest:N or dark:N) played to its end or for E2E_COOP seconds,
/// with the lives the game gives: waves, what killed each archer, what the archers killed.</summary>
static class Stats
{
    internal static readonly bool On = Environment.GetEnvironmentVariable("E2E_STATS") == "1";
    static float frames; static int wave = -1, round = -1, kills, deaths; static bool over;
    static readonly bool[] down = new bool[4];
    /// <summary>E2E_BOSS=seconds: every boss dies that long into the level, for what its death does to the archers.</summary>
    static readonly float bossDies = float.TryParse(Environment.GetEnvironmentVariable("E2E_BOSS"), CultureInfo.InvariantCulture, out float b) ? b : 0f;
    static bool bossDead; static int bossHealth = -1;
    /// <summary>E2E_REAPER=seconds: the King Reaper comes that long into a Quest, on whatever tower.</summary>
    static readonly float reaperComes = float.TryParse(Environment.GetEnvironmentVariable("E2E_REAPER"), CultureInfo.InvariantCulture, out float r) ? r : 0f;
    static bool reaperCame; static KingReaper? reaper; static int reaperHealth;
    static void Reaper(Level level)
    {
        if (reaperComes <= 0f || Seconds < reaperComes) return;
        if (!reaperCame)
        {
            var control = level.Layers.Values.SelectMany(l => l.Entities).OfType<QuestControl>().FirstOrDefault(); if (control == null) return;
            reaperCame = true; level.Add(reaper = new KingReaper(control, new Vector2(160f, 120f), false, true, 1)); reaperHealth = 3; Say($"KingReaper comes at {Seconds:0} s");
        }
        if (reaper != null && reaper.Health != reaperHealth) { reaperHealth = reaper.Health; Say($"KingReaper is hurt at {Seconds:0} s, health {reaperHealth}"); }
    }
    static void Boss(Level level)
    {
        // What the archers do to a boss, all of it: Dreadwood's and the others' health is the round's.
        if (level.Session.RoundLogic is DarkWorldRoundLogic { MaxBossHealth: > 0 } fight && fight.BossHealth != bossHealth)
        { bossHealth = fight.BossHealth; Say($"boss health {bossHealth} of {fight.MaxBossHealth} at {Seconds:0} s"); }
        if (bossDies <= 0f || bossDead || Seconds < bossDies) return;
        var all = level[GameTags.DarkWorldBoss].OfType<DarkWorldBoss>().ToArray(); if (all.Length == 0 && reaper == null) return;
        bossDead = true;
        foreach (var b in all) { Say($"{b.GetType().Name} is killed at {Seconds:0} s, at {b.X:0},{b.Y:0}, archers at {string.Join(" ", level[GameTags.Player].Select(p => $"{(int)p.X},{(int)p.Y}"))}"); b.Hurt(Vector2.Zero, 100000, -1); if (b.Alive) b.Die(-1); if (b is CataclysmEye) b.State = 4; }
        // A shut boss is not hurt, hence Die; Cataclysm fights on for a minute without a life left: straight to its end.
        if (reaper != null) { Say($"KingReaper is killed at {Seconds:0} s, at {reaper.X:0},{reaper.Y:0}"); reaper.Die(-1); }
    }
    static Vector2? from; static string arrow = "";
    static float Seconds => frames / 60f;
    static void Say(FormattableString line) => Console.WriteLine("[stats] " + FormattableString.Invariant(line));

    internal static void Update(Level level)
    {
        if (over || level.Paused || level.Frozen) return;
        if (frames == 0f && level.Session.RoundLogic is QuestRoundLogic first && Environment.GetEnvironmentVariable("E2E_LIVES") is { Length: > 0 } given)
        {
            var each = Array.ConvertAll(given.Split(','), int.Parse); for (int i = 0; i < each.Length; i++) first.ExtraLives[i] = each[i];
            Say($"lives given {string.Join(" ", first.ExtraLives)}");
        }
        frames += Engine.TimeMult;
        if (level.Session.RoundLogic is QuestRoundLogic now)
            for (int i = 0; i < 4; i++)
            {
                bool dead = TFGame.Players[i] && level.GetPlayer(i) is not { Dead: false };
                if (dead != down[i]) Say($"P{i + 1} {(dead ? "is out" : "is back")} at {Seconds:0} s, lives left {string.Join(" ", now.ExtraLives)}");
                down[i] = dead;
            }
        if (level.Session.RoundLogic is QuestRoundLogic q && q.TotalWaves > 0 && q.CurrentWave != wave)
        { wave = q.CurrentWave; Say($"wave {wave + 1} of {q.TotalWaves} at {Seconds:0} s, lives left {string.Join(" ", q.ExtraLives)}"); }
        if (level.Session.RoundLogic is DarkWorldRoundLogic && level.Session.RoundIndex != round)
        { round = level.Session.RoundIndex; Say($"level {round + 1} at {Seconds:0} s, lives left {level.Session.DarkWorldState.ExtraLives}"); }
        Boss(level); Reaper(level);
        if (Seconds >= CoopMod.Seconds) End("time up");
    }

    internal static void End(string result)
    {
        if (over) return;
        over = true;
        Say($"end: {result}; {Seconds:0.0} s, wave {wave + 1}, level {round + 1}, deaths {deaths}, monsters killed {kills}");
        Console.WriteLine("[e2e] exit"); Engine.Instance.Exit();
    }

    [HarmonyPatch(typeof(Enemy), nameof(Enemy.Die), new[] { typeof(int), typeof(Arrow), typeof(Explosion), typeof(ShockCircle) })]
    static class KillPatch
    {
        static void Postfix(Enemy __instance, int killerIndex) { if (On && !over) { kills++; Say($"kill {__instance.GetType().Name} by P{killerIndex + 1} at {Seconds:0} s"); } }
    }

    [HarmonyPatch(typeof(Player), nameof(Player.Hurt), new[] { typeof(DeathCause), typeof(Vector2), typeof(int), typeof(SFX) })]
    static class HurtPatch
    {
        static void Prefix(Vector2 bounceFrom) => from = bounceFrom;
        static void Postfix() => from = null;
    }

    [HarmonyPatch(typeof(Player), nameof(Player.Die), new[] { typeof(Arrow) })]
    static class ArrowDeathPatch
    {
        static void Prefix(Arrow arrow) => Stats.arrow = $"{arrow.GetType().Name} of {(arrow.PlayerIndex < 0 ? "a monster" : $"P{arrow.PlayerIndex + 1}")}, {arrow.State}";
        static void Postfix() => arrow = "";
    }

    [HarmonyPatch(typeof(Player), nameof(Player.Die), new[] { typeof(DeathCause), typeof(int), typeof(bool), typeof(bool) })]
    static class DeathPatch
    {
        static void Prefix(Player __instance, DeathCause deathCause)
        {
            if (!On || over || __instance.Dead) return;
            deaths++;
            var p = __instance;
            // What is there: who the blow came from, else what stands closest.
            var near = new List<(float D, string Name)>();
            foreach (var tag in new[] { GameTags.Enemy, GameTags.PlayerCollider })
                foreach (var e in p.Level[tag])
                    if (e != p) near.Add((Vector2.Distance(e.Position, from ?? p.Position), e.GetType().Name));
            var who = near.OrderBy(n => n.D).Take(2).Select(n => FormattableString.Invariant($"{n.Name} {n.D:0}"));
            Say($"death P{p.PlayerIndex + 1} {deathCause}{(arrow.Length > 0 ? " (" + arrow + ")" : "")} near {string.Join(", ", who)}; at {p.X:0},{p.Y:0}, {p.State}, {(p.OnGround ? "on the ground" : "in the air")}, speed {p.Speed.X:0.0},{p.Speed.Y:0.0}, {Seconds:0} s");
        }
    }

    [HarmonyPatch] static class OverPatch
    {
        static IEnumerable<System.Reflection.MethodBase> TargetMethods() => new[] { typeof(QuestGameOver), typeof(QuestComplete), typeof(DarkWorldGameOver), typeof(DarkWorldComplete) }.SelectMany(t => AccessTools.GetDeclaredConstructors(t));
        static void Postfix(object __instance) { if (On) End(__instance.GetType().Name); }
    }
}
