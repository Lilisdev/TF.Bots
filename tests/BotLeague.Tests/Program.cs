using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BotRating;
using TfBot;
using Rung = BotRating.Ladder.Rung;

int checks = 0, failures = 0;
void Check(bool ok, string what) { checks++; if (!ok) { failures++; Console.WriteLine("FAIL " + what); } }

var root = new DirectoryInfo(AppContext.BaseDirectory); while (!File.Exists(Path.Combine(root!.FullName, "bot-league", "meta.json"))) root = root.Parent;
string At(params string[] p) => Path.Combine([root!.FullName, .. p]);
var ranks = Ladder.Read(File.ReadAllText(At("bot-league", "ranks.json")));
var shipped = Directory.GetFiles(At("hyperfold-bots", "bots"), "*.tfbot").Select(f => TfBotReader.Read(File.ReadAllBytes(f))).Where(b => b.Modes.HasFlag(TfBotModes.Versus)).Select(b => b.Id).ToHashSet();
Check(ranks.Count > 0 && ranks.All(r => shipped.Contains(r.Id)), "every rated bot is one of ours, and plays Versus: " + string.Join(", ", ranks.Select(r => r.Id).Except(shipped)));
// The reference reaction time: 4 frames, 67 ms, since the ratings were measured again with even frames (1/1).
const int Mid = 67;
// ebe1kenobi's bots read the game as it is, with no reaction time (1/1): rated at 0 frames only, never met by a person, shown in the roster.
var own = Directory.GetFiles(At("hyperfold-bots", "bots"), "*.tfbot").Select(f => TfBotReader.Read(File.ReadAllBytes(f))).Where(b => b.Brain.Kind.StartsWith("ebe1kenobi.", StringComparison.Ordinal)).Select(b => b.Id).ToHashSet();
Check(shipped.All(id => ranks.Any(r => r.Id == id && r.ReactionMs == (own.Contains(id) ? 0 : Mid))), "every bot of ours that plays Versus has a rating: " + string.Join(", ", shipped.Where(id => !ranks.Any(r => r.Id == id && r.ReactionMs == (own.Contains(id) ? 0 : Mid)))));
Check(ranks.All(r => r.ReactionMs is >= 0 and <= 500 && r.Rating is >= 0 and <= 3000) && ranks.Select(r => (r.Id, r.ReactionMs, r.Version)).Distinct().Count() == ranks.Count, "each rating is read once and makes sense");

var three = new List<Rung> { new("a", 50, 1000), new("b", 50, 1050), new("c", 100, 1600) }; var all = new HashSet<string> { "a", "b", "c" };
Check(Ladder.Pick(1000, three, all, null)?.Id == "a", "the closest bot");
Check(Ladder.Pick(1000, three, all, "a")?.Id == "b", "another one, as close, after it");
Check(Ladder.Pick(1600, three, all, "c")?.Id == "c", "the same again when no other is of the level");
Check(Ladder.Pick(1450, three, all, "c")?.Id == "b", "another, up to 450 further, rather than the same twice");
Check(Ladder.Pick(1000, three, new HashSet<string> { "c" }, null)?.Id == "c", "only bots of this device");
Check(Ladder.Pick(1000, three, new HashSet<string>(), null) == null, "none: no match");
Check(Ladder.Pick(5, three, all, null)?.Id == "a" && Ladder.Pick(2999, three, all, null)?.Id == "c", "below and above them all: the weakest, the strongest");

Check(Ladder.Pick(1200, [new("a", 0, 1200), new("a", 25, 1190), new("b", 50, 500)], all, null) is { Id: "b", ReactionMs: 50 } && Ladder.Pick(1200, [new("a", 0, 1200)], all, null) == null, "a person never meets a bot faster than 50 ms, however close its rating");
Check(Enumerable.Range(0, 31).All(k => Ladder.Pick(100 * k, ranks, shipped, null)!.ReactionMs >= 50), "nor with the ratings shipped, at any level");

