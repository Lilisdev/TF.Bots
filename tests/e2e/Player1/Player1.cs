using System;
using System.Collections.Generic;
using System.Linq;
using FortRise;
using HarmonyLib;
using Microsoft.Extensions.Logging;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TfBotsE2E;

/// <summary>
/// Test-only FortRise mod (E2E_PLAYER1=1, never shipped). It knows nothing about TF.Bots: it plays
/// player 1 as a gamepad would, through TowerFall's menus, and reports what anyone can see on screen.
/// Main menu → VERSUS → join → START → a tower → play → at the match end QUIT → exit the game.
/// Every log line starts with "[e2e] "; the harness reads only those and the game's own log.
/// </summary>
public sealed class Player1Mod : Mod
{
    internal static readonly bool On = Environment.GetEnvironmentVariable("E2E_PLAYER1") == "1";

    public Player1Mod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        if (!On) return;
        Script.Interop = context.Interop;
        context.Harmony.PatchAll(typeof(Player1Mod).Assembly);
        Script.Say("player 1 ready");
    }
}

/// <summary>Player 1's controller: one-update button pulses in menus, a simple play script in levels.</summary>
internal class Pad : PlayerInput
{
    internal static readonly Pad Instance = new();
    internal enum Button { Confirm, Back, Start, Up, Down, Left, Right }
    readonly Dictionary<Button, long> pulses = new();
    /// <summary>E2E_DEVICES=KEYBOARD,TOUCH GAMEPAD,XINPUT: what the player holds, the next one at each press in the league's pages.</summary>
    static readonly string[] devices = Environment.GetEnvironmentVariable("E2E_DEVICES") is { Length: > 0 } d ? d.Split(',') : [];
    int held; string Held => devices.Length > 0 ? devices[held % devices.Length] : "";
    internal void Press(Button b) { pulses[b] = Script.Tick + 1; held++; }
    bool P(Button b) => pulses.TryGetValue(b, out var t) && t == Script.Tick;
    Subtexture Icon_ => TFGame.MenuAtlas[Held == "KEYBOARD" ? "controls/keyboard/icon" : "controls/xb360/player1"];
    static Subtexture Stick => TFGame.MenuAtlas["controls/xb360/stick"];

    public override bool MenuConfirm => P(Button.Confirm);
    public override bool MenuConfirmCheck => P(Button.Confirm);
    public override bool MenuBack => P(Button.Back);
    public override bool MenuBackCheck => P(Button.Back);
    public override bool MenuStart => P(Button.Start);
    public override bool MenuStartCheck => P(Button.Start);
    public override bool MenuAlt => false;
    public override bool MenuAltCheck => false;
    public override bool MenuAlt2 => false;
    public override bool MenuAlt2Check => false;
    public override bool MenuArrows => false;
    public override bool MenuArrowsCheck => false;
    public override bool MenuSkipReplay => false;
    public override bool MenuSaveReplay => false;
    public override bool MenuSaveReplayCheck => false;
    public override bool MenuUp => P(Button.Up);
    public override bool MenuDown => P(Button.Down);
    public override bool MenuLeft => P(Button.Left);
    public override bool MenuRight => P(Button.Right);
    public override bool MenuUpCheck => P(Button.Up);
    public override bool MenuDownCheck => P(Button.Down);
    public override bool MenuLeftCheck => false;
    public override bool MenuRightCheck => false;
    public override Subtexture Icon => Icon_;
    public override Subtexture ArrowsIcon => Icon_;
    public override Subtexture ConfirmIcon => Icon_;
    public override Subtexture BackIcon => Icon_;
    public override Subtexture AltIcon => Icon_;
    public override Subtexture Alt2Icon => Icon_;
    public override Subtexture StartIcon => Icon_;
    public override Subtexture SkipReplayIcon => Icon_;
    public override Subtexture SaveReplayIcon => Icon_;
    public override Subtexture JumpIcon => Icon_;
    public override Subtexture ShootIcon => Icon_;
    public override Subtexture AltShootIcon => Icon_;
    public override Subtexture DodgeIcon => Icon_;
    public override Subtexture MoveIcon => Stick;
    public override Subtexture UpIcon => Stick;
    public override Subtexture DownIcon => Stick;
    public override Subtexture LeftIcon => Stick;
    public override Subtexture RightIcon => Stick;
    public override bool Attached => true;
    public override string Name => devices.Length > 0 ? Held : "E2E P1";
    public override string ID => "E2E-P1";

    long stateTick = -1;
    InputState state;
    bool prevJump, prevShoot, prevDodge;

    public override InputState GetState()
    {
        if (stateTick == Script.Tick) return state;
        stateTick = Script.Tick;
        var (moveX, jump, shoot, dodge, aim) = Script.Play();
        state = new InputState
        {
            MoveX = moveX, AimAxis = aim,
            JumpCheck = jump, JumpPressed = jump && !prevJump,
            ShootCheck = shoot, ShootPressed = shoot && !prevShoot,
            DodgeCheck = dodge, DodgePressed = dodge && !prevDodge,
        };
        prevJump = jump; prevShoot = shoot; prevDodge = dodge;
        return state;
    }
}

