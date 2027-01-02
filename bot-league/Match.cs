using BotRating;
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>One match of the bot league, as Quick Play's (user, 31/12: "1 random tower bo5 rounds last man standing"): Last Man Standing, one against one,
/// with the tournament rules, on one tower drawn at random, to the first to five rounds: best of nine (user, 1/1: « the bot league is best of 9 »;
/// the game's Standard length, 5 rounds for two players, Quick's was 3).</summary>
static class Match
{
    /// <summary>The match being played, or null.</summary>
    static Session? session;
    static Ladder.Rung foe = null!;
    static string foeName = "";
    static int seat, botSeat;
    /// <summary>What the bot's seat held before, given back at the end.</summary>
    static (PlayerInput? Input, int Archer, ArcherData.ArcherTypes Type) before;
    /// <summary>The bots met last, the newest at the end: the next one is another.</summary>
    static readonly List<string> met = new();
    /// <summary>The bot of the next match, drawn once: it is named at the end of a match, and leaving the page does not draw another.</summary>
    static Ladder.Rung? upcoming { get => drawn[Device.Touch ? 1 : 0]; set => drawn[Device.Touch ? 1 : 0] = value; }
    /// <summary>One for each rating: on keyboard or controller, on the touch pad.</summary>
    static readonly Ladder.Rung?[] drawn = new Ladder.Rung?[2];
    /// <summary>Against this bot a win does not lengthen the streak.</summary>
    static bool easy;
    /// <summary>This match has changed the rating already.</summary>
    static bool counted;
    static int tower = -1;
    /// <summary>The level before and after the match just finished.</summary>
    static (double Before, double After)? result;
    static readonly Random random = new();

    internal static bool Active => session != null;
    internal static bool Is(Session? s) => s != null && ReferenceEquals(s, session);
    /// <summary>A match has just been left: BOT LEAGUE is selected in the main menu.</summary>
    internal static bool Left;

    static int asked = -1;
    /// <summary>The bot the page shows: the one the match is then played against.</summary>
    internal static Ladder.Rung? Chosen { get; private set; }
    /// <summary>Another bot than the page's next match, from its sheet.</summary>
    internal static void Choose(Ladder.Rung rung) => Chosen = rung;
    /// <summary>Much weaker than the player, and not the league's choice: no win streak from it.</summary>
    internal static bool Easy(Ladder.Rung rung) => rung != upcoming && rung.Rating < LeagueMod.Level.Target - Ladder.Easy;
    static bool Person(PlayerInput? p) => p != null && !Bots.IsBot(p);

    /// <summary>At the press: keeps who pressed, and whether there is somebody to play and a bot to meet.</summary>
    internal static bool Ready()
    {
        var inputs = TFGame.PlayerInputs;
        asked = Array.FindIndex(inputs, p => Person(p) && p!.MenuConfirm);
        if (asked < 0) asked = Array.FindIndex(inputs, Person);
        if (asked >= 0) Device.Hold(inputs[asked]);
        return asked >= 0 && Redraw() != null;
    }

    /// <summary>The next match at the rating of the device used last.</summary>
    internal static Ladder.Rung? Redraw() => Chosen = Upcoming();

    /// <summary>On the page: who presses PLAY plays, on that device.</summary>
    internal static void Ask()
    {
        int now = Array.FindIndex(TFGame.PlayerInputs, p => Person(p) && p!.MenuConfirm);
        if (now >= 0) asked = now;
    }

    internal static bool Start(MainMenu menu)
    {
        var inputs = TFGame.PlayerInputs;
        // Its controller may have gone since.
        int who = asked >= 0 && asked < inputs.Length && Person(inputs[asked]) ? asked : Array.FindIndex(inputs, Person);
        if (who < 0 || (Chosen ?? Upcoming()) is not { } rung) return false;
        seat = who;
        Device.Hold(inputs[seat]); LeagueMod.Separate();
        // A free seat, else the last one whose controller does not play: it comes back afterwards.
        botSeat = Array.FindIndex(inputs, p => !Person(p));
        if (botSeat < 0) botSeat = seat == 3 ? 2 : 3;
        before = (inputs[botSeat], TFGame.Characters[botSeat], TFGame.AltSelect[botSeat]);
        // The settings first: if they fail, nobody has been seated yet (critique 1/1).
        var settings = Settings();
        Seat(rung);
        MainMenu.RollcallMode = MainMenu.RollcallModes.Versus;
        MainMenu.CurrentMatchSettings = settings;
        try { session = new Session(settings); }
        catch { TFGame.PlayerInputs[botSeat] = before.Input; (TFGame.Characters[botSeat], TFGame.AltSelect[botSeat]) = (before.Archer, before.Type); throw; }
        menu.CanAct = false;
        menu.FadeAction = () => session?.StartGame();
        menu.State = MainMenu.MenuState.Fade;
        return true;
    }

