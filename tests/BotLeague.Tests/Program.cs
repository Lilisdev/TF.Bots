using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TF.HyperfoldBotLeague;
using TfBot;
using Rung = TF.HyperfoldBotLeague.Ladder.Rung;

int checks = 0, failures = 0;
void Check(bool ok, string what) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + what); } }

var root = new DirectoryInfo(AppContext.BaseDirectory); while (!File.Exists(Path.Combine(root!.FullName, "bot-league", "meta.json"))) root = root.Parent;
string At(params string[] p) => Path.Combine([root!.FullName, .. p]);
var ranks = Ladder.Read(File.ReadAllText(At("bot-league", "ranks.json")));
var shipped = Directory.GetFiles(At("hyperfold-bots", "bots"), "*.tfbot").Select(f => TfBotReader.Read(File.ReadAllBytes(f))).Where(b => b.Modes.HasFlag(TfBotModes.Versus)).Select(b => b.Id).ToHashSet();
Check(ranks.Count > 0 && ranks.All(r => shipped.Contains(r.Id)), "every rated bot is one of ours, and plays Versus: " + string.Join(", ", ranks.Select(r => r.Id).Except(shipped)));
Check(ranks.All(r => r.ReactionMs is >= 0 and <= 500 && r.Rating is >= 100 and <= 3000) && ranks.Select(r => (r.Id, r.ReactionMs)).Distinct().Count() == ranks.Count, "each rating is read once and makes sense");

var three = new List<Rung> { new("a", 0, 1000), new("b", 0, 1050), new("c", 0, 1500) }; var all = new HashSet<string> { "a", "b", "c" };
Check(Ladder.Pick(1000, three, all, null)?.Id == "a", "the closest bot");
Check(Ladder.Pick(1000, three, all, "a")?.Id == "b", "another one, as close, after it");
Check(Ladder.Pick(1500, three, all, "c")?.Id == "c", "the same again when no other is of the level");
Check(Ladder.Pick(1000, three, new HashSet<string> { "c" }, null)?.Id == "c", "only bots of this device");
Check(Ladder.Pick(1000, three, new HashSet<string>(), null) == null, "none: no match");
Check(Ladder.Pick(5, three, all, null)?.Id == "a" && Ladder.Pick(2999, three, all, null)?.Id == "c", "below and above them all: the weakest, the strongest");

Check(Math.Abs(Ladder.After(1000, 0, 1000, true) - 1060) < 1e-9 && Math.Abs(Ladder.After(1000, 0, 1000, false) - 940) < 1e-9, "a first match against an equal: 60 points");
Check(Math.Abs(Ladder.After(1000, 20, 1000, true) - 1016) < 1e-9, "16 after twenty matches");
Check(Ladder.After(1000, 20, 1400, true) - 1000 > Ladder.After(1000, 20, 600, true) - 1000, "beating a stronger bot is worth more");
Check(Ladder.After(double.NaN, 0, 1000, true) is >= 1000 and < 1100 || Ladder.After(double.NaN, 0, 1000, true) == Ladder.Start, "a broken save gives a level again");
Check(Ladder.Clean(1e9) == Ladder.Most && Ladder.Clean(-5) == Ladder.Least && Ladder.Clean(double.NaN) == Ladder.Start, "a level out of bounds is brought back");
Check(Ladder.Text(1035) is "10.4" or "10.3" && Ladder.Change(1000, 1032) == "+0.3" && Ladder.Change(1000, 968) == "-0.3" && Ladder.Change(1000, 1000) == "+0.0", "as it is written");

// A player of a fixed strength meets bots close to it after some twenty matches, whatever the start.
foreach (int strength in new[] { 900, 1300, 1700 })
{
    var luck = new Random(7); double level = Ladder.Start; string? last = null; var met = new List<int>();
    for (int n = 0; n < 60; n++)
    {
        var foe = Ladder.Pick(level, ranks, shipped, last)!; last = foe.Id; if (n >= 20) met.Add(foe.Rating);
        level = Ladder.After(level, n, foe.Rating, luck.NextDouble() < 1 / (1 + Math.Pow(10, (foe.Rating - strength) / 400.0)));
    }
    Check(Math.Abs(met.Average() - strength) < 150, $"a player worth {strength} meets bots worth {met.Average():0} on average");
}

string Version(string file) => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!["version"]!.ToString();
Check(File.ReadAllText(At("bot-league", "TF.HyperfoldBotLeague.csproj")).Contains($"<Version>{Version(At("bot-league", "meta.json"))}</Version>"), "the league's version is the same in its two files");
// TF.Bots asks for the versions that are here.
foreach (var (name, folder) in new[] { ("TF.BotLoader", "mod"), ("TF.HyperfoldBots", "hyperfold-bots"), ("TF.HyperfoldBotLeague", "bot-league") })
    Check(File.ReadAllText(At("tf-bots", "meta.json")).Contains($"\"{name}\", \"version\": \"{Version(At(folder, "meta.json"))}\""), $"TF.Bots asks for the {name} of this repository");
Check(!File.ReadAllText(At("tf-bots", "meta.json")).Contains("\"dll\""), "TF.Bots has no code");
Console.WriteLine($"{checks - failures}/{checks} checks passed");
return failures == 0 ? 0 : 1;
