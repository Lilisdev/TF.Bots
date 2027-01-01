using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace BotRating;

/// <summary>Which bot is of the player's level, and what a match changes to that level. Nothing of the game here.</summary>
public static class Ladder
{
    /// <summary>A bot at one reaction time, and its measured rating (ranks.json). Bots at 0 ms are rated too, but no person meets them (user, 30/12).</summary>
    /// <param name="Version">Of the bot; null: the version installed on this device.</param>
    /// <param name="Nodes">A variant's search nodes a second (ranks.json "nodesPerSecond"); null: what the bot's file asks (user, 1/1: « Une variante d'un bot
    /// peut changer donc le reaction time et le CPU (pour changer le score) »).</param>
    /// <param name="Instructions">What it asks of the processor, counted by the processor in a match: instructions a second of the game, all its work (user, 1/1:
    /// « I want raw CPU measure »); null: not measured, never an estimate.</param>
    public sealed record Rung(string Id, int ReactionMs, int Rating, string? Version = null, int? Nodes = null, long? Instructions = null);

    /// <summary>What the player reads of it: 950M/S, 1.2G/S; - when it was not measured.</summary>
    public static string Cpu(long? instructions) => instructions is not (> 0 and var n) ? "-" : n < 999_500_000 ? $"{Math.Max(1, (n + 500_000) / 1_000_000)}M/S" : FormattableString.Invariant($"{n / 1e9:0.0}G/S");

    public const double Start = Glicko.StartRating, Least = 0, Most = 3000;
    /// <summary>The shortest reaction time of a bot put against a person, in milliseconds.</summary>
    public const int LeastReaction = 50;
    /// <summary>The first matches of a player place it: its rating and rank are shown after them.</summary>
    public const int Placements = 10;
    /// <summary>Where the bots of the placement matches are looked for, at first: the middle of the league.</summary>
    public static Glicko FirstProbe => new(1000, Glicko.StartDeviation, Glicko.StartVolatility);
    /// <summary>What the player sees of its rating: nothing before its placements.</summary>
    public static string Shown(double rating, int matches) => matches < Placements ? $"PLACEMENT {matches}/{Placements}" : "RATING " + Text(rating);
    /// <summary>Bots this much further than the closest one still are of the same level: the same bot does not come twice in a row then.</summary>
    public const double Near = 75 * Glicko.Spread;
    /// <summary>How much further another bot may be, rather than the same bot twice in a row.</summary>
    public const double Apart = 225 * Glicko.Spread;

    public static IReadOnlyList<Rung> Read(string json)
    {
        using var all = JsonDocument.Parse(json);
        return all.RootElement.EnumerateArray().Select(r => new Rung(r.GetProperty("id").GetString()!, r.GetProperty("reactionMs").GetInt32(), r.GetProperty("rating").GetInt32(),
            r.TryGetProperty("version", out var v) ? v.GetString() : null, r.TryGetProperty("nodesPerSecond", out var n) && n.TryGetInt32(out int nodes) && nodes > 0 ? nodes : null,
            r.TryGetProperty("instructions", out var c) && c.TryGetInt64(out long asked) && asked > 0 ? asked : null)).ToList();
    }

    /// <summary>The ratings of the bots that are here (their version, by id), in the version that is here: said by its number, else by none. All without a number.</summary>
    public static List<Rung> Installed(IEnumerable<Rung> rungs, IReadOnlyDictionary<string, string> versions) => rungs
        .Where(r => versions.TryGetValue(r.Id, out var v) && (r.Version == null || r.Version == v))
        .GroupBy(r => (r.Id, r.ReactionMs, r.Nodes)).Select(g => g.OrderBy(r => r.Version == null).First() with { Version = null }).ToList();

    /// <summary>The bots by their best rating at a reaction time a person meets, best first.</summary>
    public static List<(string Id, int Rating)> Top(IEnumerable<Rung> installed) => installed.Where(r => r.Version == null && r.ReactionMs >= LeastReaction)
        .GroupBy(r => r.Id).Select(g => (Id: g.Key, Rating: g.Max(r => r.Rating))).OrderByDescending(b => b.Rating).ThenBy(b => b.Id, StringComparer.Ordinal).ToList();

    /// <summary>A version of a bot, as the league knows it: a number, one reaction time, one computing, one rating (user, 1/1: « reaction time is per version »,
    /// « there should not be a version with multiple reaction times in an array »).</summary>
    /// <param name="Here">This device can play it.</param>
    /// <param name="Rated">Its reaction time and its rating; null: the installed bot has none.</param>
    public sealed record BotVersion(string Number, bool Here, Rung? Rated)
    {
        /// <summary>A person may fight it: it is here, and not too fast for a person.</summary>
        public bool Fightable => Here && Rated is { } r && r.ReactionMs >= LeastReaction;
    }

    /// <summary>Every version of a bot: those a person may fight, the others this device has, then those it does not have; each time the best first.</summary>
    public static List<BotVersion> Versions(IReadOnlyCollection<Rung> rungs, string id, string installed)
    {
        var here = Installed(rungs, new Dictionary<string, string> { [id] = installed }).Select(r => new BotVersion(installed, true, r)).ToList();
        if (here.Count == 0) here.Add(new(installed, true, null));
        return here.Concat(rungs.Where(r => r.Id == id && r.Version != null && r.Version != installed).Select(r => new BotVersion(r.Version!, false, r)))
            .OrderByDescending(v => v.Fightable).ThenByDescending(v => v.Here).ThenByDescending(v => v.Rated?.Rating).ThenBy(v => v.Rated?.ReactionMs).ToList();
    }

