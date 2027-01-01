using System;
using System.Collections.Generic;
using System.Linq;
using FortRise;
using TF.Bots.Core;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots;

/// <summary>TF.Bots' page in the game's mod options. A change applies at once, without a restart.</summary>
public sealed class BotSettings : ModuleSettings
{
    /// <summary>The bot of seat 2 (its id; null: none). The name dates from when there was one bot seat.</summary>
    public string? Kind { get; set; }
    public string? Seat3 { get; set; }
    public string? Seat4 { get; set; }
    /// <summary>The reaction time of each seat's bot, chosen as its version (user, 1/1: the bot, then its version); null: <see cref="ReactionMs"/>.</summary>
    public int? KindMs { get; set; }
    public int? Seat3Ms { get; set; }
    public int? Seat4Ms { get; set; }
    /// <summary>The reaction time of a seat that has none of its own: before 0.4.28 one option for all.</summary>
    public int ReactionMs { get; set; } = BotOptions.DefaultReaction;
    /// <summary>How much a bot may compute a frame, in milliseconds of search (user, 31/12: "Can we restrict CPU usage for bots ?"): 0, no limit.</summary>
    public int CpuMs { get; set; }
    /// <summary>Learning bots learn from the matches played here. Off: they play what they know.</summary>
    public bool Learn { get; set; } = true;

    /// <summary>In Versus a bot wears the look its file brings, if any. Off: a free archer.</summary>
    public bool Looks { get; set; } = true;

    /// <summary>Local matches with bots go to the TF.Bots server, unless the player says no (user, 30/12: "by default"). Null: the player was not told yet, and nothing is sent before.</summary>
    public bool? SendMatches { get; set; }
    /// <summary>Looks for newer bots once a start: those of the TF.Bots server are offered, those whose own file says where its updates are install by themselves (user, 1/1).</summary>
    public bool LookForUpdates { get; set; } = true;

    /// <summary>The bot chosen for a seat (0 to 3), or null.</summary>
    internal string? Seat(int index) => index switch { 1 => Kind, 2 => Seat3, 3 => Seat4, _ => null };

    internal int Reaction(int index) => BotOptions.Reaction((index switch { 1 => KindMs, 2 => Seat3Ms, 3 => Seat4Ms, _ => null }) ?? ReactionMs);
    void Sit(int index, string? id) { if (index == 1) Kind = id; else if (index == 2) Seat3 = id; else Seat4 = id; }
    void React(int index, int ms) { if (index == 1) KindMs = ms; else if (index == 2) Seat3Ms = ms; else Seat4Ms = ms; }

    internal string?[] Seats => [null, Kind, Seat3, Seat4];

    internal static string SeatTitle(int index) => $"Player {index + 1} bot";

    static SeatLine Line(List<SeatLine> lines, SeatLine line) { lines.Add(line); return line; }

    public override void OnVerify() { ReactionMs = BotOptions.Reaction(ReactionMs); CpuMs = BotOptions.Cpu(CpuMs); }

