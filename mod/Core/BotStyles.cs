namespace TF.Bots.Core;

/// <summary>Oracle's play styles (BotRegistry lists them; Bot.Arena's tfbot-export writes each as a
/// .tfbot). Pure data, compiled in the mod and in Bot.Arena.</summary>
internal static class BotStyles
{
    /// <summary>A style the Co-op seat menus do not list, as its .tfbot says (Quest and Dark World play one bot anyway).</summary>
    internal static bool VersusOnly(string id) => id == "hyperfold.vanguard";

    /// <summary>User 13/12: bots with a play style the player can pick, each the search bot (Oracle) with
    /// other weights. User 22/12: one bot per style; the ids are those of the bots they replace (saved seats).</summary>
    internal static readonly (string Id, string Name, BotParams Params)[] All =
    {
        // WARDEN: careful: avoids danger, keeps away (Bot.Arena/archetypes/cautious.json, the league's preset)
        ("hyperfold.warden", "WARDEN", new BotParams { Death = -20000.0f, DeathFrame = 100.0f, WorstWeight = 0.9f, Cooldown = 100.0f, LineThreat = 300.0f, LineFar = 0.6f, KeepAway = 1.0f, KeepAwayCap = 320.0f }),
        // ZEALOT (BERSERK until 28/12; the id stays): attacks: comes close and looks for a line to shoot along
        ("hyperfold.berserker", "ZEALOT", new BotParams { Approach = 0.3f, LineChance = 60.0f }),
        // VANGUARD: ORACLE that never stops: round the level by wall hyperdashes and cancelled slides (user, 28/12)
        ("hyperfold.vanguard", "VANGUARD", new BotParams { Skate = 1.0f, Speed = 1.0f, HyperFar = 1.0f, Still = 10.0f, StratPull = 1.5f, StratTour = 0.5f, StratCentre = 0.0f, StratTop = 0.0f, StratAttack = 0.0f }),
        // SLEDGE: kills by jumping on heads only, never shoots
        ("hyperfold.hammer", "SLEDGE", new BotParams { NoShoot = 1.0f, Kill = 5000.0f, KillFrame = 20.0f, StompHeight = 3.0f, StompClamp = 100.0f, StompDx = 60.0f, Approach = 0.3f, KeepAway = 0.0f, PickupDist0 = 0.0f, PickupDist1 = 0.0f, LineThreat = 278.0f, Acrobat = 1.0f, CatchBonus = 100.0f }),
        // SWIRL: long hyperdashes, shoots across them, shoots down the arrows that come (user, 24/12)
        ("hyperfold.ricochet", "SWIRL", new BotParams { Death = -20000.0f, DeathFrame = 100.0f, WorstWeight = 0.9f, Cooldown = 100.0f, LineThreat = 300.0f, LineFar = 0.6f, KeepAway = 1.0f, KeepAwayCap = 320.0f, Acrobat = 1.0f, HyperFar = 1.0f, Across = 150.0f, Tink = 150.0f }),
    };
}
