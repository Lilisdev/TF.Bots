using System;
using System.Collections.Generic;
using System.Linq;

namespace BotRating;

/// <summary>A player in the league: its rating, its placement matches, what it won and lost. A finished match goes in by <see cref="Played"/>, nothing else changes it.</summary>
public sealed class Progress
{
    /// <summary>The rating shown, once placed.</summary>
    public Glicko Skill { get; set; } = Glicko.New;
    /// <summary>During the placement matches (user, 31/12: "il faut faire jouer des placements (10 matchs)"): where the bots are looked for. It starts
    /// in the middle of the league, at 1000, so the first matches try the player against bots of every level; the rating shown starts at 0 all the same.</summary>
    public Glicko Probe { get; set; } = Ladder.FirstProbe;
    public int Matches { get; set; }
    public int Wins { get; set; }
    /// <summary>Matches won in a row now, and the most ever (user, 31/12: "it should show win streak in bot league").</summary>
    public int Streak { get; set; }
    public int BestStreak { get; set; }
    /// <summary>The highest rating shown, once placed.</summary>
    public double BestRating { get; set; }
    /// <summary>Won and lost against each bot, by id.</summary>
    public Dictionary<string, int[]> Against { get; set; } = new();

    public bool Placing => Matches < Ladder.Placements;
    public int PlacementsLeft => Math.Max(0, Ladder.Placements - Matches);
    /// <summary>The rating the next bot is picked for.</summary>
    public double Target => Placing ? Probe.Rating : Skill.Rating;
    public (int Won, int Lost) Record(string id) => Against.TryGetValue(id, out var r) ? (r[0], r[1]) : (0, 0);

    /// <summary>A match ended against this bot, worth <paramref name="foe"/>. A win too easy (<see cref="Ladder.Easy"/>) leaves the streak as it was.</summary>
    public void Played(string id, double foe, bool won, bool easy = false)
    {
        if (Placing) Probe = Ladder.After(Probe, foe, won);
        Skill = Ladder.After(Skill, foe, won);
        Matches++; if (won) Wins++;
        if (!Placing) BestRating = Math.Max(BestRating, Skill.Rating);
        Streak = !won ? 0 : easy ? Streak : Streak + 1; BestStreak = Math.Max(BestStreak, Streak);
        var (w, l) = Record(id); Against[id] = won ? [w + 1, l] : [w, l + 1];
    }

    /// <summary>What a save may hold: written by an older version on another scale (2: today's; 1: before the spread, 31/12; 0: before 1000 was the average
    /// of our bots), or changed by hand. Everything comes back within its bounds.</summary>
    public void Mend(int scale)
    {
        Skill = Ladder.Clean(Skill); Matches = Math.Max(0, Matches);
        if (Matches == 0) { Skill = Glicko.New; Probe = Ladder.FirstProbe; }
        else
        {
            if (scale == 0) Skill = Ladder.FromBefore(Skill);
            if (scale < 2) Skill = Ladder.Clean(Ladder.Widen(Skill));
            Probe = Ladder.Clean(Probe);
        }
        BestRating = Placing ? 0 : Math.Max(Ladder.Clean(BestRating), Skill.Rating);
        Wins = Math.Clamp(Wins, 0, Matches); Streak = Math.Clamp(Streak, 0, Wins); BestStreak = Math.Clamp(BestStreak, Streak, Wins);
        Against = (Against ?? new()).Where(p => p.Key != null && p.Value is { Length: 2 } && p.Value[0] >= 0 && p.Value[1] >= 0).ToDictionary(p => p.Key, p => p.Value);
    }
}
