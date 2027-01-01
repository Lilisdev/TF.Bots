using System;
using System.Collections.Generic;
using System.Diagnostics;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>"May be slow on this device" (user, 25/12): said where a bot is chosen, never a refusal. A bot that searches is tried while the menu is
/// shown, one plan at a time beside it; any other is timed when it plays. NOVA is never said slow: it held 59 pictures a second on the
/// phone where ORACLE fell to 11.</summary>
internal static class BotCosts
{
    internal const string Text = "MAY BE SLOW ON THIS DEVICE";
    /// <summary>TFBOTS_PREVIEW=slowdevice (tests): every time counts 40 times.</summary>
    static readonly double times = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("slowdevice") ? 40 : 1;
    static readonly Dictionary<string, BotCost> known = new(StringComparer.Ordinal);
    static string? trying; static BotTrial? trial; static BotWork? work; static bool planning; static double took; static int searched;

    static double Now => Stopwatch.GetTimestamp() * 1000.0 / Stopwatch.Frequency;

    /// <summary>False until it is known: the first asking starts the trial.</summary>
    internal static bool MayBeSlow(BotKind? kind)
    {
        if (kind == null) return false;
        if (known.TryGetValue(kind.Id, out var cost)) return cost.Slow == true;
        if (trying == null && BotRegistry.IsSearch(kind)) Try(kind);
        return false;
    }

    static void Try(BotKind kind) { known[kind.Id] = new BotCost(); trying = kind.Id; trial = new BotTrial(kind.Search ?? BotSearchSetup.Mod); }
    internal static bool Search(BotKind kind) => BotRegistry.IsSearch(kind);
    /// <summary>Search nodes a second this device was found to give that bot (BotCost.NodesHere); 0: not known yet.</summary>
    internal static double NodesHere(string id) => known.TryGetValue(id, out var c) ? c.NodesHere : 0;

    /// <summary>One decision of a bot that plays through its brain. Many only repeat the last buttons: each time counted is the longest of
    /// <see cref="Together"/> in a row.</summary>
    internal static void Played(BotKind kind, IBotBrain brain, double ms)
    {
        // NOVA is timed as the others: it thinks on the game thread (critique 1/1).
        if (!longest.TryGetValue(kind.Id, out var l)) l = (0, 0);
        l = (l.N + 1, Math.Max(l.Ms, ms));
        if (l.N >= Together) { Add(kind.Id, l.Ms); l = (0, 0); }
        longest[kind.Id] = l;
    }
    const int Together = 4;
    static readonly Dictionary<string, (int N, double Ms)> longest = new(StringComparer.Ordinal);

    static void Add(string id, double ms, int nodes = 0)
    {
        if (!known.TryGetValue(id, out var cost)) known[id] = cost = new BotCost();
        if (cost.Slow != null) return;
        cost.Add(ms * times, Now, nodes);
        if (cost.Slow is bool slow) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] {BotRegistry.Find(id)?.Name ?? id} {(slow ? "may be slow" : "is fast enough")} on this device: {cost.Usual:0.00} ms a decision") + (cost.NodesHere > 0 ? FormattableString.Invariant($", {cost.NodesHere:0} search nodes a second") : ""));
    }

    /// <summary>The menu's update: the plan started before is counted, the next one starts.</summary>
    internal static void Menu()
    {
        // Every bot that searches is tried in advance, one after the other, while the menu is shown (1/1).
        if (trying == null && work is not { Done: false })
            foreach (var k in BotRegistry.For(BotModes.Versus))
                if (BotRegistry.IsSearch(k) && !known.ContainsKey(k.Id)) { Try(k); break; }
        if (trying == null || work is { Done: false }) return;
        if (planning) { planning = false; work!.Wait(); Add(trying, took, searched); }
        if (known[trying].Slow != null) { trying = null; trial = null; return; }
        planning = true;
        (work ??= new BotWork(() => { long from = Stopwatch.GetTimestamp();  searched = trial!.Plan(); took = Stopwatch.GetElapsedTime(from).TotalMilliseconds; })).Start();
    }

    /// <summary>A trial that fails says nothing about the device: that bot is left without a warning.</summary>
    internal static void GiveUp() { planning = false; trying = null; trial = null; }

    /// <summary>The bot chosen on this line of TF.Bots' options (its title), if it is one of the seats'.</summary>
    internal static BotKind? ChosenOn(string? title)
    {
        for (int seat = 1; seat < 4; seat++)
            if (title == BotSettings.SeatTitle(seat).ToUpperInvariant()) return BotRegistry.Find(TfBotsMod.Instance?.GetSettings<BotSettings>()?.Seat(seat));
        return null;
    }

    static readonly HashSet<string> shown = new();
    /// <summary>Above the page's own explanation, which is at the bottom of the screen.</summary>
    internal static void Draw(OptionsButton line, string? title)
    {
        if (!line.Selected || ChosenOn(title) is not { } kind || !MayBeSlow(kind)) return;
        float top = (line.Scene as MainMenu)?.UILayer.Camera.Y ?? 0f;
        Monocle.Draw.OutlineTextCentered(TFGame.Font, Text, new Vector2(160f, top + 200f), Orange, Color.Black);
        if (shown.Add(kind.Id)) Console.WriteLine($"[TF.Bots] shown: {Text} for {kind.Name}");
    }
    static readonly Color Orange = Calc.HexToColor("FF9A3C");
}

[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.Update))]
internal static class BotTrialPatch
{
    static bool said;
    static void Postfix()
    {
        try { BotCosts.Menu(); }
        catch (Exception e) { BotCosts.GiveUp(); if (!said) Console.WriteLine("[TF.Bots] bot trial: " + e); said = true; }
    }
}

[HarmonyPatch(typeof(OptionsButton), nameof(OptionsButton.Render))]
internal static class SlowBotPatch
{
    static bool said;
    static void Postfix(OptionsButton __instance, string ___title)
    {
        try { BotCosts.Draw(__instance, ___title); }
        catch (Exception e) { if (!said) Console.WriteLine("[TF.Bots] bot warning: " + e); said = true; }
    }
}
