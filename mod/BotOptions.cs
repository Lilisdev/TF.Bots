using System;
using System.Collections.Generic;
using System.Linq;

namespace TF.Bots;

/// <summary>What the player chose in TF.Bots' options, without the game: which bot plays which seat, how fast it reacts,
/// whether learning bots learn. Kept by FortRise in Saves/TF.BotLoader/TF.BotLoader.settings.json (<see cref="BotSettings"/>).</summary>
internal static class BotOptions
{
    internal const string Off = "OFF", OwnReaction = "ITS OWN";
    /// <summary>The reaction times offered, in milliseconds; below 0: each bot's own, from its file.</summary>
    internal static readonly int[] Reactions = { -1, 0, 50, 100 };

    internal static string ReactionName(int ms) => ms < 0 ? OwnReaction : ms + " MS";
    internal static string[] ReactionNames => Reactions.Select(ReactionName).ToArray();
    /// <summary>A value from the file: one of those offered, else each bot's own.</summary>
    internal static int Reaction(int saved) => Array.IndexOf(Reactions, saved) >= 0 ? saved : -1;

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