// Glickman's example, on our scale: every distance and deviation twice as large.
double W(double r) => 1000 + Glicko.Spread * (r - 1000);
var paper = new Glicko(1000, 2 * 200, .06).After((W(900), 2 * 30, 1), (W(1050), 2 * 100, 0), (W(1200), 2 * 300, 0));
Check(Math.Abs(paper.Rating - W(964.06)) < .02 && Math.Abs(paper.Deviation - 2 * 151.52) < .02 && Math.Abs(paper.Volatility - .05999) < .00001, $"Glickman's own example ({paper})");
var fresh = Glicko.New; var old = new Glicko(1000, 120, .06);
Check(fresh.After() == fresh && Ladder.Text(fresh.Rating) == "0.0", "a player starts at 0.0, and no match changes nothing");
fresh = new Glicko(1000, Glicko.StartDeviation, .06);
double first = Ladder.After(fresh, 1000, true).Rating - 1000, later = Ladder.After(old, 1000, true).Rating - 1000;
Check(first > 5 * later && later > 0 && Math.Abs(first + Ladder.After(fresh, 1000, false).Rating - 1000) < 1e-6, $"the first match moves the rating most ({first:0}, then {later:0}), as much down as up");
Check(Ladder.After(fresh, 1000, true).Deviation < Glicko.StartDeviation, "each match makes it surer");
Check(Ladder.Counted(1600, 0) == 1600 && Math.Abs(Ladder.Counted(1600, .1) - 1540) < 1e-6 && Ladder.Counted(1600, 1) == 1000 && Ladder.Counted(1600, 7) == 1000 && Ladder.Counted(1600, double.NaN) == 1600, "a bot that struggled counts for less, in proportion");
foreach (bool won in new[] { true, false }) Check(Ladder.After(old, Ladder.Counted(1100, .5), won).Rating < Ladder.After(old, 1100, won).Rating, $"against a bot that struggled, {(won ? "a win brings less" : "a loss costs more")}");
Check(Ladder.After(old, 1400, true).Rating > Ladder.After(old, 600, true).Rating, "beating a stronger bot is worth more");
foreach (var broken in new[] { new Glicko(double.NaN, double.NaN, double.NaN), new Glicko(1e9, 0, -1), new Glicko(-5, 1e9, 1e9), default })
    foreach (bool won in new[] { true, false }) { var g = Ladder.After(broken, 1500, won); Check(g.Rating is >= Ladder.Least and <= Ladder.Most && g.Deviation is >= 60 and <= 700 && double.IsFinite(g.Volatility), $"a broken save gives a rating again ({broken} to {g})"); }
Check(Ladder.Clean(1e9) == Ladder.Most && Ladder.Clean(-5) == Ladder.Least && Ladder.Clean(double.NaN) == Ladder.Start, "a level out of bounds is brought back");
Check(Ladder.After(Glicko.New, 726, false).Rating == 0, "a player at 0 who loses stays at 0");
// On the wider scale a first win may pass the bot beaten: the rating is hidden until the placements end.
var won1 = Ladder.After(Glicko.New, 726, true).Rating; Check(won1 is > 300 and < 726 + Glicko.StartDeviation / 2, $"a first win moves a player up at once, not far past the bot beaten ({won1:0})");
// The ten of the reference (PROTEAN, rated too since 1/1, is not one of them: it changes by itself).
var ten = new HashSet<string> { "lili.vanguard", "lili.echo", "lili.oracle", "lili.pebble", "lili.nnue-prophet", "lili.hammer", "lili.ricochet", "lili.nn-shaper", "lili.warden", "lili.berserker" };
Check(Math.Abs(ranks.Where(r => r.ReactionMs == Mid && r.Version == null && ten.Contains(r.Id)).Average(r => r.Rating) - 1000) < 1, "1000 is the average of our ten bots at 4 frames");
Check(Ladder.FromBefore(new Glicko(1318, 90, .06)) == new Glicko(1000, 90, .06) && Ladder.FromBefore(new Glicko(200, 90, .06)).Rating == 0 && Ladder.FromBefore(new Glicko(double.NaN, 90, .06)).Rating == 0, "a rating of the scale before is moved as the bots were, never below 0");
Check(Ladder.Widen(new Glicko(1100, 90, .06)) == new Glicko(1200, 180, .06) && Ladder.Widen(new Glicko(400, 90, .06)).Rating == 0 && Ladder.Widen(new Glicko(1000, 90, .06)).Rating == 1000, "a rating of before the spread goes twice as far from 1000, never below 0");
Check(Ladder.Text(1035) is "10.4" or "10.3" && Ladder.Change(1000, 1032) == "+0.3" && Ladder.Change(1000, 968) == "-0.3" && Ladder.Change(1000, 1000) == "+0.0", "as it is written");

