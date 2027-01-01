using System;
using System.Linq;
using FortRise;
using TowerFall;
using TF.Bots.Core;

namespace TF.Bots;

/// <summary>The controller of a seat, for other mods. Only framework and game types cross FortRise's per-mod load contexts.
/// TF.Bots needs no other mod: everything here has a default that plays local matches.</summary>
public static class BotHost
{
    internal static Func<string?> SelectedId = () => TfBotsMod.Instance?.GetSettings<BotSettings>()?.Kind;
    internal static Func<int> Delay = () => 0;
    internal static Func<bool> Held = () => false;
    internal static Func<bool> InMatch = () => false;
    internal static Func<bool> Replaying = () => false;
    internal static Func<int> InputDelay = () => 0;
    internal static Func<PlayerInput, InputState, InputState> Synced = (_, input) => input;
    internal static Func<PlayerInput, InputState, InputState> Feed = (_, input) => input;
    internal static bool Managed { get; private set; }

    /// <summary>Another mod takes the seats over: it chooses the bots, and in a match it carries (<paramref name="inMatch"/>) it takes
    /// each seat's buttons (<paramref name="feed"/>) and gives those to play. Kept as it was for the mods built on it;
    /// <paramref name="online"/> is no longer read.</summary>
    public static void Configure(Func<string?> selected, Func<int> delay, Func<bool> held,
        Func<bool> online, Func<bool> inMatch, Func<bool> replaying, Func<int> inputDelay,
        Func<PlayerInput, InputState, InputState> synced, Func<PlayerInput, InputState, InputState> feed)
    {
        SelectedId = selected; Delay = delay; Held = held;
        InMatch = inMatch; Replaying = replaying; InputDelay = inputDelay;
        Synced = synced; Feed = feed; Managed = true;
    }

    /// <summary>Set by a mod that has measured the bots (BOT LEAGUE): of a bot, by its id, a row for each reaction time: milliseconds, CPU and rating as they are shown
    /// ("67", "950M/S", "9.5"). The options then say them beside each version (0.4.28).</summary>
    public static Func<string, string[][]>? Rated { get; set; }

    public static PlayerInput Create(string? id) => new BotInput(id);
    /// <summary>A seat's reaction time in milliseconds (below 0: the bot's own, from its file).</summary>
    public static void SetReaction(PlayerInput? input, int ms) { if (input is BotInput bot) bot.ReactionChoice = ms < 0 ? null : ms; }
    public static int Reaction(PlayerInput? input) => (input as BotInput)?.ReactionMs ?? 0;
    /// <summary>A seat's BOT CPU, as the option saves it (below 0: the option). Since TF.BotLoader 0.4.15 search nodes a second, counted, the same on
    /// every device: 0 is 300000 (what our bots spend at most), 12 is 150000, 6 is 75000, 2 is 30000; never more than the bot's file asks. The bot plans
    /// as it chooses within it. BOT LEAGUE plays at 0, as its ratings were measured.</summary>
    public static void SetCpu(PlayerInput? input, int ms) { if (input is BotInput bot) bot.CpuChoice = ms < 0 ? null : ms; }
    /// <summary>The search nodes a second a seat's bot asks, instead of what its file says (0 or below: its file's): a variant of the bot (TF.BotLoader 0.4.15).
    /// The bot declares what it needs; SetCpu, or the option, is only the upper limit.</summary>
    public static void SetNodes(PlayerInput? input, int nodesPerSecond) { if (input is BotInput bot) bot.NodesChoice = nodesPerSecond > 0 ? nodesPerSecond : null; }
    /// <summary>Whether a bot that learns does so from the match this seat plays (TF.BotLoader 0.4.24; yes unless told). BOT LEAGUE says no: the seat then plays the bot as its file gives it, the one its rating was measured on.</summary>
    public static void SetLearns(PlayerInput? input, bool learns) { if (input is not BotInput bot) return; bot.Learns = learns; if (!learns && bot.Kind is { } kind && BotRegistry.Find(kind.Id)?.AsGiven == kind) Console.WriteLine($"[TF.Bots] {kind.Id} plays as its file gives it"); }
    public static string? KindId(PlayerInput? input) => (input as BotInput)?.Kind.Id;
    public static bool IsBot(PlayerInput? input) => input is BotInput;
    /// <summary>How much this bot struggled to compute since it took its seat, 0 to 1 (docs/commands.md).</summary>
    public static float LateShare(PlayerInput? input) => (input as BotInput)?.LateShare ?? 0f;
    /// <summary>A host mod that puts controllers of its own in TFGame.PlayerInputs during a match, and reads the bot's buttons by GetState once an update, says which player the
    /// bot is (that of Level.GetPlayer) and by how many 60 Hz frames its buttons reach the archer. Called when the match begins; <paramref name="seat"/> -1 when it ends: the seat is
    /// again the place in TFGame.PlayerInputs (0.4.28). False: not a bot, or no such seat.</summary>
    public static bool Sit(PlayerInput? input, int seat, int inputDelay) => input is BotInput bot && bot.Sit(seat, inputDelay);

    /// <summary>How many bots this device can compute, each on its own core, one left for the game. A mod that seats bots itself asks it before adding one;
    /// a bot computed elsewhere (a server, another player's device) does not count.</summary>
    public static int MostBots() => BotOptions.Most(Environment.ProcessorCount);
    public static string Selected() => BotRegistry.Selected.Id;
    public static string[][] List()
    {
        BotRegistry.RaiseListing();
        return BotRegistry.All.Select(k => new[] { k.Id, k.Name, k.Version, k.Tag, ((int)k.Modes).ToString(),
            // Its own reaction time, or -1: a brain of another mod reads the level itself, nothing can be hidden from it.
            (k.Reacts ? k.ReactionMs : -1).ToString(),
            // Its name for a list: with * or ** when its version changes, with its number when it does not.
            k.Label,
            // What its file says of it, "" when nothing (0.4.9).
            k.About,
            // Who made it, "" when nothing (0.4.10).
            k.Author,
            // Where it comes from (0.4.30): "mod:NAME" when a mod brings it, "player", "update" (browser update), "" for TF.Bots' own.
            k.From,
            // The memory it needs while it plays, in MiB (0.4.30; 64 when its file does not say).
            k.MemoryMib.ToString(),
            // The middle of the head on its card, "x,y" (0.4.22).
            $"{k.Head.X},{k.Head.Y}",
            // The CPU it asks, in search nodes a second (0.4.24): what its file says, else 300000; every bot declares it, one that does not search too (0.4.25; before, "0" for those).
            (k.NodesPerSecond > 0 ? k.NodesPerSecond : TF.Bots.Core.BotBrain.DefaultNodesPerSecond).ToString() }).ToArray();
    }
}
