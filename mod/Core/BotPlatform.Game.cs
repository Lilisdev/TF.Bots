using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of BotPlatform: one planner per level, on the level's tiles (moving
/// blocks are left to the search, which sees them; docs/bot.md).</summary>
internal sealed partial class BotPlatform
{
    static BotPlatform? cached;
    static Level? cachedFor;

    public static BotPlatform For(Level level)
    {
        if (cachedFor != level || cached == null) { cached = new BotPlatform(BotWorld.TilesOf(level), BotPaths.For(level)); cachedFor = level; }
        return cached;
    }
}
