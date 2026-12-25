using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using FortRise;
using HarmonyLib;
using Microsoft.Extensions.Logging;
using Monocle;
using TowerFall;

namespace TfBotsE2E;

/// <summary>Test-only mod (E2E_AHEAD=1, never shipped; it knows nothing of TF.Bots). It times the game's updates, notes the buttons player 2's
/// archer really used, and once back at the main menu plays the match TF.Replay recorded and compares: buttons used in the match, buttons
/// recorded, buttons used in the replay. Lines start with "[ahead] ".</summary>
public sealed class AheadMod : Mod
{
    internal static readonly bool On = Environment.GetEnvironmentVariable("E2E_AHEAD") == "1";
    public AheadMod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        if (On) context.Harmony.PatchAll(typeof(AheadMod).Assembly);
    }
}

internal static class Watch
{
    static Type Find(string assembly, string type) => AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == assembly).GetType(type) ?? throw new MissingMemberException(type);
    static readonly Type inputs = Find("TF.Replay.Domain", "TF.Replay.Domain.PlaybackInputs"), services = Find("TF.Replay.Domain", "TF.Replay.Domain.ServiceCollections"),
        playback = Find("TF.Replay.Domain", "TF.Replay.Domain.StandalonePlayback"), driver = Find("TF.Replay.Patchs", "TF.Replay.Patchs.Scene.LevelPlaybackDriver");
    static object Api => services.GetMethod("ResolveApi")!.Invoke(null, null)!;
    internal static bool Replaying => playback.GetProperty("IsActive")!.GetValue(null) is true;
    internal static bool Given => inputs.GetField("CurrentFlat")!.GetValue(null) != null;
    internal static InputState Recorded(int seat) => (InputState)inputs.GetMethod("ForSeat")!.Invoke(null, [seat])!;
    static int Records => (int)Api.GetType().GetProperty("RecordCount")!.GetValue(Api)!;

    static readonly FieldInfo used = AccessTools.Field(typeof(Player), "input");
    static readonly Dictionary<int, InputState> match = new();
    static int before, replayed, replayedWrong, pressed, over;
    static bool started, done, diverged;
    static InputState due; static bool hasDue;
    static readonly List<double> updates = new();
    static long from;

    static void Say(string line) => Console.WriteLine("[ahead] " + line);
    static bool Same(in InputState a, in InputState b) => a.MoveX == b.MoveX && a.MoveY == b.MoveY && a.AimAxis == b.AimAxis && a.JumpCheck == b.JumpCheck && a.JumpPressed == b.JumpPressed
        && a.ShootCheck == b.ShootCheck && a.ShootPressed == b.ShootPressed && a.DodgeCheck == b.DodgeCheck && a.DodgePressed == b.DodgePressed;
    static bool Any(in InputState a) => a.JumpPressed || a.ShootPressed || a.DodgePressed || a.MoveX != 0;

    internal static void UpdateStarts() => from = Stopwatch.GetTimestamp();
    internal static void UpdateEnds()
    {
        if (!started && Engine.Instance?.Scene is Level { Frozen: false, Paused: false } level && level.GetPlayer(1) is Player { Dead: false } p && p.State != Player.PlayerStates.Frozen)
            updates.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
        if (started && !done && Replaying && Engine.Instance?.Scene is Level && replayed > 0 && !Given && ++over > 60) End();
    }

    internal static void LevelStarts() { before = Records; hasDue = Replaying && Given; if (hasDue) due = Recorded(1); }
    internal static void LevelEnds(Level level)
    {
        if (level.GetPlayer(1) is not Player p || p.Dead || p.State == Player.PlayerStates.Frozen || level.Frozen) return;
        var now = (InputState)used.GetValue(p)!;
        if (!Replaying) { int n = Records; if (!started && n == before + 1) match[n - 1] = now; return; }
        if (driver.GetField("_divergenceReported", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null) is true && !diverged) { diverged = true; Say($"the replay left the match after {replayed} frames"); }
        if (!hasDue) return;
        replayed++; if (Any(due)) pressed++;
        if (!Same(due, now)) replayedWrong++;
    }

    /// <summary>Back at the main menu after the match.</summary>
    internal static bool Replay()
    {
        if (started) return done;
        started = true;
        updates.Sort();
        Say(FormattableString.Invariant($"updates: {updates.Count}, over 40 ms {updates.Count(u => u > 40)}, median {updates[updates.Count / 2]:0.0} ms, worst {updates[^1]:0.0} ms"));
        string root = Path.Combine(AppContext.BaseDirectory, "Saves/TF.Replay/Replays");
        var file = Directory.EnumerateFiles(root, "*.tow", SearchOption.AllDirectories).OrderBy(File.GetLastWriteTimeUtc).Last();
        string? failure = Api.GetType().GetMethod("StartPlayback")!.Invoke(Api, [Path.GetRelativePath(root, file)]) as string;
        if (failure != null) { Say("FAIL replay: " + failure); return done = true; }
        var get = Api.GetType().GetMethod("GetInputsAtFrame")!; int compared = 0, wrong = 0, active = 0;
        foreach (var (frame, played) in match)
        {
            if (get.Invoke(Api, [frame]) is not int[] flat) continue;
            compared++; if (Any(played)) active++;
            if (!Same(played, (InputState)inputs.GetMethod("Decode")!.Invoke(null, [flat, 1])!)) wrong++;
        }
        Say($"recorded: {compared} frames compared, {active} with a button, {wrong} different from the match");
        return false;
    }

    static void End()
    {
        done = true;
        Say($"replayed: {replayed} frames compared, {pressed} with a button, {replayedWrong} different from the recording, left the match: {diverged}");
        Say("done"); Console.WriteLine("[e2e] exit"); Engine.Instance?.Exit();
    }

    internal static void Safe(Action what) { try { what(); } catch (Exception e) { if (!done) { done = true; Say("FAIL " + e.ToString().Replace("\n", " | ")); } } }
}