/// <summary>E2E_CARRIED=1: a netplay engine that puts its own controller on the bot's seat: it reads the bot once an update and plays its buttons 4 frames later,
/// and tells the bot its seat by BotHost.Sit, as such a mod does.</summary>
internal sealed class Carrier(PlayerInput bot) : Pad
{
    const int Delay = 4;
    readonly Queue<InputState> late = new(); InputState now; long read = -1;
    public override string Name => "CARRIER";
    public override InputState GetState()
    {
        if (read == Script.Tick) return now;
        read = Script.Tick; late.Enqueue(bot.GetState());
        now = late.Count > Delay ? late.Dequeue() : default;
        return now;
    }

    internal static void Take(int seat)
    {
        if (TFGame.PlayerInputs[seat] is not { } held || held is Pad) return;
        var host = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "TF.BotLoader").GetType("TF.Bots.BotHost")!;
        Script.Say($"seat {seat + 1} carried: {host.GetMethod("Sit")!.Invoke(null, [held, seat, Delay])}");
        TFGame.PlayerInputs[seat] = new Carrier(held);
    }
}

internal static class Script
{
    internal static long Tick;
    static long sceneTicks, lastPress, doneAt;
    static object? lastScene;
    static bool movesSaid;
    static readonly int Rounds = int.TryParse(Environment.GetEnvironmentVariable("E2E_ROUNDS"), out int rounds) ? rounds : 0;
    /// <summary>E2E_LEAGUE=close: the game is closed on the first screen of the end, nothing pressed there.</summary>
    static bool closing;
    static bool leagueNext;   // seen once: each later frame would put the exit off
    static bool matchDone, exiting, endChosen, startPressed;
    static readonly HashSet<string> said = new();
    // What player 2 did, as seen on screen: distinct positions and arrows it fired.
    static readonly HashSet<(int, int)> p2Cells = new();
    static int p2Arrows, lastP2ArrowCount = -1;

    internal static void Say(string line) => Console.WriteLine("[e2e] " + line);
    static void Once(string line) { if (said.Add(line)) Say(line); }

    static void Press(Pad.Button b, int every)
    {
        if (Tick - lastPress < every) return;
        lastPress = Tick;
        Pad.Instance.Press(b);
    }

    internal static void Update()
    {
        Tick++;
        var scene = Engine.Instance?.Scene;
        if (!ReferenceEquals(scene, lastScene)) { lastScene = scene; sceneTicks = 0; Say($"scene {scene?.GetType().Name}"); }
        sceneTicks++;
        // A virtual display gives the window no focus; the game would pause.
        if (Engine.Instance is Engine e && !e.IsActive) typeof(Game).GetProperty("IsActive")!.GetSetMethod(true)!.Invoke(e, new object[] { true });
        if (exiting && Tick - doneAt > 120) { Say("exit"); Engine.Instance?.Exit(); exiting = false; }
    }

    /// <summary>Player 1 is this pad. Seat 2 is left to whatever the game and its mods put there.</summary>
    internal static void Assign()
    {
        TFGame.PlayerInputs[0] = Pad.Instance;
        MenuInput.UpdateInputs();
    }

    /// <summary>A question on the screen: the first of E2E_ANSWERS it offers is picked, as with a pad.</summary>
    static bool Answered(MainMenu menu)
    {
        var modal = menu.Layers.Values.SelectMany(l => l.Entities).OfType<UIModal>().FirstOrDefault();
        if (modal == null) return false;
        var names = modal.OptionNames.ToList(); string text = string.Join(" / ", modal.FillerNames);
        Once("question: " + text + " [" + string.Join(", ", names) + "]");
        string? pick = (Environment.GetEnvironmentVariable("E2E_ANSWERS") ?? "").Split(',').FirstOrDefault(names.Contains);
        if (pick == null) { Fail("no answer for: " + text); return true; }
        int at = Traverse.Create(modal).Field<int>("optionIndex").Value, to = names.IndexOf(pick);
        if (at != to) Press(at < to ? Pad.Button.Down : Pad.Button.Up, 20);
        else { Press(Pad.Button.Confirm, 40); if (lastPress == Tick) Once("answered " + pick + " to: " + text); }
        return true;
    }

    /// <summary>E2E_OPTIONS="MOD|TITLE=VALUE|TITLE=VALUE": that mod's page of options, as MODS opens it, walked with the pad.</summary>
    /// <summary>E2E_ARCHERS=N: N times right in the archer selection, before joining; the archers seen are said.</summary>
    static int scrolls = int.TryParse(Environment.GetEnvironmentVariable("E2E_ARCHERS"), out int n) ? n : 0;
    static readonly SortedSet<string> offered = new(StringComparer.Ordinal);
    static readonly string[] wishes = (Environment.GetEnvironmentVariable("E2E_OPTIONS") ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries);
    static void Shot(string name)
    {
        if (Environment.GetEnvironmentVariable("E2E_SHOTS") is not { Length: > 0 } folder) return;
        try
        {
            var device = Engine.Instance.GraphicsDevice; var p = device.PresentationParameters; int w = p.BackBufferWidth, h = p.BackBufferHeight;
            var pixels = new Color[w * h]; device.GetBackBufferData(pixels);
            using var picture = new Microsoft.Xna.Framework.Graphics.Texture2D(device, w, h); picture.SetData(pixels);
            using var file = System.IO.File.Create(System.IO.Path.Combine(folder, name + ".png")); picture.SaveAsPng(file, w, h);
        }
        catch (Exception e) { Say("no picture: " + e.Message); }
    }
    static int seen, joined, inLevel, scoresSeen, rolled; static bool scoresShot;
    static int wish = 1, presses, idle, waited; internal static IModInterop? Interop;

