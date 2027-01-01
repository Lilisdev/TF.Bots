using System;
using System.Linq;
using TF.Bots;

namespace TfBot.Tests;

/// <summary>The options without the game: what a list shows for a saved choice, and what a pick saves.</summary>
static class OptionChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var bots = new[] { ("lili.a", "ORACLE BOT 2025b6"), ("lili.b", "SWIRL BOT 3.1"), ("other.a", "ORACLE BOT 2025b6") };
        var names = BotOptions.Names(bots);
        check(names.Length == 4 && names[0] == "OFF" && names.Distinct().Count() == 4, "options: OFF, then each bot under a name of its own");
        check(Enumerable.Range(1, 3).All(i => BotOptions.IdAt(i, bots) == bots[i - 1].Item1 && BotOptions.NameOf(bots[i - 1].Item1, bots) == names[i]), "options: a pick is saved, and shown again, as that very bot");
        string?[] twice = [null, bots[0].Item1, bots[0].Item1, bots[1].Item1];
        check(!BotOptions.Taken(twice, 1) && BotOptions.Taken(twice, 2) && !BotOptions.Taken(twice, 3) && !BotOptions.Taken([null, null, null, null], 2), "options: never the same bot on two seats");
check(BotOptions.Next([null, bots[0].Item1, null, null], 2, bots) == bots[1].Item1 && BotOptions.Next([null, bots[0].Item1, bots[2].Item1, null], 2, bots) == null && BotOptions.Next(twice, 1, bots) == bots[2].Item1, "options: the next bot is one no other seat has, then OFF");
        check(BotOptions.Version(67, null) == "4 FRAMES" && BotOptions.Version(67, [["67", "950M/S", "9.5"]]) == "4 FRAMES  950M/S  9.5" && BotOptions.Version(67, [["67", "-", "9.5"]]) == "4 FRAMES  9.5", "options: a version says its reaction time, its CPU and its rating");
        check(BotOptions.IdAt(0, bots) == null && BotOptions.NameOf(null, bots) == "OFF" && BotOptions.IdAt(9, bots) == null, "options: OFF seats nobody");
        var kinds = new[] { ("old.oracle", "ORACLE", true), ("old.lone", "LONE", true), ("lili.oracle", "ORACLE", false), ("me.oracle", "ORACLE", false) };
        check(BotOptions.Offered(kinds, [null]).Select(k => k.Id).SequenceEqual(new[] { "lili.oracle", "me.oracle" }), "options: the bots to pick are files, not the built-in ones");
        check(BotOptions.Offered(kinds, ["old.oracle"]).Any(k => k.Id == "old.oracle"), "options: unless a seat still plays it");
        check(Enumerable.Range(1, 8).Select(BotOptions.Most).SequenceEqual(new[] { 1, 1, 2, 3, 4, 5, 6, 7 }), "options: one core a bot, one for the game, and always one bot");
        check(BotOptions.SeatHint(8).StartsWith("A CONTROLLER") && BotOptions.SeatHint(3).Contains("FOR 2 BOTS") && BotOptions.SeatHint(2).Contains("FOR 1 BOT:"), "options: the page says when a bot has no core");
        check(BotOptions.NameOf("gone.bot", bots) == "OFF", "options: a bot whose file is gone shows OFF");
        check(BotOptions.Reactions.SequenceEqual(new[] { 0, 33, 67, 100 }) && BotOptions.ReactionNames.SequenceEqual(new[] { "0 FRAMES", "2 FRAMES", "4 FRAMES", "6 FRAMES" }) && BotOptions.DefaultReaction == 67
            && BotOptions.Reaction(50) == 67 && BotOptions.Reaction(10) == 33 && BotOptions.Reaction(-1) == 67 && BotOptions.Reaction(200) == 67, "options: 0, 2, 4, 6 frames");
        check(BotOptions.Cpus.SequenceEqual(new[] { 0, 12, 6, 2 }) && BotOptions.CpuNames.SequenceEqual(new[] { "300K A SECOND", "150K A SECOND", "75K A SECOND", "30K A SECOND" }) && BotOptions.Cpu(5) == 0 && BotOptions.Cpu(6) == 6
            && BotOptions.CpuName(2) == "30K A SECOND" && BotOptions.CpuName(99) == "300K A SECOND", "options: BOT CPU, 300K nodes a second by default");
        check(BotOptions.NodesFor(0, 0) == 300_000 && BotOptions.NodesFor(6, 0) == 75_000 && BotOptions.NodesFor(0, 50_000) == 50_000 && BotOptions.NodesFor(2, 50_000) == 30_000, "options: a bot gets what it was made with, never more than BOT CPU");
        check(BotOptions.Fits(0, 0, 0) && BotOptions.Fits(0, 0, 400_000) && !BotOptions.Fits(0, 0, 200_000) && BotOptions.Fits(0, 100_000, 200_000) && !BotOptions.Fits(6, 0, 1e9) && BotOptions.Fits(6, 75_000, 1e9),
            "options: a bot is offered when what it asks fits BOT CPU and what this device gives; only bots that ask less on a slower one (1/1)");
        check(BotOptions.Reactions.All(ms => BotOptions.Reaction(ms) == ms) && BotOptions.Reaction(10) == 33 && BotOptions.Reaction(40) == 33 && BotOptions.Reaction(75) == 100 && new[] { -1, 200, 9999 }.All(ms => BotOptions.Reaction(ms) == 67), "options: a time saved in milliseconds becomes its even frames; -1 or more than 6 frames, 4 frames");
        check(BotOptions.Label("A", "3.0a", false, false) == "A 3.0A" && BotOptions.Label("A", "3.0", false, true) == "A*" && BotOptions.Label("A", "3.0", true, true) == "A**" && BotOptions.Label("A", "", false, false) == "A", "options: * for a bot that is updated, ** for one that changes by itself, else its number");
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory); while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "mod", "meta.json"))) dir = dir.Parent;
        string mod = System.IO.Path.Combine(dir!.FullName, "mod"), meta = (string)System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(System.IO.Path.Combine(mod, "meta.json")))!["version"]!;
        check(System.IO.File.ReadAllText(System.IO.Path.Combine(mod, "TF.BotLoader.csproj")).Contains($"<Version>{meta}</Version>"), $"the mod's version is the same in its two files ({meta})");
    }
}
