using System;
using System.Collections.Generic;
using System.IO;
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
    /// <summary>1: on today's scale. A save from before 0.1.9 says nothing, which reads as 0.</summary>
    public int Scale { get; set; }
    public override void OnVerify() { Skill = Ladder.Clean(Skill); Matches = Math.Max(0, Matches); if (Matches == 0) Skill = Glicko.New; else if (Scale == 0) Skill = Ladder.FromBefore(Skill); Scale = 1; Wins = Math.Clamp(Wins, 0, Matches); }
}

/// <summary>TF.HyperfoldBotLeague: BOT LEAGUE in the main menu, a local match at once against a bot of the player's level.</summary>
public sealed class LeagueMod : Mod
{
    static LeagueMod mod = null!;
    static readonly LeagueSave none = new();
    internal static LeagueSave Level => mod.GetSaveData<LeagueSave>() ?? none;
    internal static IReadOnlyList<Ladder.Rung> Ranks { get; private set; } = [];
    internal static void Say(string line) => mod.Logger.LogInformation("{line}", line);

    public override ModuleSaveData CreateSaveData() => new LeagueSave { Scale = 1 };

    public LeagueMod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        mod = this;
        using var ranks = new StreamReader(typeof(LeagueMod).Assembly.GetManifestResourceStream("ranks.json")!);
        Ranks = Ladder.Read(ranks.ReadToEnd());
        NetplayDeclaration.Declare(this, m => logger.LogInformation("{m}", m));
        context.Harmony.PatchAll(typeof(LeagueMod).Assembly);
    }
}