    static bool Options(MainMenu menu)
    {
        if (wishes.Length < 2 || matchDone || SeatedFirst && !wasSeated) return false;
        if (menu.State == MainMenu.MenuState.Main && wish < wishes.Length)
        {
            if (!menu.CanAct || sceneTicks < 60) return true;
            typeof(MainMenu).GetProperty("FilterMod")!.SetValue(menu, Interop!.LoadedMods.First(m => m.Metadata.Name == wishes[0]).Metadata);
            menu.State = MainMenu.MenuState.Options; Once("options of " + wishes[0]); return true;
        }
        // Back leads through the list of mods.
        if (wish >= wishes.Length && menu.State != MainMenu.MenuState.Options && menu.BackState == MainMenu.MenuState.Main && !matchDone && !Enum.IsDefined(menu.State)) { Press(Pad.Button.Back, 60); return true; }
        if (menu.State != MainMenu.MenuState.Options) return false;
        var lines = menu.Layers.Values.SelectMany(l => l.Entities).OfType<OptionsButton>().OrderBy(b => b.TweenTo.Y).ToList();
        string Title(OptionsButton b) => Traverse.Create(b).Field<string>("title").Value;
        Once("options shown: " + string.Join(" | ", lines.Select(b => Title(b) + (string.IsNullOrEmpty(b.State) ? "" : " = " + b.State))));
        var at = lines.Find(b => b.Selected); if (at == null) { if (++idle > 600) Fail("no option is selected"); return true; }
        if (wish >= wishes.Length) { typeof(MainMenu).GetProperty("FilterMod")!.SetValue(menu, null); Press(Pad.Button.Back, 60); return true; }
        var (title, value) = (wishes[wish].Split('=')[0], wishes[wish].Split('=')[1]);
        // WAIT=N: N seconds without a touch, then the picture, if E2E_SHOTS names a folder.
        if (title == "WAIT") { if (++waited >= int.Parse(value) * 60) { waited = 0; Shot($"options-{wish}"); wish++; } return true; }
        // PRESS=TITLE: a line that is a button.
        bool press = title == "PRESS"; if (press) title = value;
        int here = lines.IndexOf(at), there = lines.FindIndex(b => Title(b) == title);
        if (there < 0) { Fail("no option " + title); return true; }
        if (here != there) { Press(here < there ? Pad.Button.Down : Pad.Button.Up, 20); return true; }
        if (press) { long was = lastPress; Press(Pad.Button.Confirm, 40); if (lastPress != was) { Once($"option {title} pressed"); wish++; presses = 0; } return true; }
        // VALUE~: starts with it.
        if (at.State == value || value.EndsWith('~') && at.State.StartsWith(value[..^1], StringComparison.Ordinal)) { Once($"option {title} is {value}"); wish++; presses = 0; return true; }
        long before = lastPress; Press(Pad.Button.Confirm, 20); if (lastPress != before && ++presses > 30) Fail($"option {title} never says {value}");
        return true;
    }

    /// <summary>E2E_SEATED_FIRST=1: the archer selection first, until seat 2 is taken, then back out of it to the options, and no match.</summary>
    static readonly bool SeatedFirst = Environment.GetEnvironmentVariable("E2E_SEATED_FIRST") == "1";
    static bool wasSeated, leaving;
    static string Seat2 { get { var a = ArcherData.Get(TFGame.Characters[1], TFGame.AltSelect[1]); return a.Name0 + " " + a.Name1; } }

    /// <summary>E2E_QUEST=1: the archer selection of Quest instead of VERSUS.</summary>
    static readonly bool Quest = Environment.GetEnvironmentVariable("E2E_QUEST") == "1";

    /// <summary>Main menu updates to wait before VERSUS: what comes from a server takes a moment.</summary>
    static readonly int Patience = int.TryParse(Environment.GetEnvironmentVariable("E2E_WAIT"), out int n) ? n : 0;
    static int patient; static string lastPage = "";

    /// <summary>E2E_LEAGUE=quit or next: BOT LEAGUE instead of VERSUS, and what is chosen at the end of its match.</summary>
    static readonly string League = Environment.GetEnvironmentVariable("E2E_LEAGUE") ?? "";
    static Session? leagueFirst, leagueGone; static int leagueSeen, leagueEnd, leagueGoing, leaguePage, leagueStep;

