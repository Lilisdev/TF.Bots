using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace TF.HyperfoldBotLeague;

/// <summary>Which bot is of the player's level, and what a match changes to that level. Nothing of the game here.</summary>
public static class Ladder
{
    /// <summary>A bot at one reaction time, and its measured rating (ranks.json).</summary>
    public sealed record Rung(string Id, int ReactionMs, int Rating);

    public const double Start = 1000, Least = 100, Most = 3000;
    /// <summary>The first matches move the level fast, to reach the player's; then slower.</summary>
    static double Step(int played) => played < 10 ? 120 : played < 20 ? 64 : 32;
    /// <summary>Bots this much further than the closest one still are of the same level: the same bot does not come twice in a row then.</summary>
    public const double Near = 75;

    public static IReadOnlyList<Rung> Read(string json)
    {
        using var all = JsonDocument.Parse(json);
        return all.RootElement.EnumerateArray().Select(r => new Rung(r.GetProperty("id").GetString()!, r.GetProperty("reactionMs").GetInt32(), r.GetProperty("rating").GetInt32())).ToList();
    }

    /// <summary>The closest to the rating among the bots that are here, another than the last one when one is as close; null: none is here.</summary>
    public static Rung? Pick(double rating, IEnumerable<Rung> rungs, IReadOnlySet<string> here, string? last)
    {
        double Far(Rung r) => Math.Abs(r.Rating - rating);
        var near = rungs.Where(r => here.Contains(r.Id)).OrderBy(Far).ThenBy(r => r.ReactionMs).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
        if (near.Count == 0) return null;
        return near.FirstOrDefault(r => r.Id != last && Far(r) <= Far(near[0]) + Near) ?? near[0];
    }

    /// <summary>The player's rating after a match (Elo).</summary>
    public static double After(double rating, int played, double foe, bool won)
    {
        double expected = 1 / (1 + Math.Pow(10, (foe - rating) / 400));
        return Clean(rating + Step(played) * ((won ? 1 : 0) - expected));
    }

    /// <summary>A rating from a save file somebody changed by hand must not break the choice.</summary>
    public static double Clean(double rating) => double.IsFinite(rating) ? Math.Clamp(rating, Least, Most) : Start;

    /// <summary>Divided by 100, one decimal, as in the league's tables.</summary>
    public static string Text(double rating) => (rating / 100).ToString("0.0", CultureInfo.InvariantCulture);
    public static string Change(double before, double after) => ((after - before) / 100).ToString("+0.0;-0.0;+0.0", CultureInfo.InvariantCulture);
}
