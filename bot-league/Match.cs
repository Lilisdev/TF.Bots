using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>One match of the bot league, as Quick Play's (user, 30/12: "games must be tower bo2 round bo5", read as): Last Man Standing, one against one,
/// with the tournament rules, each tower drawn at random to the first to five rounds, the match to the first to two towers.</summary>
static class Match
{
    /// <summary>The match being played, or null.</summary>
    static Session? session;
    static Ladder.Rung foe = null!;
    static string foeName = "";
    static int seat, botSeat;
    /// <summary>What the bot's seat held before, given back at the end.</summary>
    static (PlayerInput? Input, int Archer, ArcherData.ArcherTypes Type) before;
    static string? last;
    const int Towers = 2;
    /// <summary>Towers won in this match, by the player and by the bot; and whether the one being played is counted.</summary>
    static int mine, its; static bool counted;
    static int tower = -1;
    /// <summary>The level before and after the match just finished.</summary>
    static (double Before, double After)? result;
    static readonly Random random = new();

    internal static bool Active => session != null;
    internal static bool Is(Session? s) => s != null && ReferenceEquals(s, session);
    /// <summary>A match has just been left: BOT LEAGUE is selected in the main menu.</summary>
    internal static bool Left;

    static int asked = -1;
    static bool Person(PlayerInput? p) => p != null && !Bots.IsBot(p);

    /// <summary>At the press: keeps who pressed, and whether there is somebody to play and a bot to meet.</summary>
    internal static bool Ready()
    {
        var inputs = TFGame.PlayerInputs;
        asked = Array.FindIndex(inputs, p => Person(p) && p!.MenuConfirm);
        if (asked < 0) asked = Array.FindIndex(inputs, Person);
        return asked >= 0 && Pick() != null;
    }

    internal static bool Start(MainMenu menu)
    {
        var inputs = TFGame.PlayerInputs;
        // Its controller may have gone since.
        int who = asked >= 0 && asked < inputs.Length && Person(inputs[asked]) ? asked : Array.FindIndex(inputs, Person);
        if (who < 0 || Pick() is not { } rung) return false;
        seat = who;
        // A free seat, else the last one whose controller does not play: it comes back afterwards.
        botSeat = Array.FindIndex(inputs, p => !Person(p));
        if (botSeat < 0) botSeat = seat == 3 ? 2 : 3;
        before = (inputs[botSeat], TFGame.Characters[botSeat], TFGame.AltSelect[botSeat]);
        Seat(rung);
        MainMenu.RollcallMode = MainMenu.RollcallModes.Versus;
        var settings = Settings();
        MainMenu.CurrentMatchSettings = settings;
        session = new Session(settings);
        menu.CanAct = false;
        menu.FadeAction = () => session?.StartGame();
        menu.State = MainMenu.MenuState.Fade;
        return true;
    }

    static Ladder.Rung? Pick()
    {
        var names = Bots.Names();
        var rung = Ladder.Pick(LeagueMod.Level.Rating, LeagueMod.Ranks, names.Keys.ToHashSet(), last);
        if (rung == null) LeagueMod.Say("no rated bot on this device");
        else foeName = names[rung.Id];
        return rung;
    }

    static void Seat(Ladder.Rung rung)
    {
        foe = rung; last = rung.Id; result = null; mine = its = 0; counted = false;
        for (int i = 0; i < TFGame.Players.Length; i++) TFGame.Players[i] = i == seat || i == botSeat;
        int own = TFGame.Characters[seat];
        if (own < 0 || own >= ArcherData.Archers.Length || !SaveData.Instance.Unlocks.GetArcherUnlocked(own) || Bots.IsLook(own))
            (TFGame.Characters[seat], TFGame.AltSelect[seat]) = (own = 0, ArcherData.ArcherTypes.Normal);
        TFGame.PlayerInputs[botSeat] = Bots.Create(rung.Id, rung.ReactionMs);
        TFGame.Characters[botSeat] = Bots.Look(rung.Id, own) ?? (own == 0 ? 1 : 0);
        TFGame.AltSelect[botSeat] = ArcherData.ArcherTypes.Normal;
        LeagueMod.Say($"player {seat + 1}, rating {Ladder.Text(LeagueMod.Level.Rating)}, against {foeName} at {rung.ReactionMs} ms, rating {Ladder.Text(rung.Rating)}, on seat {botSeat + 1}");
    }

