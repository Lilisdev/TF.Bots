using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using TowerFall;

namespace TF.Bots;

/// <summary>The buttons a bot holds for one game update. Presses (JumpPressed, ...) are derived by
/// Hyperfold from the previous update: hold a button to keep it, release then hold to press again.
/// The game shoots when SHOOT is released, in the aimed direction.</summary>
public struct BotButtons
{
    /// <summary>-1, 0 or 1 (left/right, up/down; down is +1 as in TowerFall).</summary>
    public int MoveX, MoveY;
    /// <summary>Aim while SHOOT is held (zero: the archer's facing).</summary>
    public Vector2 Aim;
    public bool Jump, Shoot, Dodge;
}

/// <summary>What a bot sees each update: the running level, its own archer and its seat.</summary>
public readonly struct BotView
{
    public readonly Level Level;
    public readonly Player Me;
    /// <summary>The seat (TFGame.PlayerInputs index, 0..3).</summary>
    public readonly int Index;
    /// <summary>Engine.TimeMult: 1 at 60 updates a second (local matches, vanilla since TF.Replay left), 0.25 at TF.EX's 240/s online.</summary>
    public readonly float TimeMult;
    public BotView(Level level, Player me, int index, float timeMult) { Level = level; Me = me; Index = index; TimeMult = timeMult; }
}

/// <summary>A bot's brain: one per seat, made by its <see cref="BotKind"/> when the bot takes a
/// seat. Called once per game update during a match (never in menus: Hyperfold joins the archer
/// selection for it). Online, only the lobby leader's device runs it; its buttons travel to the
/// other players like a local controller's, so the other devices do not need the mod.</summary>
public interface IBotBrain
{
    /// <summary>A new round, or the archer died: forget plans in progress.</summary>
    void Reset();
    BotButtons Decide(in BotView view);
}

/// <summary>A kind of bot other mods can add (<see cref="BotRegistry.Register"/>).</summary>
public sealed class BotKind
{
    /// <summary>Stable id ("author.name"), saved in the settings.</summary>
    public string Id { get; }
    /// <summary>Short name shown in OPTIONS (upper case, a few letters).</summary>
    public string Name { get; }
    public Func<IBotBrain> Create { get; }
    /// <summary>The model's version, at most 6 characters (shown next to the name in place of
    /// "P1"/"P2"): Hyperfold's search bot shows the build commit's first 6 hex digits, the neural
    /// bot the first 6 hex digits of its network's SHA-256, a mod's bot what it registered ("" if none).</summary>
    public string Version => version ??= Shorten(versionOf?.Invoke() ?? "");
    /// <summary>What a player sees for this bot in place of "P1"/"P2": the leaderboard's name and "BOT"
    /// ("ORACLE BOT", "NOVA BOT"), then its version when it has one (user 13/12: the bot used in game has
    /// the same name as in the leaderboard, with "Bot" written after it, like NovaBot).</summary>
    public string Tag => Name + " BOT" + (Version.Length == 0 ? "" : " " + Version);
    readonly Func<string>? versionOf;
    string? version;
    internal BotKind(string id, string name, Func<IBotBrain> create, Func<string>? versionOf = null) { Id = id; Name = name; Create = create; this.versionOf = versionOf; }
    /// <summary>A search kind other than Hyperfold's own (a style, a registered <see cref="SearchBotSpec"/>):
    /// what its search plays with (null: Oracle as the mod plays it, or not a search bot).</summary>
    internal TF.Bots.Core.BotSearchSetup? Search { get; init; }
    /// <summary>Its reaction time in milliseconds: what another player does is known to it only that long after it
    /// was applied in the game (BotEyes). 0: at once. Applied to search and neural bots; a brain of another mod
    /// reads the level itself, so nothing can be hidden from it.</summary>
    public int ReactionMs { get; init; }
    /// <summary>Hyperfold's neural brain with a policy network.</summary>
    internal bool Neural { get; init; }
    /// <summary>The seat menus where it can be picked (<see cref="BotModes"/>; Hyperfold's own bots: both).</summary>
    public BotModes Modes { get; init; } = BotModes.Both;

    internal static string Shorten(string v)
    {
        v = (v ?? "").Trim();
        return v.Length <= 6 ? v : v.Substring(0, 6);
    }
}

