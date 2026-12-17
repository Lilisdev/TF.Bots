namespace TF.Bots.Core;

/// <summary>Oracle's play styles (BotRegistry lists them; Bot.Arena's tfbot-export writes each as a
/// .tfbot). Pure data, compiled in the mod and in Bot.Arena.</summary>
internal static class BotStyles
{
    /// <summary>User 13/12: bots with a play style the player can pick, each the search bot (Oracle) with
    /// other weights: the league's presets (Bot.Arena/archetypes/*.json; their ratings on the leaderboard).</summary>
    internal static readonly (string Id, string Name, BotParams Params)[] All =
    {
        // WARDEN: careful: avoids danger, keeps away (Bot.Arena/archetypes/cautious.json, the league's preset)
        ("hyperfold.warden", "WARDEN", new BotParams { Death = -20000.0f, DeathFrame = 100.0f, WorstWeight = 0.9f, Cooldown = 100.0f, LineThreat = 300.0f, LineFar = 0.6f, KeepAway = 1.0f, KeepAwayCap = 320.0f }),
        // BERSERKER: attacks: kills are worth more (Bot.Arena/archetypes/aggressive.json, the league's preset)
        ("hyperfold.berserker", "BERSERKER", new BotParams { Death = -9000.0f, Kill = 5000.0f, KillFrame = 60.0f, WastedShot = 60.0f, LineThreat = 120.0f, LineChance = 150.0f, Approach = 0.6f, KeepAway = 0.05f, KeepAwayCap = 60.0f }),
        // SENTINEL: camps: holds height, waits for shots (Bot.Arena/archetypes/camper.json, the league's preset)
        ("hyperfold.sentinel", "SENTINEL", new BotParams { Kill = 4691.7837f, Margin = 40.0f, Cooldown = 100.0f, PickupDist0 = 0.6f, PickupDist1 = 0.1f, Centre = 0.0f, StompHeight = 1.2f, StompClamp = 100.0f, StompDx = 100.0f, KeepAway = 0.4f }),
        // HAMMER: stomps: jumps on heads (Bot.Arena/archetypes/stomper.json, the league's preset)
        ("hyperfold.hammer", "HAMMER", new BotParams { Kill = 5000.0f, StompHeight = 3.0f, StompClamp = 100.0f, StompDx = 60.0f, Approach = 0.5f, KeepAway = 0.0f }),
        // MAGPIE: hunts chests and arrows (Bot.Arena/archetypes/chest-hunter.json, the league's preset)
        ("hyperfold.magpie", "MAGPIE", new BotParams { Kill = 4691.7837f, Quiver3 = 250.0f, QuiverMore = 60.0f, Chest = 300.0f, PickupDist0 = 3.0f, PickupDist1 = 2.0f, KeepAway = 0.9f }),
        // RICOCHET: risky long shots (Bot.Arena/archetypes/trickshot.json, the league's preset)
        ("hyperfold.ricochet", "RICOCHET", new BotParams { Kill = 5000.0f, KillFrame = 20.0f, Margin = 150.0f, WastedShot = 0.0f }),
        // JUGGLER: catches arrows (Bot.Arena/archetypes/catcher.json, the league's preset)
        ("hyperfold.juggler", "JUGGLER", new BotParams { Kill = 4691.7837f, CatchBonus = 200.0f, Quiver1 = 250.0f, Cooldown = 0.0f, LineThreat = 60.0f, Approach = 0.2f, KeepAway = 0.2f }),
    };
}