// A player of a fixed strength meets bots close to it after some twenty matches, whatever the start.
// The same three players as on the scale before 31/12 (900, 1200, 1450), moved and spread as the bots were.
foreach (int strength in new[] { 900, 1200, 1450 }.Select(x => (int)W(x - Ladder.Lower)))
{
    var luck = new Random(7); var level = Glicko.New; string? last = null; var met = new List<int>();
    for (int n = 0; n < 60; n++)
    {
        var foe = Ladder.Pick(level.Rating, ranks, shipped, last)!; last = foe.Id; if (n >= 20) met.Add(foe.Rating);
        level = Ladder.After(level, foe.Rating, luck.NextDouble() < 1 / (1 + Math.Pow(10, (foe.Rating - strength) / (400.0 * Glicko.Spread))));
    }
    // Under every bot a person meets, the weakest ones are met: nearest to them, not to the player (1/1: ECHO dc153c leaves no bot near 164).
    int weakest = ranks.Where(r => r.Version == null && r.ReactionMs >= Ladder.LeastReaction).Min(r => r.Rating), aim = Math.Max(strength, weakest);
    Check(Math.Abs(met.Average() - aim) < 150 * Glicko.Spread, $"a player worth {strength} meets bots worth {met.Average():0} on average (the weakest {weakest})");
}

// The next bot is drawn among those of the level, and none of the three met last comes back while another is as near (critique 1/1).
foreach (int rating in new[] { 50, 700, 1000, 1240, 2200 })
{
    var met = new List<string>(); var seen = new HashSet<string>(); var luck = new Random(5); string? before = null; double closest = Math.Abs(Ladder.Pick(rating, ranks, shipped, null)!.Rating - rating);
    for (int n = 0; n < 40; n++)
    {
        var foe = Ladder.Draw(rating, ranks, shipped, met, luck)!; seen.Add(foe.Id);
        Check(foe.Id != before && foe.ReactionMs >= Ladder.LeastReaction && Math.Abs(foe.Rating - rating) <= closest + Ladder.Apart, $"drawn for {rating}: another bot of the level ({foe.Id} {foe.Rating})");
        before = foe.Id; met.Remove(foe.Id); met.Add(foe.Id); if (met.Count > 3) met.RemoveAt(0);
    }
    Check(seen.Count >= (rating is 1000 or 1240 ? 4 : 2), $"a player worth {rating} meets {seen.Count} bots");
}
{
    var easy = new Progress { Streak = 4, BestStreak = 4, Matches = 20, Wins = 9 }; easy.Played("a", 0, true, easy: true);
    Check(easy is { Streak: 4, Wins: 10 } && easy.BestRating == easy.Skill.Rating, "a win too easy leaves the streak"); easy.Played("a", 0, false, easy: true); Check(easy.Streak == 0, "a defeat ends it");
}

// Under the weakest bot, a player still meets more than one (1/1).
{
    string? last = null; var seen = new HashSet<string>();
    for (int n = 0; n < 6; n++) { var foe = Ladder.Pick(50, ranks, shipped, last)!; seen.Add(foe.Id); Check(foe.Id != last, $"never the same bot twice in a row, even at the bottom ({foe.Id})"); last = foe.Id; }
    Check(seen.Count >= 2, $"a player worth 50 meets {seen.Count} bots");
}
var variants = Ladder.Read("""[{"id":"a","reactionMs":67,"rating":1000},{"id":"a","reactionMs":67,"rating":700,"nodesPerSecond":75000},{"id":"a","reactionMs":67,"rating":600,"version":"0.9","nodesPerSecond":75000}]""");
Check(variants[1].Nodes == 75000 && variants[0].Nodes == null, "ranks.json: a variant says its nodes a second");
Check(Ladder.Read("""[{"id":"a","reactionMs":67,"rating":1,"instructions":1234567890}]""")[0].Instructions == 1234567890 && variants[0].Instructions == null, "ranks.json: the instructions measured; none: not measured");
Check(Ladder.Cpu(null) == "-" && Ladder.Cpu(400_000) == "1M/S" && Ladder.Cpu(949_600_000) == "950M/S" && Ladder.Cpu(999_700_000) == "1.0G/S" && Ladder.Cpu(1_234_567_890) == "1.2G/S", "the CPU the player reads: 950M/S, 1.2G/S, - when not measured");
var vrows = Ladder.Versions(variants, "a", "1.0");
Check(vrows.Count == 3 && vrows[0] is { Number: "1.0", Here: true, Rated: { Rating: 1000, Nodes: null } } && vrows[1] is { Number: "1.0", Fightable: true, Rated: { Rating: 700, Nodes: 75000 } } && vrows[2] is { Number: "0.9", Here: false, Fightable: false },
    "a variant at another computing is a row of its own, and a foe of its own (user, 1/1)");
