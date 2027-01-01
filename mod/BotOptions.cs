using System;
using System.Collections.Generic;
using System.Linq;

namespace TF.Bots;

/// <summary>What the player chose in TF.Bots' options, without the game: which bot plays which seat, how fast it reacts,
/// whether learning bots learn. Kept by FortRise in Saves/TF.BotLoader/TF.BotLoader.settings.json (<see cref="BotSettings"/>).</summary>
internal static class BotOptions
{
    internal const string Off = "OFF";
    /// <summary>The reaction times offered, in game frames of 16.7 ms (user, 31/12: "lets make reaction time in frames rather"), always an even number
    /// (« reaction time is always 2 multiple »): 0, 2, 4, 6 frames, kept in milliseconds for the files and other mods (0, 33, 67, 100). The one to start
    /// with is 4 frames, 67 ms: the even number next to 50 ms ("50ms reaction time par défaut").</summary>
    internal static readonly int[] Reactions = new[] { 0, 2, 4, 6 }.Select(Ms).ToArray();
    internal const int DefaultReaction = 67;

    internal static string ReactionName(int ms) => Even(Frames(ms)) + " FRAMES";
    // As BotEyes, which this file cannot see in the tests that read it.
    static int Frames(int ms) => (int)Math.Round(Math.Max(0, ms) * 60 / 1000.0, MidpointRounding.AwayFromZero);
    static int Even(int frames) => frames + (frames & 1);
    static int Ms(int frames) => (int)Math.Round(frames * 1000 / 60.0, MidpointRounding.AwayFromZero);
    internal static string[] ReactionNames => Reactions.Select(ReactionName).ToArray();
    /// <summary>The BOT CPU choices as saved (milliseconds until 1/1; the numbers stay): 0, 12, 6, 2. Since 1/1 search nodes a second given to a bot
    /// (user: « on parle de cpu, quantité de compute par sec. pas d'ingérence »): 300000, what our bots spend at most, then 150000, 75000, 30000.</summary>
    internal static readonly int[] Cpus = [0, 12, 6, 2];
    internal static readonly int[] CpuNodes = [300_000, 150_000, 75_000, 30_000];
    internal static readonly string[] CpuNames = ["300K A SECOND", "150K A SECOND", "75K A SECOND", "30K A SECOND"];
    /// <summary>The nodes a second a bot gets: what it was made with (its file; 0: 300000), never more than the option.</summary>
    internal static int NodesFor(int saved, int asked) => Math.Min(asked > 0 ? asked : CpuNodes[0], CpuNodes[Array.IndexOf(Cpus, Cpu(saved))]);
    /// <summary>A bot is offered when what it asks fits the option and what this device was found to give it (BotCosts); 0: not known yet.</summary>
    internal static bool Fits(int saved, int asked, double deviceNodes) => (asked > 0 ? asked : CpuNodes[0]) <= CpuNodes[Array.IndexOf(Cpus, Cpu(saved))] && (deviceNodes <= 0 || (asked > 0 ? asked : CpuNodes[0]) <= deviceNodes);
    internal static int Cpu(int saved) => Array.IndexOf(Cpus, saved) >= 0 ? saved : 0;
    internal static string CpuName(int ms) => CpuNames[Array.IndexOf(Cpus, Cpu(ms))];
    /// <summary>A value from the file: the even frames it stands for, among those offered (50 ms, saved before, is 4 frames; 10 ms is 2); -1, "its own"
    /// before 0.4.6, or more than 6 frames is the default one.</summary>
    internal static int Reaction(int saved) => saved >= 0 && Even(Frames(saved)) <= 6 ? Ms(Even(Frames(saved))) : DefaultReaction;

    /// <summary>A bot's name in a list (user, 30/12): NAME** when the version installed changes by itself (it learns), NAME* when it is replaced by newer ones
    /// (ours), else a fixed version, told by its number.</summary>
    internal static string Label(string name, string version, bool learns, bool updated) => learns ? name + "**" : updated ? name + "*" : version.Length > 0 ? name + " " + version.ToUpperInvariant() : name;

