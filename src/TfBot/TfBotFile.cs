using System;
using System.Collections.Generic;

namespace TfBot;

/// <summary>A file the reader refuses, with the reason (docs/tfbot.md).</summary>
public sealed class TfBotException : Exception
{
    public TfBotException(string message) : base(message) { }
}

/// <summary>Where a bot can be picked (manifest <c>modes</c>).</summary>
[Flags]
public enum TfBotModes { None = 0, Versus = 1, Coop = 2 }

/// <summary><c>brain.value_net</c>: the search's leaf network and how it is blended.</summary>
public sealed class TfBotValueNet
{
    public string File { get; init; } = "";
    public float Weight { get; init; }
    public float Scale { get; init; }
    /// <summary>Candidates rescored by the network (0: every candidate).</summary>
    public int TopK { get; init; }
    public bool Incremental { get; init; }
}

/// <summary><c>brain.models</c>: what the search predicts.</summary>
public sealed class TfBotModels
{
    public bool Walls { get; init; }
    public bool Blasts { get; init; }
    /// <summary>Special arrows by name (<see cref="TfBotReader.SpecialArrows"/>), in file order.</summary>
    public IReadOnlyList<string> Specials { get; init; } = Array.Empty<string>();
}

/// <summary><c>brain</c>: which brain plays the bot and with what data.</summary>
public sealed class TfBotBrain
{
    public string Kind { get; init; } = "";
    public int Version { get; init; }
    /// <summary>A kind and version this reader plays (<see cref="TfBotReader.SearchKind"/>,
    /// <see cref="TfBotReader.NeuralKind"/>, <see cref="TfBotReader.EchoKind"/>, <see cref="TfBotReader.NovaKind"/>, <see cref="TfBotReader.JimmyKind"/>, <see cref="TfBotReader.KeplerKind"/>). An unknown kind is listed, never seated; its brain fields are not read.</summary>
    public bool Known { get; init; }
    /// <summary>For a kind not <see cref="Known"/>: why it cannot play here.</summary>
    public string WhyUnknown => "needs a newer TF.Bots";
    /// <summary><c>tfbots.search</c>: the weights given (the others keep the brain's defaults); <c>tfbots.echo</c>: the habits given.</summary>
    public IReadOnlyDictionary<string, float> Params { get; init; } = new Dictionary<string, float>();
    public TfBotValueNet? ValueNet { get; init; }
    /// <summary><c>tfbots.neural</c>, <c>tfbots.echo</c>: the policy network's entry.</summary>
    public string? PolicyNet { get; init; }
    public TfBotModels? Models { get; init; }
}

/// <summary><c>rules</c>: what the bot was made for (information only).</summary>
public sealed class TfBotRules
{
    public int? TickHz { get; init; }
    public int? DecideHz { get; init; }
    public bool? TfEx { get; init; }
    /// <summary><c>nodes_per_second</c>: the computing the bot was made and trained with, in search nodes a second (user, 1/1: « le bot fonctionne et est
    /// entrainé selon une valeur CPU max attribuée »). A device that cannot give it is not offered the bot; null: 300000 for a search bot.</summary>
    public int? NodesPerSecond { get; init; }
    /// <summary><c>memory_mib</c>: the memory the bot needs while it plays, in MiB, its files' data included (user, 1/1: "Bots must declare their need
    /// of memory too"). 1 to 4096; null: 64.</summary>
    public int? MemoryMib { get; init; }
}

/// <summary><c>learning</c>: a bot that improves itself (docs/tfbot.md, "Bots that improve themselves").</summary>
public sealed class TfBotLearning
{
    /// <summary>"online" or "none".</summary>
    public string Mode { get; init; } = "none";
    public int SaveEveryGames { get; init; } = 1;
    public int KeepEvery { get; init; } = 1;
    /// <summary>For a network that mutates: the matches each side of a try plays (null: <see cref="TfBotMutate.GamesPerSide"/>).</summary>
    public int? GamesPerSide { get; init; }
    /// <summary>The bot learns (mode "online"): it plays from a live copy.</summary>
    public bool Online => Mode == "online";
}

/// <summary><c>lineage</c>: written by readers on a live copy.</summary>
public sealed class TfBotLineage
{
    /// <summary>"sha256:" + the identity hash of the placed file the line started from.</summary>
    public string Origin { get; init; } = "";
    public int Generation { get; init; }
    /// <summary>"sha256:" + the previous generation's identity hash (none at generation 0).</summary>
    public string? Parent { get; init; }
    public long Games { get; init; }
    public string? Updated { get; init; }
}

/// <summary>A valid <c>.tfbot</c> as read by <see cref="TfBotReader"/>.</summary>
public sealed class TfBotFile
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Version { get; init; } = "";
    public string? Author { get; init; }
    public string? License { get; init; }
    public string? Description { get; init; }
    /// <summary>Optional HTTPS link for a manual version check. The reader never opens it.</summary>
    public string? UpdateCheckUrl { get; init; }
    /// <summary>Optional HTTPS link to a replacement package. The reader never opens it.</summary>
    public string? DownloadUrl { get; init; }
    public TfBotModes Modes { get; init; }
    /// <summary><c>reaction_ms</c>: the bot learns what another player did only this long after it was applied in the game (0: at once; 50 when the file says nothing).</summary>
    public int ReactionMs { get; init; }
    public TfBotBrain Brain { get; init; } = new();
    public TfBotRules? Rules { get; init; }
    public TfBotLearning? Learning { get; init; }
    public TfBotLineage? Lineage { get; init; }
    /// <summary><c>character</c>: the bot's own look, or null (none, or a wrong one: <see cref="CharacterWhy"/>).</summary>
    public TfBotCharacter? Character { get; init; }
    /// <summary>What is wrong in <c>character</c>, for the log; null when nothing is.</summary>
    public string? CharacterWhy { get; init; }
    /// <summary><c>files</c>: entry name to "sha256:..." (checked against the bytes).</summary>
    public IReadOnlyDictionary<string, string> Files { get; init; } = new Dictionary<string, string>();
    /// <summary>The bytes of every entry listed in <c>files</c>.</summary>
    public IReadOnlyDictionary<string, byte[]> FileBytes { get; init; } = new Dictionary<string, byte[]>();
    /// <summary><c>bot.json</c> as stored.</summary>
    public byte[] Manifest { get; init; } = Array.Empty<byte>();
    /// <summary>SHA-256 of <c>bot.json</c> then each <c>files</c> entry in ordinal name order, 64 lower-case hex digits.</summary>
    public string IdentityHash { get; init; } = "";
    /// <summary>The identity hash's first 6 hex digits (logs, match reports).</summary>
    public string ShortHash => IdentityHash.Substring(0, 6);
    /// <summary>The bot learns: it plays from a live copy (<see cref="TfBotLive"/>).</summary>
    public bool Learns => Learning?.Online == true;
    /// <summary>Where it was read from (a path, or null).</summary>
    public string? Source { get; init; }
}
