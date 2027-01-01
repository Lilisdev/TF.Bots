namespace TF.Bots.Core;

/// <summary>The play styles of Lili's Search (ORACLE's planner) (BotRegistry lists them; Bot.Arena's tfbot-export writes each as a
/// .tfbot). Pure data, compiled in the mod and in Bot.Arena.</summary>
internal static class BotStyles
{
    /// <summary>A style the Co-op seat menus do not list, as its .tfbot says (Quest and Dark World play one bot anyway).</summary>
    internal static bool VersusOnly(string id) => id == "hyperfold.vanguard";

    /// <summary>User 13/12: bots with a play style the player can pick, each Lili's Search (the planner of ORACLE) with
    /// other weights. User 22/12: one bot per style; the ids are those of the bots they replace (saved seats).</summary>
    internal static readonly (string Id, string Name, BotParams Params)[] All =
    {
        // WARDEN: careful: avoids danger, keeps away (Bot.Arena/archetypes/cautious.json, the league's preset)
        ("hyperfold.warden", "WARDEN", new BotParams { Death = -20000.0f, DeathFrame = 100.0f, WorstWeight = 0.9f, Cooldown = 100.0f, LineThreat = 300.0f, LineFar = 0.6f, KeepAway = 1.0f, KeepAwayCap = 320.0f }),
        // ZEALOT (BERSERK until 28/12; the id stays): all attack: goes at its enemy, shoots a lot, cares little for its life (user, 28/12: "much more aggressive")
        ("hyperfold.berserker", "ZEALOT", new BotParams { Approach = 0.8f, LineChance = 200.0f, LineThreat = 120.0f, KeepAway = 0.0f, Kill = 4000.0f, KillFrame = 60.0f, Death = -9000.0f, WorstWeight = 0.3f, WastedShot = 80.0f, StratPull = 2.0f, StratAttack = 1.0f, StratSurvive = 0.0f, StratCentre = 0.0f, StratTop = 0.0f, Still = 5.0f }),
        // DRIFT (VANGUARD until 28/12; the id stays): ORACLE that never stops: round the level by cancelled slides (user, 28/12); it never jumps (user, 30/12)
        ("hyperfold.vanguard", "DRIFT", new BotParams { NoJump = 1.0f, Skate = 1.0f, Speed = 1.0f, HyperFar = 1.0f, Still = 10.0f, StratPull = 1.5f, StratTour = 0.5f, StratCentre = 0.0f, StratTop = 0.0f, StratAttack = 0.0f }),
        // RUMBLE (SLEDGE until 28/12; the id stays): kills by jumping on heads only, never shoots
        ("hyperfold.hammer", "RUMBLE", new BotParams { NoShoot = 1.0f, Kill = 5000.0f, KillFrame = 20.0f, StompHeight = 3.0f, StompClamp = 100.0f, StompDx = 60.0f, Approach = 0.3f, KeepAway = 0.0f, PickupDist0 = 0.0f, PickupDist1 = 0.0f, LineThreat = 278.0f, Acrobat = 1.0f, CatchBonus = 100.0f }),
        // SWIRL: long hyperdashes, shoots across them, shoots down the arrows that come (user, 24/12); no dodge without a hyperdash, but to catch an arrow (user, 30/12)
        ("hyperfold.ricochet", "SWIRL", new BotParams { Death = -20000.0f, DeathFrame = 100.0f, WorstWeight = 0.9f, Cooldown = 100.0f, LineThreat = 300.0f, LineFar = 0.6f, KeepAway = 1.0f, KeepAwayCap = 320.0f, Acrobat = 1.0f, HyperFar = 1.0f, Across = 150.0f, Tink = 150.0f, NoPlainDodge = 1.0f }),
    };
}
