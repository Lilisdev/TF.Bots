using System;
using System.Collections.Generic;

namespace TF.Bots;

/// <summary>Where a bot can be picked: the Versus seat menus (Versus, Last Man Standing,
/// Headhunters, Team Deathmatch), the Co-op ones (Quest, Dark World), or both (TF.Bots'
/// <c>.tfbot</c> <c>modes</c>). Hyperfold's own bots are in both.</summary>
[Flags]
public enum BotModes { None = 0, Versus = 1, Coop = 2, Both = Versus | Coop }

/// <summary>A search bot described by data (<see cref="BotRegistry.RegisterSearch"/>; TF.Bots
/// fills it from a <c>.tfbot</c> of brain <c>hyperfold.search</c> version 1): Hyperfold's search
/// (Oracle's brain) with these weights, leaf network and models. Pure data, no game type: the
/// same description gives the same bot in the game and in Bot.Arena.</summary>
public sealed class SearchBotSpec
{
    /// <summary>Search weights by BotParams field name; a field not given keeps Hyperfold's default.
    /// An unknown name or a value outside the field's range is refused.</summary>
    public IReadOnlyDictionary<string, float> Params { get; init; } = new Dictionary<string, float>();
    /// <summary>The leaf value network (HFNN bytes, layout 1 or 2), or null: the search ends its
    /// lines with its evaluation alone (no network, not even the shipped one).</summary>
    public byte[]? ValueNet { get; init; }
    /// <summary>The blend: leaf = ValueWeight × ValueScale × value + (1 - ValueWeight) × evaluation.</summary>
    public float ValueWeight { get; init; } = 0.5f;
    public float ValueScale { get; init; } = 5000f;
    /// <summary>Candidates the network rescores (0: every candidate).</summary>
    public int ValueTopK { get; init; } = 6;
    /// <summary>The archer blocks go through the first layer incrementally.</summary>
    public bool ValueIncremental { get; init; }
    /// <summary>The bot's reaction time in milliseconds, 0 to 500 (<see cref="BotKind.ReactionMs"/>).</summary>
    public int ReactionMs { get; init; }
    /// <summary>What the search predicts; null: the mod's own (walls, blasts, its special arrows).</summary>
    public bool? Walls { get; init; }
    public bool? Blasts { get; init; }
    /// <summary>Special arrows by name (laser, bramble, drill, bolt, toy, feather, trigger, prism); null: the mod's own.</summary>
    public IReadOnlyList<string>? Specials { get; init; }
}
