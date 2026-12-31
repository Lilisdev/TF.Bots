using System;
using System.Collections.Generic;
using System.Linq;

namespace TF.Bots;

/// <summary>What the player chose in TF.Bots' options, without the game: which bot plays which seat, how fast it reacts,
/// whether learning bots learn. Kept by FortRise in Saves/TF.BotLoader/TF.BotLoader.settings.json (<see cref="BotSettings"/>).</summary>
internal static class BotOptions
{
    internal const string Off = "OFF";
    /// <summary>The reaction times offered, in game frames of 16.7 ms (user, 31/12: "lets make reaction time in frames rather"): 0 to 6 frames, kept in
    /// milliseconds for the files and other mods (0, 17, 33, 50, 67, 83, 100). The one to start with is 3 frames, 50 ms ("50ms reaction time par défaut").</summary>
    internal static readonly int[] Reactions = Enumerable.Range(0, 7).Select(Ms).ToArray();
    internal const int DefaultReaction = 50;

    internal static string ReactionName(int ms) => Frames(ms) is var f && f == 1 ? "1 FRAME" : f + " FRAMES";
    // As BotEyes, which this file cannot see in the tests that read it.
    static int Frames(int ms) => (int)Math.Round(Math.Max(0, ms) * 60 / 1000.0, MidpointRounding.AwayFromZero);
    static int Ms(int frames) => (int)Math.Round(frames * 1000 / 60.0, MidpointRounding.AwayFromZero);
    internal static string[] ReactionNames => Reactions.Select(ReactionName).ToArray();
    /// <summary>A value from the file: the frames it stands for, among those offered (10 ms, saved before, is 1 frame); -1, "its own" before 0.4.6, or
    /// more than 6 frames is the default one.</summary>
    internal static int Reaction(int saved) => saved >= 0 && Frames(saved) < Reactions.Length ? Reactions[Frames(saved)] : DefaultReaction;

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

    /// <summary>The name to show for a saved id; OFF when its bot is not there (its file taken away), without forgetting it.</summary>
    internal static string NameOf(string? id, IReadOnlyList<(string Id, string Tag)> bots)
    {
        for (int i = 0; id != null && i < bots.Count; i++) if (bots[i].Id == id) return Names(bots)[i + 1];
        return Off;
    }

    /// <summary>The id picked by its place in <see cref="Names"/> (null: OFF).</summary>
    internal static string? IdAt(int index, IReadOnlyList<(string Id, string Tag)> bots) => index <= 0 || index > bots.Count ? null : bots[index - 1].Id;
}