/// <summary>The bots Hyperfold can seat. Hyperfold's own bot is <see cref="BuiltIn"/>; a mod
/// registers others from its constructor (declare TF.Bots as a dependency in meta.json).
/// The player picks one in OPTIONS > Bot (the default of a new bot seat); a seat can play another one
/// (<see cref="TF.Bots.Core.BotInput.Kind"/>, set by the seat menus).</summary>
public static class BotRegistry
{
    /// <summary>Hyperfold's own bot (search brain, path finding, reflexes).</summary>
    public const string BuiltIn = "hyperfold.search";
    /// <summary>Hyperfold's neural bot (Bot.Arena's trained network, TF.Bots/mod/Core/NeuralBot.Game.cs).</summary>
    public const string Neural = TF.Bots.Core.NeuralBot.Id;
    static readonly List<BotKind> kinds = new()
    {
        // User 12/12-13/12: names not after Hyperfold; the leaderboard calls the search bot Oracle.
        new BotKind(BuiltIn, "ORACLE", () => throw new InvalidOperationException("built in"), TF.Bots.Core.BotVersion.BuildCommit),
    };
    // Preserve the original embedded policy for saved seats and diagnostic replays only.
    // The picker lists the policies installed from .tfbot files, not a third default NN.
    static readonly BotKind legacyPolicy = new(Neural, "MOINEAU", () => new TF.Bots.Core.NeuralBot(), TF.Bots.Core.BotVersion.NeuralNetHash);

    /// <summary>The bot of Quest and Dark World: never listed, never picked.</summary>
    internal static readonly BotKind Coop = new(TF.Bots.Core.CoopBrain.Id, "BOT", () => new TF.Bots.Core.CoopBrain()) { Modes = BotModes.Coop };

    /// <summary>User 13/12: bots with a play style the player can pick (TF.Bots/mod/Core/BotStyles.cs).</summary>
    internal static (string Id, string Name, TF.Bots.Core.BotParams Params)[] Styles => TF.Bots.Core.BotStyles.All;

    static BotRegistry()
    {
        foreach (var (id, name, p) in Styles)
            kinds.Add(new BotKind(id, name, () => throw new InvalidOperationException("built in"), TF.Bots.Core.BotVersion.BuildCommit) { Search = TF.Bots.Core.BotSearchSetup.Style(p) });
    }

    /// <summary>A kind by id (null when none is registered under it).</summary>
    public static BotKind? Find(string? id) => id == Neural ? legacyPolicy : id == Coop.Id ? Coop : kinds.Find(k => k.Id == id);

    /// <summary>The search kinds (Hyperfold's own bot and its styles) play inside BotInput; the others through their brain.</summary>
    public static bool IsSearch(BotKind kind) => kind.Id == BuiltIn || kind.Search != null;

    public static IReadOnlyList<BotKind> All => kinds;

    /// <summary>Adds a kind of bot (an id registered again replaces the former one).</summary>
    public static BotKind Register(string id, string name, Func<IBotBrain> create) => Register(id, name, create, "");

    /// <summary>Adds a kind of bot with its version (at most 6 characters are shown, e.g. a hash).</summary>
    public static BotKind Register(string id, string name, Func<IBotBrain> create, string version) => Register(id, name, create, version, BotModes.Both);

    /// <summary>Adds a kind of bot listed only in the seat menus of <paramref name="modes"/>.</summary>
    public static BotKind Register(string id, string name, Func<IBotBrain> create, string version, BotModes modes)
    {
        if (create == null) throw new ArgumentNullException(nameof(create));
        string v = version ?? "";
        return Add(new BotKind(Checked(id), Shown(id, name), create, () => v) { Modes = Modes(modes) });
    }

    /// <summary>Adds a search bot described by data (TF.Bots: a .tfbot of brain hyperfold.search): Hyperfold's
    /// search with <paramref name="spec"/>'s weights, value network and models, played inside BotInput as
    /// Oracle is. Throws ArgumentException for an unknown weight, a value out of its range or a network
    /// that is not a value network.</summary>
    public static BotKind RegisterSearch(string id, string name, string version, SearchBotSpec spec, BotModes modes = BotModes.Both)
    {
        if (spec == null) throw new ArgumentNullException(nameof(spec));
        var setup = TF.Bots.Core.BotSearchSetup.From(spec);
        string v = version ?? "";
        return Add(new BotKind(Checked(id), Shown(id, name), () => throw new InvalidOperationException("a search kind plays inside BotInput"), () => v) { Search = setup, Modes = Modes(modes), ReactionMs = Reaction(spec.ReactionMs) });
    }

