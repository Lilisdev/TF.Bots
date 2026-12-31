using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FortRise;
using Microsoft.Extensions.Logging;

namespace TF.HyperfoldBotLeague;

/// <summary>The player's level, kept in FortRise's save of this mod.</summary>
public sealed class LeagueSave : ModuleSaveData
{
    public double Rating { get; set; } = Ladder.Start;
    /// <summary>Not in a save from before 0.1.3: that rating is kept, as unsure as a new one.</summary>
    public double Deviation { get; set; } = Glicko.StartDeviation;
    public double Volatility { get; set; } = Glicko.StartVolatility;
    internal Glicko Skill { get => new(Rating, Deviation, Volatility); set => (Rating, Deviation, Volatility) = value; }
    public int Matches { get; set; }
    public int Wins { get; set; }
    /// <summary>Matches won in a row now, and the most ever (user, 31/12: "it should show win streak in bot league").</summary>
    public int Streak { get; set; }
    /// <summary>During the placement matches (user, 31/12: "il faut faire jouer des placements (10 matchs)"): where the bots are looked for. It starts
    /// in the middle of the league, at 1000, so the first matches try the player against bots of every level; the rating shown starts at 0 all the same.</summary>
    public double ProbeRating { get; set; } = 1000;
    public double ProbeDeviation { get; set; } = Glicko.StartDeviation;
    public double ProbeVolatility { get; set; } = Glicko.StartVolatility;
    internal Glicko Probe { get => new(ProbeRating, ProbeDeviation, ProbeVolatility); set => (ProbeRating, ProbeDeviation, ProbeVolatility) = value; }
    internal bool Placing => Matches < Ladder.Placements;
    /// <summary>The rating the next bot is picked for.</summary>
    internal double Target => Placing ? ProbeRating : Rating;
    public int BestStreak { get; set; }
    /// <summary>Won and lost against each bot, by id.</summary>
    public Dictionary<string, int[]> Against { get; set; } = new();
    /// <summary>2: on today's scale; 1: before the spread (31/12); 0: a save from before 0.1.9, before 1000 was the average of our bots.</summary>
    public int Scale { get; set; }
    public override void OnVerify() { Skill = Ladder.Clean(Skill); Matches = Math.Max(0, Matches); if (Matches == 0) Skill = Glicko.New; else { if (Scale == 0) Skill = Ladder.FromBefore(Skill); if (Scale < 2) Skill = Ladder.Clean(Ladder.Widen(Skill)); } Scale = 2; Wins = Math.Clamp(Wins, 0, Matches);
        Probe = Ladder.Clean(Probe); if (Matches == 0) Probe = Ladder.FirstProbe;
        Streak = Math.Clamp(Streak, 0, Wins); BestStreak = Math.Clamp(BestStreak, Streak, Wins);
        Against = (Against ?? new()).Where(p => p.Key != null && p.Value is { Length: 2 } && p.Value[0] >= 0 && p.Value[1] >= 0).ToDictionary(p => p.Key, p => p.Value); }
    internal (int Won, int Lost) Record(string id) => Against.TryGetValue(id, out var r) ? (r[0], r[1]) : (0, 0);
}

/// <summary>TF.HyperfoldBotLeague: BOT LEAGUE in the main menu, a local match at once against a bot of the player's level.</summary>
public sealed class LeagueMod : Mod
{
    static LeagueMod mod = null!;
    static readonly LeagueSave none = new();
    internal static LeagueSave Level => mod.GetSaveData<LeagueSave>() ?? none;
    internal static IReadOnlyList<Ladder.Rung> Ranks { get; private set; } = [];
    internal static void Say(string line) => mod.Logger.LogInformation("{line}", line);

    public override ModuleSaveData CreateSaveData() => new LeagueSave { Scale = 2 };

    public LeagueMod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        mod = this;
        using var ranks = new StreamReader(typeof(LeagueMod).Assembly.GetManifestResourceStream("ranks.json")!);
        Ranks = Ladder.Read(ranks.ReadToEnd());
        NetplayDeclaration.Declare(this, m => logger.LogInformation("{m}", m));
        context.Harmony.PatchAll(typeof(LeagueMod).Assembly);
    }
}