    /// <summary>The closest to the rating among the bots that are here, another than the last one when one is as close; null: none is here.
    /// Else another within <see cref="Apart"/> more (1/1): below ECHO the next bot is some 400 points further, and a player
    /// there met ECHO alone, match after match.</summary>
    public static Rung? Pick(double rating, IEnumerable<Rung> rungs, IReadOnlySet<string> here, string? last)
    {
        double Far(Rung r) => Math.Abs(r.Rating - rating);
        var near = rungs.Where(r => r.Version == null && r.ReactionMs >= LeastReaction && here.Contains(r.Id)).OrderBy(Far).ThenBy(r => r.ReactionMs).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
        if (near.Count == 0) return null;
        return near.FirstOrDefault(r => r.Id != last && Far(r) <= Far(near[0]) + Near) ?? near.FirstOrDefault(r => r.Id != last && Far(r) <= Far(near[0]) + Apart) ?? near[0];
    }

    /// <summary>The next bot of a player: drawn among those of its level (within <see cref="Near"/> of the closest), another than the last ones it met; else as
    /// <see cref="Pick"/>. Always the closest one made two bots take turns without end (critique 1/1).</summary>
    public static Rung? Draw(double rating, IEnumerable<Rung> rungs, IReadOnlySet<string> here, IReadOnlyList<string> met, Random random)
    {
        var all = rungs as IReadOnlyCollection<Rung> ?? rungs.ToList();
        if (Pick(rating, all, here, null) is not { } closest) return null;
        double most = Math.Abs(closest.Rating - rating) + Near;
        // Each bot once, at its rating closest to the player's: one with many reaction times does not come more often.
        var level = here.Except(met).Select(id => Pick(rating, all, new HashSet<string> { id }, null)).OfType<Rung>().Where(r => Math.Abs(r.Rating - rating) <= most).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        return level.Count > 0 ? level[random.Next(level.Count)] : Pick(rating, all, here, met.Count > 0 ? met[^1] : null);
    }

    /// <summary>A win against a bot further below than this does not lengthen the streak, unless the league chose that bot: 3 points as shown.</summary>
    public const double Easy = 300;

    /// <summary>The player's rating after a match against a bot of that rating.</summary>
    public static Glicko After(Glicko player, double foe, bool won) => Clean(Clean(player).After((foe, Glicko.BotDeviation, won ? 1 : 0)));

    public static Glicko Clean(Glicko g) => new(Clean(g.Rating), Within(g.Deviation, 30 * Glicko.Spread, Glicko.StartDeviation, Glicko.StartDeviation), Within(g.Volatility, 0.01, 0.2, Glicko.StartVolatility));
    static double Within(double x, double least, double most, double otherwise) => double.IsFinite(x) && x > 0 ? Math.Clamp(x, least, most) : otherwise;

    /// <summary>What a bot that struggled to compute counts for: less, in proportion to its late frames (TF.Bots, protocols/commands.md).</summary>
    public static double Counted(double foe, double lateShare) => foe - 300 * Glicko.Spread * (double.IsFinite(lateShare) ? Math.Clamp(lateShare, 0, 1) : 0);

    /// <summary>31/12: 1000 became the average of our ten bots at 50 ms; on the scale before, they were worth 1318.</summary>
    public const double Lower = 318;
    /// <summary>A rating saved on the scale before, on today's.</summary>
    public static Glicko FromBefore(Glicko g) => g with { Rating = Clean(Clean(g.Rating) - Lower) };

    /// <summary>A rating saved before the spread (31/12), on today's scale: twice as far from 1000, never below 0.</summary>
    public static Glicko Widen(Glicko g) => new(Clean(1000 + Glicko.Spread * (Clean(g.Rating) - 1000)), g.Deviation * Glicko.Spread, g.Volatility);

    /// <summary>A rating from a save file somebody changed by hand must not break the choice.</summary>
    public static double Clean(double rating) => double.IsFinite(rating) ? Math.Clamp(rating, Least, Most) : Start;

    /// <summary>Divided by 100, one decimal, as in the league's tables.</summary>
    /// <summary>A reaction time as it is shown: in game frames (user, 31/12: "lets make reaction time in frames rather"); 50 ms are played as "4 FRAMES" (always an even number).</summary>
    /// <summary>Said as a reaction time, short (user, 1/1: « You say a number of frames in bot detail, without telling it is reaction time, instead write
    /// 4F reaction for instanxe »).</summary>
    public static string ReactionText(int ms) => FramesOf(ms) + "F REACTION";
    /// <summary>The bots a list shows, by (id, name): TF.Bots' own ("hyperfold.") only where no file brings one of the same name (user, 1/1: "in the roster I see bots in double").</summary>
    public static IEnumerable<string> Shown(IEnumerable<(string Id, string Name)> bots)
    {
        var all = bots.ToList();
        static bool Own(string id) => id.StartsWith("hyperfold.", StringComparison.Ordinal);
        return all.Where(b => !Own(b.Id) || !all.Any(o => !Own(o.Id) && o.Name == b.Name)).Select(b => b.Id);
    }

    /// <summary>A reaction time in frames: always even, as the bots play it.</summary>
    public static int FramesOf(int ms) => (int)Math.Round(ms * 60 / 1000.0, MidpointRounding.AwayFromZero) is var f && f > 0 ? f + (f & 1) : 0;
    public static string FramesText(int ms) => $"{FramesOf(ms)} FRAMES";

    public static string Text(double rating) => (rating / 100).ToString("0.0", CultureInfo.InvariantCulture);
    public static string Change(double before, double after) => ((after - before) / 100).ToString("+0.0;-0.0;+0.0", CultureInfo.InvariantCulture);
}
