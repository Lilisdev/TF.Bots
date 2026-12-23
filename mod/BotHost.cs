using System;
using System.Linq;
using FortRise;
using TowerFall;
using TF.Bots.Core;

namespace TF.Bots;

// Only framework and game types cross FortRise's per-mod load contexts. No host is required.
public static class BotHost
{
    internal static Func<string?> SelectedId = () => TfBotsMod.Instance?.GetSettings<BotSettings>()?.Kind;
    internal static Func<int> Delay = () => 0;
    internal static Func<bool> Held = () => false;
    internal static Func<bool> OnlineNow = () => false;
    internal static Func<bool> InMatch = () => false;
    internal static Func<bool> Replaying = () => false;
    internal static Func<int> InputDelay = () => 0;
    internal static Func<PlayerInput, InputState, InputState> Synced = (_, input) => input;
    internal static Func<PlayerInput, InputState, InputState> Feed = (_, input) => input;
    internal static bool Managed { get; private set; }

    public static void Configure(Func<string?> selected, Func<int> delay, Func<bool> held,
        Func<bool> online, Func<bool> inMatch, Func<bool> replaying, Func<int> inputDelay,
        Func<PlayerInput, InputState, InputState> synced, Func<PlayerInput, InputState, InputState> feed)
    {
        SelectedId = selected; Delay = delay; Held = held; OnlineNow = online;
        InMatch = inMatch; Replaying = replaying; InputDelay = inputDelay;
        Synced = synced; Feed = feed; Managed = true;
    }

    public static PlayerInput Create(string? id) => new BotInput(id);
    /// <summary>A seat's reaction time in milliseconds (below 0: the bot's own, from its file).</summary>
    public static void SetReaction(PlayerInput? input, int ms) { if (input is BotInput bot) bot.ReactionChoice = ms < 0 ? null : ms; }
    public static int Reaction(PlayerInput? input) => (input as BotInput)?.ReactionMs ?? 0;
    public static string? KindId(PlayerInput? input) => (input as BotInput)?.Kind.Id;
    public static bool IsBot(PlayerInput? input) => input is BotInput;
    public static string Selected() => BotRegistry.Selected.Id;
    public static string[][] List()
    {
        BotRegistry.RaiseListing();
        return BotRegistry.All.Select(k => new[] { k.Id, k.Name, k.Version, k.Tag, ((int)k.Modes).ToString(),
            // Its own reaction time, or -1: a brain of another mod reads the level itself, nothing can be hidden from it.
            (BotRegistry.IsSearch(k) || k.Neural ? k.ReactionMs : -1).ToString() }).ToArray();
    }
}

public sealed class BotSettings : ModuleSettings
{
    public string? Kind { get; set; }
    public override void Create(ISettingsCreate settings)
    {
        if (BotHost.Managed || TfBotsMod.NetworkModLoaded) return;
        BotRegistry.RaiseListing();
        var choices = BotRegistry.For(BotModes.Versus).ToArray();
        var names = choices.Select(k => k.Tag).Prepend("OFF").ToArray();
        settings.CreateOptions("Player 2 bot", choices.FirstOrDefault(k => k.Id == Kind)?.Tag ?? "OFF", names,
            pick => Kind = pick.Item2 == 0 ? null : choices[pick.Item2 - 1].Id);
    }
}
