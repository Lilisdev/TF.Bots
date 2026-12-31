using System;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>For other mods, by reflection: a match of BOT LEAGUE from another screen than its button (user, 31/12: "play in bot league" in NETPLAY).
/// This name and these signatures do not change.</summary>
public static class League
{
    /// <summary>The player's rating as it is shown: "0.0".</summary>
    public static string Rating => Ladder.Text(LeagueMod.Level.Rating);

    /// <summary>Starts a match from the main menu, whatever its page, as BOT LEAGUE does: the player is who holds CONFIRM, else the first controller.
    /// Leave the lobby or the search first. False: nothing changed (no controller, no rated bot on this device, or a match is starting).</summary>
    public static bool Play(MainMenu menu)
    {
        if (menu == null || Match.Active) return false;
        try { Bots.Bind(); return Match.Ready() && Match.Start(menu); }
        catch (Exception e) { LeagueMod.Say("the match does not start: " + e); return false; }
    }
}
