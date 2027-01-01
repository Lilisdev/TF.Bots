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
    /// <summary>On keyboard or controller. Until <see cref="Split"/>, all there is.</summary>
    internal Progress Progress { get; private set; } = new();
    /// <summary>On the touch pad: a rating of its own (user, 1/1: « touchpad is a separate rating »).</summary>
    public Progress Touch { get; set; } = new();
    /// <summary>A match was played since the two ratings are apart. Before, the one rating there was is shown on every device, and goes to the device of the next match.</summary>
    public bool Split { get; set; }

    internal Progress On(bool touch) => touch && (Split || Progress.Matches == 0) ? Touch : Progress;
    internal void Separate(bool touch)
    {
        if (!Split && touch && Progress.Matches > 0) (Touch, Progress) = (Progress, new());
        Split = true;
    }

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
    public override void OnVerify() { Progress.Mend(Scale); Touch ??= new(); Touch.Mend(2); Scale = 2; }
}

/// <summary>TF.HyperfoldBotLeague: BOT LEAGUE in the main menu, a local match at once against a bot of the player's level.</summary>
public sealed class LeagueMod : Mod
{
    static LeagueMod mod = null!;
    static readonly LeagueSave none = new();
    static LeagueSave Save => mod.GetSaveData<LeagueSave>() ?? none;
    /// <summary>The player's, on the device used last.</summary>
    internal static Progress Level => Save.On(Device.Touch);
    internal static Progress On(bool touch) => Save.On(touch);
    internal static void Separate() => Save.Separate(Device.Touch);
    internal static IReadOnlyList<Ladder.Rung> Ranks { get; private set; } = [];
    internal static void Say(string line) => mod.Logger.LogInformation("{line}", line);

    static string[][] Rated(string id)
    {
        Bots.Bind();
        return !Bots.Versions().TryGetValue(id, out var version) ? [] : Ladder.Installed(Ranks, new Dictionary<string, string> { [id] = version }).Where(r => r.Nodes == null)
            .Select(r => new[] { r.ReactionMs.ToString(), Ladder.Cpu(r.Instructions), Ladder.Text(r.Rating) }).ToArray();
    }

    public override ModuleSaveData CreateSaveData() => new LeagueSave { Scale = 2 };

    public LeagueMod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        mod = this;
        using var ranks = new StreamReader(typeof(LeagueMod).Assembly.GetManifestResourceStream("ranks.json")!);
        Ranks = Ladder.Read(ranks.ReadToEnd());
        // TF.BotLoader 0.4.28: its options say the CPU and the rating of each version.
        AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "TF.BotLoader")?.GetType("TF.Bots.BotHost")?.GetProperty("Rated")?.SetValue(null, (Func<string, string[][]>)Rated);
        NetplayDeclaration.Declare(this, m => logger.LogInformation("{m}", m));
        context.Harmony.PatchAll(typeof(LeagueMod).Assembly);
    }
}