Check(Ladder.Installed(variants, new Dictionary<string, string> { ["a"] = "1.0" }).Count == 2, "the installed bot and its variant are two foes");
// Each bot once in the roster (1/1): TF.Bots' own WARDEN is hidden by the file's WARDEN; its own PEBBLE stays when no file brings one.
Check(Ladder.Shown([("hyperfold.warden", "WARDEN"), ("lili.warden", "WARDEN"), ("hyperfold.pebble", "PEBBLE"), ("ebe1kenobi.nova", "NOVA")]).SequenceEqual(["lili.warden", "hyperfold.pebble", "ebe1kenobi.nova"]), "each bot once in a list");
// Frames shown before the stopwatch (1/1): always even, 0 stays 0.
Check(Ladder.FramesOf(0) == 0 && Ladder.FramesOf(33) == 2 && Ladder.FramesOf(50) == 4 && Ladder.FramesOf(67) == 4 && Ladder.FramesOf(100) == 6, "frames of a reaction time: 0, 2, 4, 6");
// A bot rated at 0 frames only (NOVA): its sheet lists that rating, and nobody meets it in the league (the sheet then says so).
var zeroOnly = new List<Ladder.Rung> { new("n", 0, 288) };
Check(Ladder.Versions(zeroOnly, "n", "1") is [{ Here: true, Fightable: false, Rated.ReactionMs: 0 }] && Ladder.Pick(300, zeroOnly, new HashSet<string> { "n" }, null) == null, "a bot rated at 0 frames only shows it, and is never met");
// What the league rates of a bot, each version at each reaction time (the card's « 7 VERSIONS », user 1/1: « reaction IS a version »).
var many = new List<Ladder.Rung> { new("s", 67, 1100), new("s", 0, 1000), new("s", 67, 900, "2"), new("s", 67, 800, "3"), new("t", 67, 700) };
Check(Ladder.Versions(many, "s", "4").Select(v => (v.Number, v.Rated!.ReactionMs)).SequenceEqual([("4", 67), ("4", 0), ("2", 67), ("3", 67)]) && Ladder.Versions(many, "t", "1").Count == 1, "another reaction time is another version: 4 for s, 1 for t");
Check(Ladder.ReactionText(67) == "4F REACTION" && Ladder.ReactionText(0) == "0F REACTION" && Ladder.ReactionText(100) == "6F REACTION", "a reaction time says it is one: 4F REACTION");
Check(Ladder.Shown(1234, 0) == "PLACEMENT 0/10" && Ladder.Shown(1234, 9) == "PLACEMENT 9/10" && Ladder.Shown(1234, 10) == "RATING 12.3", "the rating is shown after ten placement matches");
Check(Ladder.FirstProbe.Rating == 1000 && Ladder.Pick(Ladder.FirstProbe.Rating, ranks, shipped, null) is { } mid && ranks.Where(r => r.ReactionMs >= 50).All(r => Math.Abs(r.Rating - 1000) >= Math.Abs(mid.Rating - 1000)), "the first placement match: a bot of the middle of the league");
// Ten placement matches against the bots the probe picks: the probe goes near the player's strength.
foreach (int strength in new[] { 300, 1000, 1300 })
{
    var luck = new Random(11); var probe = Ladder.FirstProbe; string? last = null;
    for (int n = 0; n < Ladder.Placements; n++)
    {
        var foe = Ladder.Pick(probe.Rating, ranks, shipped, last)!; last = foe.Id;
        probe = Ladder.After(probe, foe.Rating, luck.NextDouble() < 1 / (1 + Math.Pow(10, (foe.Rating - strength) / (400.0 * Glicko.Spread))));
    }
    Check(Math.Abs(probe.Rating - strength) < 500, $"after ten placement matches, a player worth {strength} is looked for near {probe.Rating:0}");
}

Check(Ladder.FramesText(0) == "0 FRAMES" && Ladder.FramesText(17) == "2 FRAMES" && Ladder.FramesText(50) == "4 FRAMES" && Ladder.FramesText(67) == "4 FRAMES" && Ladder.FramesText(100) == "6 FRAMES", "reaction times shown in frames");