    /// <summary>What is pressed on the page of the league and on the sheet of a bot, each after its picture: the best bots, the roster, two sheets, back in the menu,
    /// then the match: the page's own, or with E2E_LEAGUE=next the one of a sheet.</summary>
    /// <summary>E2E_LEAGUE=sheet: the sheet of one of the best bots, E2E_DOWN rows under the first, then its fight.</summary>
    static readonly (Pad.Button Press, string On, string Shot)[] LeagueWalk = League == "sheet" ?
    [
        (Pad.Button.Right, "Challenge", "league-page"), .. Enumerable.Repeat((Pad.Button.Down, "Challenge", "league-top"), int.Parse(Environment.GetEnvironmentVariable("E2E_DOWN") ?? "0")),
        (Pad.Button.Confirm, "Challenge", "league-top-on"), (Pad.Button.Confirm, "BotSheet", "league-sheet-large"), (Pad.Button.Up, "BotSheet", "league-sheet-large-chosen"),
    ] :
    [
        (Pad.Button.Right, "Challenge", "league-page"), (Pad.Button.Confirm, "Challenge", "league-page-top"), (Pad.Button.Back, "BotSheet", "league-sheet-top"),
        (Pad.Button.Left, "Challenge", "league-page-again"), (Pad.Button.Down, "Challenge", "league-page-play"), (Pad.Button.Right, "Challenge", "league-page-roster"),
        (Pad.Button.Down, "Challenge", "league-page-roster-2"), (Pad.Button.Confirm, "Challenge", "league-page-roster-3"), (Pad.Button.Back, "BotSheet", "league-sheet-roster"),
        (Pad.Button.Back, "Challenge", "league-page-leaving"),
        .. League == "next" ? ((Pad.Button, string, string)[])[(Pad.Button.Right, "Challenge", "league-page-2"),
            // Down the two ladders, past the ten rows seen at once, then back to the roster.
            .. Enumerable.Repeat((Pad.Button.Down, "Challenge", "league-top"), 10), (Pad.Button.Right, "Challenge", "league-top-11"), .. Enumerable.Repeat((Pad.Button.Down, "Challenge", "league-humans"), 99),
            (Pad.Button.Left, "Challenge", "league-humans-100"), (Pad.Button.Left, "Challenge", "league-top-again"), (Pad.Button.Down, "Challenge", "league-page-play-2"), (Pad.Button.Confirm, "Challenge", "league-page-3"), (Pad.Button.Up, "BotSheet", "league-sheet-fight"), (Pad.Button.Confirm, "BotSheet", "league-sheet-other")]
            : [(Pad.Button.Confirm, "Challenge", "league-page-2")],
    ];