    static MatchSettings Settings()
    {
        var open = Enumerable.Range(0, Math.Min(GameData.VersusTowers.Count, 16)).Where(i => SaveData.Instance.Unlocks.GetTowerUnlocked(i) && (i < 12 || GameData.DarkWorldDLC)).ToList();
        if (open.Count > 1) open.Remove(tower);
        tower = open[random.Next(open.Count)];
        // Its own settings: the player's for VERSUS stay as they were.
        var settings = new MatchSettings(GameData.VersusTowers[tower].GetLevelSystem(), Modes.LastManStanding, MatchSettings.MatchLengths.Standard) { RandomVersusTower = true, RandomLevelSeed = random.Next(1000000000) };
        settings.Variants.TournamentRules();
        return settings;
    }

    /// <summary>A tower has a winner. When it is the match's too the rating changes, before the game writes its save.</summary>
    internal static void Ended()
    {
        if (counted || session is not { } s || s.GetWinner() is not (>= 0 and var winner)) return;
        counted = true;
        if (winner == s.GetScoreIndex(seat)) mine++; else its++;
        LeagueMod.Say($"towers {mine} - {its} against {foeName}");
        if (mine < Towers && its < Towers) return;
        var level = LeagueMod.Level; bool won = mine > its; double was = level.Rating;
        float late = Bots.LateShare(TFGame.PlayerInputs[botSeat]); double counts = Ladder.Counted(foe.Rating, late);
        LeagueMod.Say(FormattableString.Invariant($"{foeName} late in {100 * late:0.0} % of its frames, counts as {Ladder.Text(counts)}"));
        level.Skill = Ladder.After(level.Skill, counts, won);
        level.Matches++; if (won) level.Wins++;
        result = (was, level.Rating);
        LeagueMod.Say($"{(won ? "won" : "lost")} against {foeName}: rating {Ladder.Text(was)} to {Ladder.Text(level.Rating)}, {level.Wins} won of {level.Matches}");
    }

    internal static string? ResultLine => result is { } r ? $"YOUR RATING {Ladder.Text(r.After)} ({Ladder.Change(r.Before, r.After)})" : counted ? $"TOWERS {mine} - {its}" : null;
    internal static bool Goes => counted && result == null;

    /// <summary>The same bot, on another tower.</summary>
    internal static void NextTower()
    {
        Sounds.ui_click.Play();
        counted = false; Play();
    }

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
        if (Pick() is not { } rung) { Quit(); return; }
        Sounds.ui_click.Play();
        Seat(rung);
        Play();
    }

    internal static void Quit()
    {
        Sounds.ui_clickBack.Play();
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

/// <summary>At a tower's end: NEXT TOWER, or NEXT BOT once the match is won, or QUIT. In the pause menu QUIT leads to the main menu, not to the settings of VERSUS.</summary>
[HarmonyPatch(typeof(PauseMenu), MethodType.Constructor, [typeof(Level), typeof(Vector2), typeof(PauseMenu.MenuType), typeof(int)])]
static class MatchMenu
{
    static void Postfix(PauseMenu __instance, Level level, PauseMenu.MenuType menuType)
    {
        if (!Match.Is(level.Session)) return;
        var menu = Traverse.Create(__instance);
        var names = menu.Field<List<string>>("optionNames").Value; var picked = menu.Field<List<string>>("selectedOptionNames").Value; var actions = menu.Field<List<Action>>("optionActions").Value;
        if (menuType == PauseMenu.MenuType.VersusPause) { actions[^1] = Match.Quit; return; }
        if (menuType != PauseMenu.MenuType.VersusMatchEnd) return;
        names.Clear(); picked.Clear(); actions.Clear();
        foreach (var (name, action) in new (string, Action)[] { Match.Goes ? ("NEXT TOWER", Match.NextTower) : ("NEXT BOT", Match.Next), ("QUIT", Match.Quit) }) { names.Add(name); picked.Add("> " + name); actions.Add(action); }
        menu.Field("optionIndex").SetValue(0);
        if (menu.Field<MenuPanel>("panel").Value is { } panel)
        {
            __instance.Remove(panel);
            var smaller = new MenuPanel(120, names.Count * 10 + 30);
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