// Versions of a bot: an entry without one is of the installed version, as in every ranks.json until 0.1.20.
var read = Ladder.Read("""[{"id":"a","reactionMs":50,"rating":900},{"id":"a","reactionMs":0,"rating":1400},{"id":"a","reactionMs":50,"rating":700,"version":"1.0"},{"id":"b","reactionMs":50,"rating":1100,"version":"2.0"},{"id":"b","reactionMs":100,"rating":1000,"version":"2.0"},{"id":"b","reactionMs":50,"rating":1300,"version":"1.9"},{"id":"c","reactionMs":0,"rating":1500}]""");
var here = new Dictionary<string, string> { ["a"] = "1.1", ["b"] = "2.0", ["c"] = "1" };
Check(read[0] == new Rung("a", 50, 900) && read[2].Version == "1.0", "an entry without a version is read as before, one with a version says it");
var installed = Ladder.Installed(read, here);
Check(installed.Count == 5 && installed.All(r => r.Version == null) && installed.Contains(new("b", 50, 1100)) && !installed.Contains(new("b", 50, 1300)), "the ratings of the installed versions: without a version, or with its number");
Check(Ladder.Installed([new("a", 50, 900), new("a", 50, 950, "1.1")], here) is [{ Rating: 950 }], "the number of the installed version says more than no number");
Check(Ladder.Pick(700, read, all, null) is { Rating: 900, Version: null }, "a person never meets the rating of another version");
Check(Ladder.Top(installed).SequenceEqual([("b", 1100), ("a", 900)]), "the best bots: each once, by its best rating at 50 ms or slower");
Check(Ladder.Top(Ladder.Installed(ranks, shipped.ToDictionary(id => id, _ => "x"))) is var best && best.Count == shipped.Count - own.Count && best.Zip(best.Skip(1)).All(p => p.First.Rating >= p.Second.Rating), "our bots are all in the table, best first");
var versions = Ladder.Versions(read, "a", "1.1");
Check(versions.Count == 3 && versions[0] is { Number: "1.1", Fightable: true, Rated: { ReactionMs: 50, Rating: 900 } } && versions[1] is { Number: "1.1", Here: true, Fightable: false, Rated.ReactionMs: 0 } && versions[2] is { Number: "1.0", Here: false, Rated.Rating: 700 }, "every version of a bot: those a person may fight, the others installed, then those not here");
Check(Ladder.Versions(read, "z", "3") is [{ Number: "3", Here: true, Rated: null }], "a bot without a rating has its installed version");

// A player's progress: placements, streaks, its record against a bot; an old or broken save is mended.
var me = new Progress();
Check(me is { Placing: true, PlacementsLeft: Ladder.Placements, Target: 1000 } && me.Skill.Rating == 0, "a new player is placed from the middle of the league, its rating starts at 0");
foreach (bool won in new[] { true, true, false, true }) me.Played("a", 1000, won);
Check(me is { Matches: 4, Wins: 3, Streak: 1, BestStreak: 2, PlacementsLeft: Ladder.Placements - 4 } && me.Record("a") == (3, 1) && me.Record("b") == (0, 0), "matches, wins, streaks and the record against a bot");
for (int n = 4; n < Ladder.Placements; n++) me.Played("b", 1000, false);
Check(!me.Placing && me.Target == me.Skill.Rating, "once placed, bots are looked for at the rating shown");
var torn = new Progress { Skill = new(double.NaN, -1, 9), Matches = 3, Wins = 50, Streak = 70, BestStreak = -2, Against = new() { ["a"] = [1], ["b"] = [2, 1] } }; torn.Mend(2);
Check(torn is { Matches: 3, Wins: 3, Streak: 3, BestStreak: 3 } && double.IsFinite(torn.Skill.Rating) && torn.Against.Keys.Single() == "b", "a save changed by hand is brought back within bounds");

string Version(string file) => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))!["version"]!.ToString();
Check(File.ReadAllText(At("bot-league", "TF.HyperfoldBotLeague.csproj")).Contains($"<Version>{Version(At("bot-league", "meta.json"))}</Version>"), "the league's version is the same in its two files");
// TF.Bots asks for the versions that are here.
foreach (var (name, folder) in new[] { ("TF.BotLoader", "mod"), ("TF.HyperfoldBots", "hyperfold-bots"), ("TF.HyperfoldBotLeague", "bot-league") })
    Check(File.ReadAllText(At("tf-bots", "meta.json")).Contains($"\"{name}\", \"version\": \"{Version(At(folder, "meta.json"))}\""), $"TF.Bots asks for the {name} of this repository");
Check(!File.ReadAllText(At("tf-bots", "meta.json")).Contains("\"dll\""), "TF.Bots has no code");
Console.WriteLine($"{checks - failures}/{checks} checks passed");
return failures == 0 ? 0 : 1;