[HarmonyPatch(typeof(TFGame), "Update")]
static class AheadUpdate
{
    [HarmonyPriority(Priority.First)] static void Prefix() => Watch.Safe(Watch.UpdateStarts);
    [HarmonyPriority(Priority.Last)] static void Postfix() => Watch.Safe(Watch.UpdateEnds);
}

[HarmonyPatch(typeof(Level), nameof(Level.Update))]
static class AheadLevel
{
    [HarmonyPriority(Priority.First)] static void Prefix() => Watch.Safe(Watch.LevelStarts);
    // After TF.Replay's own postfix, which adds the record of this update.
    [HarmonyPriority(Priority.Last)] static void Postfix(Level __instance) => Watch.Safe(() => Watch.LevelEnds(__instance));
}

/// <summary>A one-point match, and the scripted player 1 leaves player 2's buttons to be judged: the replay gives its own buttons to
/// the keyboard and the pads only, so this test pad reads them itself.</summary>
[HarmonyPatch(typeof(Session), nameof(Session.StartGame))]
static class AheadShort { static void Prefix(Session __instance) { if (!Watch.Replaying) __instance.MatchSettings.MatchLength = MatchSettings.MatchLengths.Instant; } }

static class AheadPlayer1
{
    static Type Pad => AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "TfBotsE2E.Player1").GetType("TfBotsE2E.Pad")!;

    [HarmonyPatch]
    static class Buttons
    {
        static MethodBase TargetMethod() => Pad.GetMethod("GetState")!;
        static bool Prefix(ref InputState __result) { if (!Watch.Replaying) return true; __result = Watch.Recorded(0); return false; }
    }

    /// <summary>As TF.Replay does for the keyboard: the rounds' results are confirmed by themselves.</summary>
    [HarmonyPatch]
    static class Confirm
    {
        static MethodBase TargetMethod() => Pad.GetProperty("MenuConfirm")!.GetMethod!;
        static bool Prefix(ref bool __result) { if (!Watch.Replaying) return true; __result = Engine.Instance?.Scene is Level && Watch.Given; return false; }
    }

    /// <summary>Player 1 would leave the game at the main menu: the replay first.</summary>
    [HarmonyPatch]
    static class Menu
    {
        static MethodBase TargetMethod() => Pad.Assembly.GetType("TfBotsE2E.Script")!.GetMethod("Menu", BindingFlags.NonPublic | BindingFlags.Static)!;
        static bool Prefix(MainMenu menu)
        {
            bool matchDone = Pad.Assembly.GetType("TfBotsE2E.Script")!.GetField("matchDone", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null) is true;
            if (!matchDone || menu.State != MainMenu.MenuState.Main) return true;
            bool leave = false; Watch.Safe(() => leave = Watch.Replay());
            return leave;
        }
    }
}