    /// <summary>E2E_LEAGUE=next: as a mod that knows the people's ratings does, through the public name League.HumanBoard: 120 people, best first, each on a device.</summary>
    static bool peopleGiven;
    static void GivePeople()
    {
        if (peopleGiven || League != "next") return;
        peopleGiven = true;
        IReadOnlyList<(string Name, int Rating, string Device)> people = Enumerable.Range(1, 120).Select(n => ($"ARCHER{n}", 2000 - 10 * n, (n % 3) switch { 0 => "keyboard", 1 => "controller", _ => "touch" })).ToList();
        var top = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "TF.HyperfoldBotLeague").GetType("TF.HyperfoldBotLeague.League")!.GetProperty("HumanBoard")!;
        top.SetValue(null, (Func<IReadOnlyList<(string Name, int Rating, string Device)>>)(() => people));
    }

    static void LeagueMenu(MainMenu menu)
    {
        GivePeople();
        if (menu.State != MainMenu.MenuState.Main || menu.Transitioning) return;
        string? shown = menu.Layers.Values.SelectMany(l => l.Entities).Select(e => e.GetType().Name).FirstOrDefault(n => n == "BotSheet") ?? menu.Layers.Values.SelectMany(l => l.Entities).Select(e => e.GetType().Name).FirstOrDefault(n => n == "Challenge");
        if (shown != null)
        {
            if (leagueStep >= LeagueWalk.Length) return;
            var (button, on, shot) = LeagueWalk[leagueStep];
            if (shown != on) { if (++leaguePage > 600) Fail($"league: {shown} is shown, not {on}, at step {leagueStep}"); return; }
            if (++leaguePage == 30) Shot(shot);
            if (leaguePage <= 40) return;
            Press(button, 40);
            if (lastPress == Tick) { Say($"league: {on}, {button}"); leagueStep++; leaguePage = 0; }
            return;
        }
        if (!menu.CanAct && !menu.Layers.Values.SelectMany(l => l.Entities).OfType<MainModeButton>().Any(b => b.Confirmed)) return;
        var at = menu.Layers.Values.SelectMany(l => l.Entities).OfType<MenuItem>().FirstOrDefault(i => i.Selected);
        if (at == null && menu.Layers.Values.SelectMany(l => l.Entities).OfType<MainModeButton>().FirstOrDefault(b => b.Confirmed) is { } going)
        {
            Once("league: confirmed, as the game's modes, by " + going.GetType().Name);
            if (++leagueGoing is 20 or 50) Shot($"league-going-{leagueGoing}");
        }
        if (at == null) return;
        if (at.GetType().Name == "BotLeagueButton") Once($"league: between {at.LeftItem?.GetType().Name} and {at.RightItem?.GetType().Name}, back by {at.LeftItem?.RightItem?.GetType().Name} and {at.RightItem?.LeftItem?.GetType().Name}");
        if (at.GetType().Name != "BotLeagueButton") { leagueSeen = 0; if (++idle == 30) Shot("league-before"); Press(Pad.Button.Right, 60); return; }
        if (++leagueSeen == 60) Shot("league-menu");
        if (leagueSeen > 90) Press(Pad.Button.Confirm, 60);
    }


    internal static void Menu(MainMenu menu)
    {
        string page = $"page {menu.State}, back to {menu.BackState}, can act {menu.CanAct}, moving {menu.Transitioning}";
        if (page != lastPage) { lastPage = page; Say(page); }
        if (leaving && menu.State == MainMenu.MenuState.Main) wasSeated = true;
        if (Answered(menu) || Options(menu)) return;
        if (wasSeated && wish >= wishes.Length && !matchDone && menu.State == MainMenu.MenuState.Main) { Say("seat 2 left with: " + Seat2); Say("other seats show: " + string.Join("/", TFGame.Characters.Where((_, i) => i != 1))); Say("seat 2 shows: " + TFGame.Characters[1]); matchDone = true; return; }
        if (!matchDone && menu.State == MainMenu.MenuState.Main && patient++ < Patience) return;
        if (matchDone && (League is "quit" or "leave") && !exiting && menu.State == MainMenu.MenuState.Main)
        {
            if (++leagueEnd < 150) return;
            var on = menu.Layers.Values.SelectMany(l => l.Entities).OfType<MenuItem>().FirstOrDefault(i => i.Selected);
            Shot("league-back");
            Say($"league: back, selected {on?.GetType().Name}, bots left {TFGame.PlayerInputs.Count(p => p != null && p.GetType().Name == "BotInput")}");
        }
        if (matchDone)
        {
            if (!exiting && menu.State == MainMenu.MenuState.Main) { exiting = true; doneAt = Tick; }
            return;
        }
        if (sceneTicks < 30 || menu.Transitioning) return;
        if (League != "" && menu.State == MainMenu.MenuState.Main) { LeagueMenu(menu); return; }
        switch (menu.State)
        {
            case MainMenu.MenuState.PressStart: Press(Pad.Button.Confirm, 60); break;
            case MainMenu.MenuState.Main:
                if (!menu.CanAct) break;
                if (Quest) { MainMenu.RollcallMode = MainMenu.RollcallModes.Quest; menu.State = MainMenu.MenuState.Rollcall; Once("selection of Quest"); break; }
                // VERSUS is selected first, but back from the options MODS is.
                var items = menu.Layers.Values.SelectMany(l => l.Entities).OfType<MenuItem>().ToList();
                if (items.Find(i => i.Selected) is { } other && other is not FightButton && items.Find(i => i is FightButton) is { } fight) { other.Selected = false; fight.Selected = true; break; }
                Press(Pad.Button.Confirm, 90); break;
            case MainMenu.MenuState.Rollcall:
                if (++rolled == 5) Say("after 5 updates of the selection, joined: " + string.Join("", TFGame.Players.Select(p => p ? "1" : "0")));
                if (leaving) { Press(Pad.Button.Back, 60); break; }
                if (!TFGame.Players[0])
                {
                    if (scrolls > 0) { offered.Add(ArcherData.Archers[TFGame.Characters[0]] is var a ? a.Name0 + " " + a.Name1 : ""); long was = lastPress; Press(Pad.Button.Right, 12); if (lastPress != was && --scrolls == 0) Say("archers offered: " + string.Join("/", offered)); break; }
                    Press(Pad.Button.Confirm, 60); break;
                }
                Once("seats joined: " + string.Join("", TFGame.Players.Select(p => p ? "1" : "0")));
                if (TFGame.Players[1] && ++joined is 1 or 10 or 45) Shot("seats");   // the last one stays: with every seat taken the game leaves at once
                if (SeatedFirst && TFGame.Players[1] && joined > 60) { Say("seat 2 seated as: " + Seat2); leaving = true; break; }
                if (TFGame.Players[1]) { if (joined > 60) { Press(Pad.Button.Start, 60); startPressed = true; } }   // a second to be seen
                else if (sceneTicks > 1800) Fail("seat 2 never joined");
                break;
            case MainMenu.MenuState.VersusOptions: if (menu.CanAct) Press(Pad.Button.Start, 60); break;
            default: if ((int)menu.State > 20) Press(Pad.Button.Confirm, 60); break;
        }
    }

    static void Fail(string why) { Say("FAIL " + why); matchDone = true; exiting = true; doneAt = Tick; }

    static readonly int[] aims = new int[4];
    /// <summary>What each bot did so far, as seen on screen: the places it went to, the arrows it shot.</summary>
    static readonly HashSet<(int, int)>[] places = [new(), new(), new(), new()]; static readonly int[] shots = new int[4], arrowsSeen = new int[4];
    static void Doings(Level level)
    {
        var arrows = level.Layers.Values.SelectMany(l => l.Entities).OfType<Arrow>().ToList();
        for (int i = 1; i < 4; i++)
        {
            if (level.GetPlayer(i) is not { Dead: false } p) continue;
            places[i].Add(((int)p.X / 10, (int)p.Y / 10));
            int count = arrows.Count(a => a.PlayerIndex == i); if (count > arrowsSeen[i]) shots[i] += count - arrowsSeen[i]; arrowsSeen[i] = count;
        }
    }

    /// <summary>What the game counts for each seat: a dodge followed by a jump within 16 frames of game time is a hyperdash, one that catches an arrow is a catch;
    /// cut: the archer died, or the round ended, before it was known.</summary>
    static readonly int[,] counts = new int[4, 5]; static readonly float[] dodgeAge = [-1, -1, -1, -1]; static readonly string[] dodgeFrom = ["", "", "", ""]; static readonly uint[] jumped = new uint[4], caught = new uint[4]; static readonly bool[] dodging = new bool[4];
    static void Moves(Level level, Session s)
    {
        for (int i = 1; i < 4; i++)
        {
            if (!TFGame.Players[i]) continue;
            var p = level.GetPlayer(i); var stats = s.MatchStats[i]; bool now = p is { Dead: false } && p.State == Player.PlayerStates.Dodging;
            if (dodgeAge[i] >= 0)
            {
                int kind = stats.ArrowsCaught > caught[i] ? 2 : stats.Jumps > jumped[i] ? 1 : p is not { Dead: false } ? 4 : (dodgeAge[i] += Engine.TimeMult) > 16 && !now || now && !dodging[i] ? 3 : 0;
                if (kind > 0) { counts[i, kind]++; dodgeAge[i] = -1; }
                if (kind == 3) Say($"plain dodge of seat {i + 1}: {dodgeFrom[i]}; over at {p!.X:0},{p.Y:0}, arrows {Near(level, p)}");
            }
            if (stats.Jumps > jumped[i] + (Bounces.Of[i] - bounced[i])) Say($"jump of seat {i + 1}: at {p?.X:0},{p?.Y:0}, state {p?.State}, tick {Tick}");
            bounced[i] = Bounces.Of[i];
            if (now && !dodging[i]) { counts[i, 0]++; dodgeAge[i] = 0; dodgeFrom[i] = $"round {s.RoundIndex} from {p!.X:0},{p.Y:0}, ground {p.OnGround}, speed {p.Speed.X:0.0},{p.Speed.Y:0.0}, arrows {Near(level, p)}"; }
            dodging[i] = now; jumped[i] = stats.Jumps; caught[i] = stats.ArrowsCaught;
        }
    }
    static readonly uint[] bounced = new uint[4];
    /// <summary>The flying arrows within 80 pixels: where they are from the archer, and their speed.</summary>
    static string Near(Level level, Player p) => string.Join(" ", level[GameTags.Arrow].OfType<Arrow>().Where(a => a.State < Arrow.ArrowStates.Stuck && Vector2.Distance(a.Position, p.Position) < 80f)
        .Select(a => $"({a.X - p.X:0},{a.Y - p.Y:0} at {a.Speed.X:0.0},{a.Speed.Y:0.0} of {a.PlayerIndex + 1} {a.State})").DefaultIfEmpty("none"));
    static string Hex(Color c) => $"{c.R:X2}{c.G:X2}{c.B:X2}";
    /// <summary>The colours of the arrow of aim, the most used first.</summary>
    static string AimerColours(Image aimer)
    {
        var r = aimer.ClipRect; var px = new Color[r.Width * r.Height];
        aimer.Texture.Texture2D.GetData(0, r, px, 0, px.Length);
        return string.Join('/', px.Where(c => c.A > 0).GroupBy(Hex).OrderByDescending(g => g.Count()).Select(g => g.Key));
    }

    /// <summary>E2E_TEAMS=1: Team Deathmatch, seat 1 alone against the others.</summary>
    static readonly bool TeamMatch = Environment.GetEnvironmentVariable("E2E_TEAMS") == "1";
    static bool questStarted, teamsStarted;
    internal static void Map(MapScene map)
    {
        if (TeamMatch)
        {
            if (teamsStarted || sceneTicks <= 90) return;
            teamsStarted = true; Say("starts a match in teams");
            var teams = new MatchSettings(GameData.VersusTowers[0].GetLevelSystem(), Modes.TeamDeathmatch, MatchSettings.MatchLengths.Quick);
            for (int i = 0; i < 4; i++) teams.Teams[i] = !TFGame.Players[i] ? Allegiance.Neutral : i == 0 ? Allegiance.Blue : Allegiance.Red;
            MainMenu.CurrentMatchSettings = teams;
            new Session(teams).StartGame();
            return;
        }
        if (Quest)
        {
            // The archers are those of the selection; the tower is the first one, without walking the map to it.
            if (questStarted || sceneTicks <= 90) return;
            questStarted = true; Say("starts the first Quest");
            MainMenu.CurrentMatchSettings = new MatchSettings(GameData.QuestLevels[0].GetLevelSystem(), Modes.Quest, MatchSettings.MatchLengths.Standard);
            new Session(MainMenu.CurrentMatchSettings).StartGame();
            return;
        }
        if (sceneTicks > 90 && !map.MatchStarting) Press(Pad.Button.Confirm, 60);
    }

    static string Mean(Subtexture t)
    {
        var px = new Color[t.Width * t.Height]; t.Texture.Texture2D.GetData(0, t.Rect, px, 0, px.Length);
        return $"{px.Average(p => p.R):0.0}/{px.Average(p => p.G):0.0}/{px.Average(p => p.B):0.0}";
    }

    internal static void Level(Level level)
    {
        if (Environment.GetEnvironmentVariable("E2E_CARRIED") == "1") Carrier.Take(1);
        var s = level.Session;
        if (League != "")
        {
            if (ReferenceEquals(s, leagueGone)) return;   // the tower just left
            leagueFirst ??= s;
            if (leagueNext || closing) return;
            if (League == "close" && level.Layers.Values.SelectMany(l => l.Entities).OfType<VersusMatchResults>().Any()) { closing = matchDone = exiting = true; doneAt = Tick; Say("league: closed on the end screen"); return; }
            if (!ReferenceEquals(s, leagueFirst) && level.GetPlayer(1) != null) { leagueNext = true; Say("league: next match"); matchDone = exiting = true; doneAt = Tick; return; }
        }
        // Who plays seat 2, as the game sees it once the match runs (any mod may have assigned it).
        var seat2 = TFGame.PlayerInputs.Length > 1 ? TFGame.PlayerInputs[1] : null;
        Once("seat 2 controller: " + (seat2 == null ? "none" : seat2.GetType().Name + " " + seat2.Name));
        var p2 = level.GetPlayer(1);
        if (p2 != null && !p2.Dead)
        {
            Once("seat 2 archer: " + p2.ArcherData.Name0 + " " + p2.ArcherData.Name1);
            if (++seen % 300 == 100 && seen < 1300) Shot($"level-{seen / 300}");
            p2Cells.Add(((int)p2.Position.X / 10, (int)p2.Position.Y / 10));
            int count = level.Layers.Values.SelectMany(l => l.Entities).OfType<Arrow>().Count(a => a.PlayerIndex == 1);
            if (lastP2ArrowCount >= 0 && count > lastP2ArrowCount) p2Arrows += count - lastP2ArrowCount;
            lastP2ArrowCount = count;
        }
        Moves(level, s);
        Doings(level);
        // A bot aiming: the arrow it shows, by its colours, and the first picture of each seat.
        for (int i = 1; i < 4; i++)
            if (level.GetPlayer(i) is { Dead: false } p && Traverse.Create(p).Field<Image>("aimer").Value is { Visible: true } aimer)
            {
                if (++aims[i] == 2) Shot("aims-" + (i + 1));
                if (aims[i] == 1) Say($"seat {i + 1} aims in {AimerColours(aimer)}, its archer in {Hex(p.ArcherData.ColorA)}/{Hex(p.ArcherData.ColorB)}");
            }
        for (int i = 2; i < 4; i++) if (level.GetPlayer(i) is { } p) Once($"seat {i + 1} archer: {p.ArcherData.Name0} {p.ArcherData.Name1}");
        if (inLevel is 5 or 25) Shot("names-" + inLevel);
        if (!scoresShot && level.Layers.Values.SelectMany(l => l.Entities).OfType<VersusRoundResults>().Any() && ++scoresSeen == 40) { scoresShot = true; Shot("scores"); }
        // The mean colour of each bot's portrait: two greys of one drawing differ by it.
        if (inLevel == 60) for (int i = 1; i < 4; i++) if (TFGame.Players[i]) Say($"seat {i + 1} portrait: {Mean(ArcherData.Archers[TFGame.Characters[i]].Portraits.NotJoined)}");
        if (inLevel == 60) Say("archers: " + string.Join('/', TFGame.Characters.Select((c, i) => TFGame.Players[i] ? c.ToString() : "-")));
        if (++inLevel == 1300)
        {
            for (int i = 1; i < 4; i++) if (TFGame.Players[i]) Say($"seat {i + 1} so far: places {places[i].Count}, arrows {shots[i]}");
            Say("the archers were seen");
        }
        // E2E_LEAGUE=leave: pause once a round has been won, and QUIT.
        if (League == "leave" && !matchDone && s.Scores.Any(x => x > 0) && !level.Layers.Values.SelectMany(l => l.Entities).OfType<PauseMenu>().Any()) Press(Pad.Button.Start, 60);
        int winner = s.GetWinner();
        // E2E_ROUNDS=N: enough after N rounds, whoever leads.
        bool enough = Rounds > 0 && s.RoundIndex >= Rounds && !matchDone;
        if (!movesSaid && (enough || winner >= 0 && level.Ending && !endChosen))
        {
            movesSaid = true;
            for (int i = 1; i < 4; i++) if (TFGame.Players[i]) Say($"moves of seat {i + 1}: jumps {s.MatchStats[i].Jumps - Bounces.Of[i]}, bounces {Bounces.Of[i]}, dodges {counts[i, 0]}, hyperdashes {counts[i, 1]}, catches {counts[i, 2]}, plain {counts[i, 3]}, cut {counts[i, 4]}");
        }
        if (enough) { Say("enough rounds"); matchDone = exiting = true; doneAt = Tick; return; }
        if (winner >= 0 && level.Ending && !endChosen)
            Once($"match over: winner seat {winner + 1}, scores {string.Join("/", s.Scores.Take(2))}, rounds {s.RoundIndex + 1}, seat 2 cells {p2Cells.Count}, seat 2 arrows {p2Arrows}");
        var pause = level.Layers.Values.SelectMany(l => l.Entities).OfType<PauseMenu>().FirstOrDefault();
        if (pause != null && !matchDone)
        {
            var t = Traverse.Create(pause);
            var type = t.Field<PauseMenu.MenuType>("menuType").Value;
            var names = t.Field<List<string>>("optionNames").Value;
            int index = t.Field<int>("optionIndex").Value;
            if (League == "leave" && type == PauseMenu.MenuType.VersusPause)
            {
                if (++leagueEnd == 1) Say("pause menu: " + string.Join(", ", names));
                if (leagueEnd == 30) Shot("league-pause");
                if (leagueEnd < 40) return;
                if (index < names.Count - 1) { Press(Pad.Button.Down, 20); return; }
                Press(Pad.Button.Confirm, 40); if (lastPress == Tick) { matchDone = true; leagueEnd = 0; Say("quit"); }
                return;
            }
            if (type == PauseMenu.MenuType.VersusMatchEnd)
            {
                if (League != "" && ++leagueEnd == 30) Shot("league-end");
                if (League != "" && leagueEnd < 40) return;
                if (League == "next") { Once("end menu: " + string.Join(", ", names)); if (index == 0) Press(Pad.Button.Confirm, 60); else Press(Pad.Button.Up, 20); return; }
                leagueEnd = 0;
                int quit = names.FindIndex(n => n.StartsWith("QUIT", StringComparison.Ordinal));
                if (quit < 0) quit = names.Count - 1;
                if (index < quit) Press(Pad.Button.Down, 20);
                else if (index > quit) Press(Pad.Button.Up, 20);
                else { Press(Pad.Button.Confirm, 40); if (lastPress == Tick) { endChosen = matchDone = true; Say("quit"); } }
            }
            else if (index == 0) Press(Pad.Button.Confirm, 40); else Press(Pad.Button.Up, 20);
            return;
        }
        if (level.Frozen || level.Ending || !(s.RoundLogic?.RoundStarted ?? true) || winner >= 0) Press(Pad.Button.Confirm, 90);
    }

    /// <summary>Walk toward player 2, jump, aim and shoot now and then.</summary>
    internal static (int, bool, bool, bool, Vector2) Play()
    {
        var level = Engine.Instance?.Scene as Level;
        if (level == null || level.Paused) return (0, false, false, false, Vector2.Zero);
        var me = level.GetPlayer(0);
        var other = level.GetPlayer(1);
        if (me == null || me.Dead) return (0, false, false, false, Vector2.Zero);
        Vector2 to = other != null && !other.Dead ? other.Position - me.Position : new Vector2(1, 0);
        int dir = to.X >= 0 ? 1 : -1;
        long c = Tick % 180;
        bool jump = c is >= 40 and < 52 || (c >= 120 && c < 130 && to.Y < -20);
        bool shoot = c is >= 70 and < 95;
        bool dodge = c is >= 150 and < 154;
        int moveX = c < 70 || c >= 100 ? dir : 0;
        var aim = to.LengthSquared() > 0 ? Vector2.Normalize(to) : new Vector2(dir, 0);
        return (moveX, jump, shoot, dodge, aim);
    }
}

