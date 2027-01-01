using System;
using System.Linq;
using FortRise;
using TF.Bots.Core;
using TowerFall;

namespace TF.Bots;

/// <summary>TF.Bots' page in the game's mod options. A change applies at once, without a restart.</summary>
public sealed class BotSettings : ModuleSettings
{
    /// <summary>The bot of seat 2 (its id; null: none). The name dates from when there was one bot seat.</summary>
    public string? Kind { get; set; }
    public string? Seat3 { get; set; }
    public string? Seat4 { get; set; }
    /// <summary>The reaction time of the bots seated here, in milliseconds.</summary>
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

    internal string?[] Seats => [null, Kind, Seat3, Seat4];

    internal static string SeatTitle(int index) => $"Player {index + 1} bot";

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
            // A list for each seat: the page reads the names as they are now, and a bot already on another seat is said TAKEN.
            var lists = Enumerable.Range(1, 3).Select(seat => BotOptions.NamesFor(Seats, seat, bots)).ToArray();
            void Chosen() { for (int n = 0; n < lists.Length; n++) BotOptions.NamesFor(Seats, n + 1, bots).CopyTo(lists[n], 0); BotSeats.Apply(); }
            string Shown(int seat) => lists[seat - 1][Array.IndexOf(BotOptions.Names(bots), BotOptions.NameOf(Seat(seat), bots))];
            settings.CreateOptions(SeatTitle(1), Shown(1), lists[0], pick => { Kind = BotOptions.IdAt(pick.Item2, bots); Chosen(); }, BotOptions.SeatHint(Environment.ProcessorCount));
            settings.CreateOptions(SeatTitle(2), Shown(2), lists[1], pick => { Seat3 = BotOptions.IdAt(pick.Item2, bots); Chosen(); }, BotOptions.SeatHint(Environment.ProcessorCount));
            settings.CreateOptions(SeatTitle(3), Shown(3), lists[2], pick => { Seat4 = BotOptions.IdAt(pick.Item2, bots); Chosen(); }, BotOptions.SeatHint(Environment.ProcessorCount));
            settings.CreateOptions("Reaction time", BotOptions.ReactionName(BotOptions.Reaction(ReactionMs)), BotOptions.ReactionNames,
                pick => { ReactionMs = BotOptions.Reactions[pick.Item2]; BotSeats.Apply(); }, "HOW LATE BOTS SEE WHAT YOU DO (NOT THE BOTS OF OTHER AUTHORS)");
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
            bot.KindId = id; bot.ReactionChoice = BotOptions.Reaction(options.ReactionMs);
            inputs[seat] = bot; seated++;
        }
    }
}
