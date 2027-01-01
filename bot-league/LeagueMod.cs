using BotRating;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FortRise;
using Microsoft.Extensions.Logging;

namespace TF.HyperfoldBotLeague;

/// <summary>The player's progress, kept in FortRise's save of this mod. The names are those of the file: they do not change.</summary>
public sealed class LeagueSave : ModuleSaveData
{
    internal Progress Progress { get; } = new();

    public double Rating { get => Progress.Skill.Rating; set => Progress.Skill = Progress.Skill with { Rating = value }; }
    /// <summary>Not in a save from before 0.1.3: that rating is kept, as unsure as a new one.</summary>
    public double Deviation { get => Progress.Skill.Deviation; set => Progress.Skill = Progress.Skill with { Deviation = value }; }
    public double Volatility { get => Progress.Skill.Volatility; set => Progress.Skill = Progress.Skill with { Volatility = value }; }
    public int Matches { get => Progress.Matches; set => Progress.Matches = value; }
    public int Wins { get => Progress.Wins; set => Progress.Wins = value; }
    public int Streak { get => Progress.Streak; set => Progress.Streak = value; }
    public double ProbeRating { get => Progress.Probe.Rating; set => Progress.Probe = Progress.Probe with { Rating = value }; }
    public double ProbeDeviation { get => Progress.Probe.Deviation; set => Progress.Probe = Progress.Probe with { Deviation = value }; }
    public double ProbeVolatility { get => Progress.Probe.Volatility; set => Progress.Probe = Progress.Probe with { Volatility = value }; }
    public int BestStreak { get => Progress.BestStreak; set => Progress.BestStreak = value; }
    public double BestRating { get => Progress.BestRating; set => Progress.BestRating = value; }
    public Dictionary<string, int[]> Against { get => Progress.Against; set => Progress.Against = value; }
    /// <summary>The scale the ratings are written on (<see cref="Progress.Mend"/>).</summary>
    public int Scale { get; set; }
    public override void OnVerify() { Progress.Mend(Scale); Scale = 2; }
}

/// <summary>TF.HyperfoldBotLeague: BOT LEAGUE in the main menu, a local match at once against a bot of the player's level.</summary>
public sealed class LeagueMod : Mod
{
    static LeagueMod mod = null!;
    static readonly LeagueSave none = new();
    internal static Progress Level => (mod.GetSaveData<LeagueSave>() ?? none).Progress;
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