/// <summary>The game counts a bounce on somebody's head as a jump, without any button: counted apart.</summary>
[HarmonyPatch(typeof(Player), nameof(Player.Bounce))]
static class Bounces
{
    internal static readonly uint[] Of = new uint[8];
    static void Postfix(Player __instance) => Of[__instance.PlayerIndex]++;
}

[HarmonyPatch(typeof(TFGame), "Update")]
static class GameUpdatePatch { static void Prefix() { try { Script.Update(); } catch (Exception e) { Script.Say("FAIL update: " + e.Message); } } }

[HarmonyPatch(typeof(PlayerInput), nameof(PlayerInput.AssignInputs))]
[HarmonyPriority(Priority.Last)]
static class AssignPatch { static void Postfix() { try { Script.Assign(); } catch (Exception e) { Script.Say("FAIL assign: " + e.Message); } } }

[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.Update))]
[HarmonyPriority(Priority.Last)]
static class MenuPatch { static void Postfix(MainMenu __instance) { try { Script.Menu(__instance); } catch (Exception e) { Script.Say("FAIL menu: " + e.Message); } } }

[HarmonyPatch(typeof(MapScene), nameof(MapScene.Update))]
static class MapPatch { static void Postfix(MapScene __instance) { try { Script.Map(__instance); } catch (Exception e) { Script.Say("FAIL map: " + e.Message); } } }

[HarmonyPatch(typeof(Level), nameof(Level.Update))]
static class LevelPatch { static void Postfix(Level __instance) { try { Script.Level(__instance); } catch (Exception e) { Script.Say("FAIL level: " + e.Message); } } }