    /// <summary>The bot of the next match. Drawn again only when it is gone from this device, or after a match.</summary>
    static Ladder.Rung? Upcoming()
    {
        var here = Bots.Names().Keys.ToHashSet(); var installed = Ladder.Installed(LeagueMod.Ranks, Bots.Versions());
        if (upcoming != null && here.Contains(upcoming.Id) && installed.Contains(upcoming)) return upcoming;
        upcoming = Ladder.Draw(LeagueMod.Level.Target, installed, here, met, random);
        if (upcoming == null) LeagueMod.Say("no rated bot on this device");
        return upcoming;
    }

    /// <summary>The line of the end menu that starts the next match: who it is against.</summary>
    internal static string NextLine => Upcoming() is { } rung ? $"NEXT: {Panels.Printable(Bots.Names()[rung.Id])} {Ladder.Text(rung.Rating)}" : "NEXT BOT";

    static void Seat(Ladder.Rung rung)
    {
        foe = rung; foeName = Bots.Names()[rung.Id]; easy = Easy(rung); result = null; counted = false; upcoming = null;
        met.Remove(rung.Id); met.Add(rung.Id); if (met.Count > 3) met.RemoveAt(0);
        for (int i = 0; i < TFGame.Players.Length; i++) TFGame.Players[i] = i == seat || i == botSeat;
        int own = TFGame.Characters[seat];
        if (own < 0 || own >= ArcherData.Archers.Length || !SaveData.Instance.Unlocks.GetArcherUnlocked(own) || Bots.IsLook(own))
            (TFGame.Characters[seat], TFGame.AltSelect[seat]) = (own = 0, ArcherData.ArcherTypes.Normal);
        TFGame.PlayerInputs[botSeat] = Bots.Create(rung.Id, rung.ReactionMs, rung.Nodes);
        TFGame.Characters[botSeat] = Bots.Look(rung.Id, own) ?? (own == 0 ? 1 : 0);
        TFGame.AltSelect[botSeat] = ArcherData.ArcherTypes.Normal;
        LeagueMod.Say($"player {seat + 1}, rating {Ladder.Text(LeagueMod.Level.Skill.Rating)}, against {foeName} at {rung.ReactionMs} ms{(rung.Nodes is int n ? $" and {n} nodes a second" : "")}, rating {Ladder.Text(rung.Rating)}, on seat {botSeat + 1}");
    }

    static MatchSettings Settings()
    {
        var open = Enumerable.Range(0, Math.Min(GameData.VersusTowers.Count, 16)).Where(i => SaveData.Instance.Unlocks.GetTowerUnlocked(i) && (i < 12 || GameData.DarkWorldDLC)).ToList();
        if (open.Count > 1) open.Remove(tower);
        tower = open[random.Next(open.Count)];
        // Its own settings: the player's for VERSUS stay as they were.
        // Quick: to three rounds for two archers, half of the usual five rounded up.
        var settings = new MatchSettings(GameData.VersusTowers[tower].GetLevelSystem(), Modes.LastManStanding, MatchSettings.MatchLengths.Standard) { RandomVersusTower = true, RandomLevelSeed = random.Next(1000000000) };
        settings.Variants.TournamentRules();
        return settings;
    }

    /// <summary>The match has a winner: the rating changes, before the game writes its save.</summary>
    internal static void Ended()
    {
        if (counted || session is not { } s || s.GetWinner() is not (>= 0 and var winner)) return;
        Count(winner == s.GetScoreIndex(seat));
        // Written at once: the game's own save waits for the screens of the end, and somebody who closed the game on them kept the former rating.
        s.CurrentLevel.Add(new Saver());
    }

    /// <summary>A round was finished: leaving now is a defeat (critique 1/1: a lost match left with QUIT cost nothing).</summary>
    internal static bool LeavingLoses => !counted && session is { } s && s.Scores.Any(x => x != 0);

    static void Count(bool won)
    {
        var s = session!; counted = true;
        // Begun on the touch pad, ended on another device: not a match of the touch pad.
        if (Device.Touch) Device.Hold(TFGame.PlayerInputs[seat]);
        LeagueMod.Say($"rounds {s.Scores[s.GetScoreIndex(seat)]} - {s.Scores[s.GetScoreIndex(botSeat)]} against {foeName}, first to {s.MatchSettings.GoalScore}");
        var level = LeagueMod.Level; double was = level.Skill.Rating;
        float late = Bots.LateShare(TFGame.PlayerInputs[botSeat]); double counts = Ladder.Counted(foe.Rating, late);
        LeagueMod.Say(FormattableString.Invariant($"{foeName} late in {100 * late:0.0} % of its frames, counts as {Ladder.Text(counts)}"));
        level.Played(foe.Id, counts, won, easy);
        result = (was, level.Skill.Rating);
        LeagueMod.Say($"{(won ? "won" : "lost")} against {foeName}: rating {Ladder.Text(was)} to {Ladder.Text(level.Skill.Rating)}, {level.Wins} won of {level.Matches}, streak {level.Streak}" + (level.Matches <= Ladder.Placements ? $", placement {level.Matches} of {Ladder.Placements}" : ""));
    }

