namespace TF.Bots.Core;

/// <summary>Oracle's play styles (BotRegistry lists them; Bot.Arena's tfbot-export writes each as a
/// .tfbot). Pure data, compiled in the mod and in Bot.Arena.</summary>
internal static class BotStyles
{
    /// <summary>User 13/12: bots with a play style the player can pick, each the search bot (Oracle) with
    /// other weights. User 22/12: one bot per style; the ids are those of the bots they replace (saved seats).</summary>
    internal static readonly (string Id, string Name, BotParams Params)[] All =
    {
        // WARDEN: careful: avoids danger, keeps away (Bot.Arena/archetypes/cautious.json, the league's preset)
        ("hyperfold.warden", "WARDEN", new BotParams { Death = -20000.0f, DeathFrame = 100.0f, WorstWeight = 0.9f, Cooldown = 100.0f, LineThreat = 300.0f, LineFar = 0.6f, KeepAway = 1.0f, KeepAwayCap = 320.0f }),
        // BERSERK: attacks: comes close and looks for a line to shoot along
        ("hyperfold.berserker", "BERSERK", new BotParams { Approach = 0.3f, LineChance = 60.0f }),
        // SLEDGE: kills by jumping on heads only, never shoots
        ("hyperfold.hammer", "SLEDGE", new BotParams { NoShoot = 1.0f, Kill = 5000.0f, KillFrame = 20.0f, StompHeight = 3.0f, StompClamp = 100.0f, StompDx = 60.0f, Approach = 0.3f, KeepAway = 0.0f, PickupDist0 = 0.0f, PickupDist1 = 0.0f, LineThreat = 278.0f, Acrobat = 1.0f, CatchBonus = 100.0f }),
        // SWIRL: never stands, hyperdashes in and out, catches arrows, never shoots; loves falling through the bottom
        ("hyperfold.ricochet", "SWIRL", new BotParams { NoShoot = 1.0f, Acrobat = 1.0f, HyperOnly = 1.0f, Hyper = 800.0f, Still = 20.0f, Speed = 1.0f, WrapDown = 1200.0f, Taunt = 0.7f, TauntNear = 60.0f, TauntFar = 150.0f, CatchBonus = 200.0f, Cooldown = 0.0f, KeepAway = 0.0f, PickupDist0 = 0.0f, PickupDist1 = 0.0f, LineThreat = 300.0f, Margin = 60.0f, Kill = 2500.0f, Death = -20000.0f, DeathFrame = 100.0f, WorstWeight = 0.9f }),
    };
}
