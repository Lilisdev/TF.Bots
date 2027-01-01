using BotRating;
using System;
using System.Collections.Generic;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>For other mods, by reflection: a match of BOT LEAGUE from another screen than its button (user, 31/12: "play in bot league" in NETPLAY).
/// This name and these signatures do not change.</summary>
public static class League
{
    /// <summary>The player's rating as it is shown: "0.0".</summary>
    public static string Rating => Ladder.Text(LeagueMod.Level.Skill.Rating);

    /// <summary>Placement matches still to play before the rating is shown (0 once placed).</summary>
    public static int PlacementsLeft => LeagueMod.Level.PlacementsLeft;

    /// <summary>The player's win streak now.</summary>
    public static int Streak => LeagueMod.Level.Streak;

    /// <summary>Set by a mod that knows the people's ratings (an online board): from a rating, its rank among people, as "12 OF 340"; null when unknown.
    /// Without it the page says the rank among people is not known on this device.</summary>
    public static Func<double, string?>? HumanRank { get; set; }

    /// <summary>Set by a mod that knows the people's ratings: the best people (the first hundred are shown), best first, their rating as in ranks.json (1260 is shown "12.6").
    /// Without it the page shows the player alone.</summary>
    public static Func<IReadOnlyList<(string Name, int Rating)>>? HumanTop { get; set; }

    /// <summary>"touch", "keyboard" or "controller": what the player used last. The touch pad has a rating of its own, keyboard and controller one together
    /// (user, 1/1). <see cref="Rating"/>, <see cref="PlacementsLeft"/> and <see cref="Streak"/> are those of this device.</summary>
    public static string DeviceKind => Device.Kind;

    /// <summary>The player's two ratings: on the touch pad, or on keyboard and controller. As in ranks.json (1260 is shown "12.6").</summary>
    public static (double Rating, int Matches, int Streak) On(bool touch) { var p = LeagueMod.On(touch); return (p.Skill.Rating, p.Matches, p.Streak); }

    /// <summary>As <see cref="HumanTop"/>, and read before it: a line for each rating, a person's touch pad and the rest being two; the device used last with it
    /// ("touch", "keyboard", "controller"), shown by a small picture.</summary>
    public static Func<IReadOnlyList<(string Name, int Rating, string Device)>>? HumanBoard { get; set; }

    /// <summary>As <see cref="HumanRank"/>, and asked before it: from a rating and whether it is the touch pad's, its rank.</summary>
    public static Func<double, bool, string?>? HumanRankOn { get; set; }

    /// <summary>As BOT LEAGUE does, from the main menu: the page of the league, whose CONFIRM starts the match and BACK comes back to the menu.
    /// The player is who holds CONFIRM, else the first controller. Leave the lobby or the search first.
    /// False: nothing changed (no controller, no rated bot on this device, or a match is starting).</summary>
    public static bool Play(MainMenu menu)
    {
        if (menu == null || Match.Active || Challenge.Shown) return false;
        try { Bots.Bind(); return Match.Ready() && Challenge.Open(menu, null); }
        catch (Exception e) { LeagueMod.Say("the match does not start: " + e); return false; }
    }
}