    public override void Create(ISettingsCreate settings)
    {
        // No header first: FortRise selects the first line under the mod's name, and a header cannot be left.
        // A host mod seats the bots itself (BotHost.Configure): the seats are chosen there.
        if (!BotHost.Managed)
        {
            BotRegistry.RaiseListing();
            var bots = BotOptions.Offered(BotRegistry.For(BotModes.Versus)
                // A bot already on a seat stays listed even when it asks more than BOT CPU or the device gives: the seat never says OFF while its bot plays (critique 1/1).
                .Where(k => k.Id == Kind || k.Id == Seat3 || k.Id == Seat4 || BotOptions.Fits(CpuMs, k.NodesPerSecond, TF.Bots.Core.BotCosts.NodesHere(k.Id))).Select(k => (k.Id, k.Label, BotRegistry.IsBuiltIn(k.Id))).ToArray(), [Kind, Seat3, Seat4]);
            var lines = new List<SeatLine>();
            void Changed() { BotSeats.Apply(); foreach (var line in lines) line.Say(); }
            for (int n = 1; n <= 3; n++)
            {
                int seat = n;
                // Saved twice before 0.4.28: the second one does not sit, and the line says it.
                settings.CreateCustomOptions(() => Line(lines, new SeatLine(SeatTitle(seat).ToUpperInvariant(), false, () => BotOptions.NameOf(Seat(seat), bots) + (BotOptions.Taken(Seats, seat) ? " TAKEN" : ""),
                    () => { Sit(seat, BotOptions.Next(Seats, seat, bots)); Changed(); })));
                settings.CreateCustomOptions(() => Line(lines, new SeatLine($"Player {seat + 1} version".ToUpperInvariant(), true,
                    () => Seat(seat) is { } id && BotRegistry.Find(id) is { } kind ? BotOptions.Version(kind.Reacts ? Reaction(seat) : 0, BotHost.Rated?.Invoke(id)) : "-",
                    () => { React(seat, BotOptions.Reactions[(Array.IndexOf(BotOptions.Reactions, Reaction(seat)) + 1) % BotOptions.Reactions.Length]); Changed(); })));
            }
            settings.CreateOptions("Bot CPU", BotOptions.CpuName(CpuMs), BotOptions.CpuNames, pick => CpuMs = BotOptions.Cpus[pick.Item2], "A BOT THAT ASKS FOR MORE IS NOT LISTED");
        }
        settings.CreateOnOff("Bots own looks", Looks, on => Looks = on, "IN VERSUS, WHEN A BOT BRINGS ONE. OFF: A FREE ARCHER");
        settings.CreateOnOff("Bots learn", Learn, on => { Learn = on; TfBotsMod.Instance?.Scan(true); }, "BOTS MADE TO LEARN IMPROVE FROM YOUR MATCHES");
        settings.CreateHeader("SERVER"); // the font has no small letters, and a header is drawn as written
        // Without a server the choice is shown, and says why it does nothing.
        string none = Online.Server == null ? "THERE IS NO SERVER YET" : "";
        settings.CreateOnOff("Send my matches", SendMatches != false, Online.Choose, none != "" ? none : "MOVES AND RESULTS ONLY: NO NAME, NO ACCOUNT");
        settings.CreateOnOff("Update bots", LookForUpdates, on => LookForUpdates = on, "ONCE A START, FOR THE BOTS WITH A *");
        if (Online.Server != null) settings.CreateButton("Look now", () => Online.Look(true), "THE ANSWER COMES IN THE MAIN MENU");
        foreach (var bot in TfBotsMod.Instance?.Updated() ?? [])
            settings.CreateButton("Former " + bot.Name, () => TfBotsMod.Instance?.GoBack(bot.Id), "PLAYS THE VERSION BEFORE THE LAST UPDATE");
    }
}

/// <summary>A line of the page for a seat: CONFIRM goes to the next choice. FortRise's own lists are made once; here the bots to choose change with the other seats.</summary>
internal sealed class SeatLine : OptionsButton
{
    readonly Func<string> says; readonly bool wide;

    /// <param name="wide">Its text, longer than the page's others, starts after the title instead of being centred over it.</param>
    internal SeatLine(string title, bool wide, Func<string> says, Action next) : base(title)
    {
        this.says = says; this.wide = wide;
        SetCallbacks(Say, null, null, () => { next(); return true; });
    }

    internal void Say() => State = says();

    public override void Render()
    {
        if (!wide) { base.Render(); return; }
        string text = State; State = "";
        try { base.Render(); } finally { State = text; }
        Draw.OutlineTextJustify(TFGame.Font, text, Position + new Vector2(8f, 0f), Selected ? SelectedColor : NotSelectedColor, Color.Black, new Vector2(0f, 0.5f), 1f);
    }
}

/// <summary>The bots of the options on their seats.</summary>
internal static class BotSeats
{
    /// <summary>After the game assigned its controllers, or an option changed: an empty seat gets its bot, a bot whose option
    /// changed is replaced or leaves. A person's controller is never touched.</summary>
    internal static void Apply()
    {
        if (BotHost.Managed || AssignBotInput.On || TFGame.PlayerInputs is not { } inputs || TfBotsMod.Instance?.GetSettings<BotSettings>() is not { } options) return;
        int seated = 0;
        for (int seat = 1; seat < inputs.Length; seat++)
        {
            var had = inputs[seat] as BotInput;
            if (inputs[seat] != null && had == null) continue;
            string? id = options.Seat(seat);
            if (id == null || BotOptions.Taken(options.Seats, seat) || BotRegistry.Find(id) is not { } kind || !kind.Modes.HasFlag(BotModes.Versus) || seated >= BotHost.MostBots())
            {
                if (had == null) continue;
                inputs[seat] = null;
                // Its archer would stay joined with nobody to play it.
                if (TFGame.Instance?.Scene is MainMenu && seat < TFGame.Players.Length)
                {
                    TFGame.Players[seat] = false;
                    // Nor does its own look stay on the empty seat, or on whoever sits there next.
                    if (BotLooks.Undress(TFGame.Characters[seat], BotLooks.ShownBeside(seat)) is { } free)
                        (TFGame.Characters[seat], TFGame.AltSelect[seat]) = (free, ArcherData.ArcherTypes.Normal);
                }
                continue;
            }
            var bot = had ?? new BotInput(id);
            bot.KindId = id; bot.ReactionChoice = options.Reaction(seat);
            inputs[seat] = bot; seated++;
        }
    }
}