    /// <summary>Adds a neural bot described by data (TF.Bots: a .tfbot of brain hyperfold.neural): Hyperfold's
    /// neural brain with the policy network <paramref name="policyNet"/> (HFNN bytes). Throws ArgumentException
    /// when the network is not a policy the brain can play (its observation size, 12 or 16 outputs).</summary>
    public static BotKind RegisterNeural(string id, string name, string version, byte[] policyNet, BotModes modes = BotModes.Both, int reactionMs = 0)
    {
        if (policyNet == null) throw new ArgumentNullException(nameof(policyNet));
        TF.Bots.Core.NeuralNet net;
        try { net = TF.Bots.Core.NeuralNet.Read(new System.IO.MemoryStream(policyNet, false)); }
        catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException) { throw new ArgumentException("policy network: " + e.Message); }
        _ = new TF.Bots.Core.NeuralBrain(net);
        string v = version ?? "";
        return Add(new BotKind(Checked(id), Shown(id, name), () => new TF.Bots.Core.NeuralBot(net, reactionMs), () => v) { Modes = Modes(modes), ReactionMs = Reaction(reactionMs), Neural = true });
    }

    /// <summary>Adds a bot that imitates a player (TF.Bots: a .tfbot of brain hyperfold.echo): <paramref name="net"/>
    /// as <see cref="TF.Bots.Core.EchoBot"/> reads it. Throws ArgumentException for another network.</summary>
    public static BotKind RegisterEcho(string id, string name, string version, byte[] net, BotModes modes = BotModes.Versus, int reactionMs = 0)
    {
        if (net == null) throw new ArgumentNullException(nameof(net));
        TF.Bots.Core.NeuralNet read;
        try { read = TF.Bots.Core.NeuralNet.Read(new System.IO.MemoryStream(net, false)); }
        catch (Exception e) when (e is System.IO.IOException or System.IO.InvalidDataException) { throw new ArgumentException("policy network: " + e.Message); }
        _ = new TF.Bots.Core.EchoBot(read);
        string v = version ?? "";
        return Add(new BotKind(Checked(id), Shown(id, name), () => new TF.Bots.Core.EchoBot(read, reactionMs), () => v) { Modes = Modes(modes), ReactionMs = Reaction(reactionMs), Neural = true });
    }

    static int Reaction(int ms) => ms >= 0 && ms <= TF.Bots.Core.BotEyes.MaxMs ? ms : throw new ArgumentException($"reaction time {ms} ms outside [0, {TF.Bots.Core.BotEyes.MaxMs}]");

    /// <summary>Removes a kind another mod registered (TF.Bots: a .tfbot taken out of the folder); false
    /// when none is registered under <paramref name="id"/>. A seat playing it falls back to OPTIONS' bot.</summary>
    public static bool Unregister(string id)
    {
        if (id == BuiltIn || id == Neural || Array.Exists(Styles, s => s.Id == id)) throw new ArgumentException("id taken by Hyperfold's own bot");
        int at = kinds.FindIndex(k => k.Id == id);
        if (at < 0) return false;
        kinds.RemoveAt(at);
        Console.WriteLine($"[Hyperfold] bot unregistered: {id}");
        return true;
    }

    /// <summary>Raised when a seat menu is about to list the bots (the local seat picker opens, or its
    /// bot list): TF.Bots reads its folders again then, so a new .tfbot shows up without a restart.</summary>
    public static event Action? Listing;

    internal static void RaiseListing()
    {
        try { Listing?.Invoke(); }
        catch (Exception e) { Console.WriteLine("[Hyperfold] bot listing: " + e.Message); }
    }

    /// <summary>The kinds a seat menu of <paramref name="mode"/> lists (Versus or Coop).</summary>
    public static IReadOnlyList<BotKind> For(BotModes mode) => kinds.FindAll(k => (k.Modes & mode) != 0);

    static string Checked(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("id");
        if (id == BuiltIn || id == Neural || Array.Exists(Styles, s => s.Id == id)) throw new ArgumentException("id taken by Hyperfold's own bot");
        return id;
    }

    static string Shown(string id, string name) => string.IsNullOrWhiteSpace(name) ? id.ToUpperInvariant() : name.ToUpperInvariant();

    static BotModes Modes(BotModes modes) => (modes & BotModes.Both) != 0 ? modes & BotModes.Both : throw new ArgumentException("modes: Versus, Coop or both");

    static BotKind Add(BotKind kind)
    {
        int at = kinds.FindIndex(k => k.Id == kind.Id);
        if (at >= 0) kinds[at] = kind; else kinds.Add(kind);
        Console.WriteLine($"[Hyperfold] bot registered: {kind.Id} ({kind.Name})");
        return kind;
    }

    /// <summary>The kind picked in OPTIONS (Hyperfold's own when the saved id is not registered).</summary>
    public static BotKind Selected
    {
        get
        {
            // Tests only (page ?preview=<kind id>): this kind plays, whatever OPTIONS says.
            string? forced = Environment.GetEnvironmentVariable("HYPERFOLD_PREVIEW");
            string id = forced is { Length: > 0 } ? forced : BotHost.SelectedId() ?? BuiltIn;
            return Find(id) ?? kinds[0];
        }
    }
}
