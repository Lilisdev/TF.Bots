using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of BotPaths: the map read from the running level.</summary>
internal sealed partial class BotPaths
{
    BotPaths(Level level)
    {
        for (int x = 0; x < W; x++)
            for (int y = 0; y < H; y++)
            {
                var centre = new Vector2(x * Cell + 5f, y * Cell + 5f);
                solid[x, y] = level.CollideCheck(centre, GameTags.Solid);
                thru[x, y] = !solid[x, y] && level.CollideCheck(new Vector2(x * Cell + 5f, y * Cell + 1f), GameTags.JumpThru);
            }
    }

    static BotPaths? cached;
    static Level? cachedFor;

    /// <summary>The level's map, made once per level (the bot only reads it).</summary>
    public static BotPaths For(Level level)
    {
        if (cachedFor != level || cached == null) { cached = new BotPaths(level); cachedFor = level; }
        return cached;
    }
}