    /// <summary>The bots to list. The built-in kinds are there for seats saved long ago and for other mods; the bots to
    /// pick are files: a built-in one is listed only when a seat still plays it.</summary>
    internal static (string Id, string Name)[] Offered(IReadOnlyList<(string Id, string Name, bool BuiltIn)> kinds, IReadOnlyList<string?> seated) =>
        kinds.Where(k => !k.BuiltIn || seated.Contains(k.Id)).Select(k => (k.Id, k.Name)).ToArray();

    /// <summary>How many bots this device can play: each computes on a core of its own, and the game keeps one (user, 30/12: "if no more core, you
    /// cannot add a bot", "Each local bot should have its CPU"). One bot always: with a single core there would be none to play against.</summary>
    internal static int Most(int cores) => Math.Max(1, cores - 1);
    /// <summary>What a seat's option says of it.</summary>
    internal static string SeatHint(int cores) => Most(cores) >= 3 ? "A CONTROLLER PLUGGED IN THIS SEAT PLAYS INSTEAD"
        : $"THIS DEVICE HAS CORES FOR {Most(cores)} BOT{(Most(cores) == 1 ? "" : "S")}: NO MORE SIT";

    /// <summary>The names listed for a seat, OFF first, each once: the list gives back a name, two bots of one name could not both be picked.</summary>
    internal static string[] Names(IReadOnlyList<(string Id, string Tag)> bots)
    {
        var names = new List<string> { Off };
        foreach (var (_, tag) in bots)
        {
            string name = tag;
            for (int n = 2; names.Contains(name); n++) name = tag + " (" + n + ")";
            names.Add(name);
        }
        return names.ToArray();
    }

    /// <summary>The bot of a seat (0 to 3) is already on a seat before it: never the same bot twice in a match (user, 1/1: « 2 same bots cannot be added in the same versus game
    /// or lobby »). The choice is kept: the bot sits once the other seat has let it go.</summary>
    internal static bool Taken(IReadOnlyList<string?> seats, int seat) => seats[seat] != null && seats.Take(seat).Contains(seats[seat]);

    /// <summary>The next bot for a seat, after the one it has: OFF, then each bot no other seat has (a bot already in the match is passed over).</summary>
    internal static string? Next(IReadOnlyList<string?> seats, int seat, IReadOnlyList<(string Id, string Tag)> bots)
    {
        int at = 0;
        for (int i = 0; i < bots.Count; i++) if (bots[i].Id == seats[seat]) at = i + 1;
        while (++at <= bots.Count) if (!seats.Where((_, k) => k != seat).Contains(bots[at - 1].Id)) return bots[at - 1].Id;
        return null;
    }

    /// <summary>A version of a bot (user, 1/1: its reaction time, its CPU, its rating): the last two when BOT LEAGUE has measured them.</summary>
    internal static string Version(int ms, IEnumerable<string[]>? rated)
    {
        var row = rated?.FirstOrDefault(r => r.Length > 2 && r[0] == ms.ToString());
        return ReactionName(ms) + (row == null ? "" : (row[1].Length > 1 ? "  " + row[1] : "") + "  " + row[2]);
    }

    /// <summary>The name to show for a saved id; OFF when its bot is not there (its file taken away), without forgetting it.</summary>
    internal static string NameOf(string? id, IReadOnlyList<(string Id, string Tag)> bots)
    {
        for (int i = 0; id != null && i < bots.Count; i++) if (bots[i].Id == id) return Names(bots)[i + 1];
        return Off;
    }

    /// <summary>The id picked by its place in <see cref="Names"/> (null: OFF).</summary>
    internal static string? IdAt(int index, IReadOnlyList<(string Id, string Tag)> bots) => index <= 0 || index > bots.Count ? null : bots[index - 1].Id;
}