    internal static string? ResultLine => result is { } r && LeagueMod.Level.Matches < Ladder.Placements ? $"PLACEMENT {LeagueMod.Level.Matches} OF {Ladder.Placements} DONE  WIN STREAK {LeagueMod.Level.Streak}"
        : result is { } p && LeagueMod.Level.Matches == Ladder.Placements ? $"PLACED: YOUR RATING {Ladder.Text(p.After)}  WIN STREAK {LeagueMod.Level.Streak}"
        : result is { } r2 ? $"YOUR RATING {Ladder.Text(r2.After)} ({Ladder.Change(r2.Before, r2.After)})  WIN STREAK {LeagueMod.Level.Streak}" : null;

    static void Play()
    {
        var played = session!.MatchSettings.LevelSystem;
        MainMenu.CurrentMatchSettings = Settings();
        session = new Session(MainMenu.CurrentMatchSettings);
        session.StartGame();
        played.Dispose();
    }

    /// <summary>Another match at once, against the bot of the new level.</summary>
    internal static void Next()
    {
        if (Upcoming() is not { } rung) { Quit(); return; }
        Sounds.ui_click.Play();
        Seat(rung);
        Play();
    }

    internal static void Quit()
    {
        Sounds.ui_clickBack.Play();
        if (LeavingLoses) { LeagueMod.Say("left before the end: a defeat"); Count(false); }
        var played = session?.MatchSettings.LevelSystem;
        Finish();
        Engine.Instance.Scene = new MainMenu(MainMenu.MenuState.Main) { SaveOnTransition = true };
        played?.Dispose();
    }

    /// <summary>The bot leaves its seat. Also when the main menu comes back in a way not seen here.</summary>
    internal static void Finish()
    {
        if (session == null) return;
        session = null; result = null; Left = true;
        if (Bots.IsBot(TFGame.PlayerInputs[botSeat])) TFGame.PlayerInputs[botSeat] = before.Input;
        (TFGame.Characters[botSeat], TFGame.AltSelect[botSeat]) = (before.Archer, before.Type);
        for (int i = 0; i < TFGame.Players.Length; i++) TFGame.Players[i] = false;
    }
}

/// <summary>Only the end of the match makes this screen.</summary>
[HarmonyPatch(typeof(VersusMatchResults), MethodType.Constructor, [typeof(Session), typeof(VersusRoundResults)])]
static class MatchResult
{
    static void Postfix(Session session) { if (Match.Is(session)) Match.Ended(); }
}

/// <summary>At the match's end: the next bot by its name, or QUIT. In the pause menu QUIT leads to the main menu, not to the settings of VERSUS.</summary>
[HarmonyPatch(typeof(PauseMenu), MethodType.Constructor, [typeof(Level), typeof(Vector2), typeof(PauseMenu.MenuType), typeof(int)])]
static class MatchMenu
{
    static void Postfix(PauseMenu __instance, Level level, PauseMenu.MenuType menuType)
    {
        if (!Match.Is(level.Session)) return;
        var menu = Traverse.Create(__instance);
        var names = menu.Field<List<string>>("optionNames").Value; var picked = menu.Field<List<string>>("selectedOptionNames").Value; var actions = menu.Field<List<Action>>("optionActions").Value;
        if (menuType == PauseMenu.MenuType.VersusPause) { actions[^1] = Match.Quit; if (Match.LeavingLoses) { names[^1] = "QUIT: A LOSS"; picked[^1] = "> QUIT: A LOSS"; } return; }
        if (menuType != PauseMenu.MenuType.VersusMatchEnd) return;
        names.Clear(); picked.Clear(); actions.Clear();
        foreach (var (name, action) in new (string, Action)[] { (Match.NextLine, Match.Next), ("QUIT", Match.Quit) }) { names.Add(name); picked.Add("> " + name); actions.Add(action); }
        menu.Field("optionIndex").SetValue(0);
        if (menu.Field<MenuPanel>("panel").Value is { } panel)
        {
            __instance.Remove(panel);
            var smaller = new MenuPanel(140, names.Count * 10 + 30);
            menu.Field("panel").SetValue(smaller); __instance.Add(smaller);
        }
    }
}

/// <summary>The player's level over the end menu.</summary>
[HarmonyPatch(typeof(PauseMenu), nameof(PauseMenu.Render))]
static class MatchLevel
{
    static void Postfix(PauseMenu __instance)
    {
        if (Match.Active && __instance.Scene is Level level && Match.Is(level.Session) && Match.ResultLine is { } line)
            Draw.OutlineTextCentered(TFGame.Font, line, new Vector2(160f, 7f), Color.White, Color.Black);
    }
}
