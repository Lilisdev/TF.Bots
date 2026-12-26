namespace TF.Bots.Core;

/// <summary>What an archer already has, for what lies in a level: the game leaves a shield, wings, boots or a mirror to who has
/// them already, and arrows to a full quiver (Pickup.OnPlayerCollide). A goal that is never taken keeps a bot standing on it.</summary>
internal enum LootKind { Arrows, Shield, Wings, Boots, Mirror, Other }

internal static class BotLoot
{
    /// <summary>BombPickup: 30 frames out of its chest, then 40 before it goes off.</summary>
    internal const int BombUnpack = 30, BombFuse = 40;

    internal static bool Takes(LootKind kind, bool room, bool shield, bool wings, bool boots, bool mirror) => kind switch
    {
        LootKind.Arrows => room, LootKind.Shield => !shield, LootKind.Wings => !wings, LootKind.Boots => !boots, LootKind.Mirror => !mirror, _ => true,
    };

    /// <summary>An arrow lying there that the game gives to who walks on it: not a lit bomb, a bramble arrow that has grown its
    /// brambles or a trigger arrow still armed; those hurt instead (IsCollectible of each kind).</summary>
    internal static bool Lies(ArrowKind kind, bool lit, bool used, bool armed) => kind switch
    {
        ArrowKind.Bomb or ArrowKind.SuperBomb => !lit, ArrowKind.Bramble => !used, ArrowKind.Trigger => !armed, _ => true,
    };

    /// <summary>Frames before the bomb out of a chest goes off: <paramref name="unpacking"/>, the frames left of the animation under way.</summary>
    internal static int BombIn(bool unpacking, float left) => System.Math.Max(0, (int)System.Math.Ceiling(left) + (unpacking ? BombFuse : 0));
}
