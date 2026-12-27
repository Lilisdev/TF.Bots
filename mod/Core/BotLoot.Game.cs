using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of <see cref="BotLoot"/>: what lies in the running level.</summary>
internal static class BotLootGame
{
    static readonly FieldInfo? brambleUsed = AccessTools.Field(typeof(BrambleArrow), "used"),
        triggerPlayer = AccessTools.Field(typeof(TriggerArrow), "playerDetonator"), triggerEnemy = AccessTools.Field(typeof(TriggerArrow), "enemyDetonator");

    /// <summary>A pickup out of its chest that <paramref name="me"/> would take.</summary>
    internal static bool Takes(Entity e, Player me)
    {
        if (e is not Pickup { Collidable: true } item) return false;
        var kind = item.PickupType switch
        {
            <= (Pickups)Pickup.LAST_ARROW_PICKUP => LootKind.Arrows, Pickups.Shield => LootKind.Shield, Pickups.Wings => LootKind.Wings,
            Pickups.SpeedBoots => LootKind.Boots, Pickups.Mirror => LootKind.Mirror, _ => LootKind.Other,
        };
        bool room = kind != LootKind.Arrows || me.Arrows.CanAddArrow(Arrows(item.PickupType));
        return BotLoot.Takes(kind, room, me.HasShield, me.HasWings, me.HasSpeedBoots, me.Invisible);
    }

    internal static ArrowTypes Arrows(Pickups p) => p switch
    {
        Pickups.BombArrows => ArrowTypes.Bomb, Pickups.SuperBombArrows => ArrowTypes.SuperBomb, Pickups.LaserArrows => ArrowTypes.Laser, Pickups.BrambleArrows => ArrowTypes.Bramble,
        Pickups.DrillArrows => ArrowTypes.Drill, Pickups.BoltArrows => ArrowTypes.Bolt, Pickups.FeatherArrows => ArrowTypes.Feather, Pickups.TriggerArrows => ArrowTypes.Trigger,
        Pickups.PrismArrows => ArrowTypes.Prism, _ => ArrowTypes.Normal,
    };

    /// <summary>A closed chest worth going to. One that opens by itself (the bomb chests variant) holds a bomb.</summary>
    internal static bool Closed(Entity e) => e is TreasureChest { State: TreasureChest.States.Closed } c && !(chestType?.GetValue(c) is TreasureChest.Types.AutoOpen);
    static readonly FieldInfo? chestType = AccessTools.Field(typeof(TreasureChest), "type");

    /// <summary>An arrow in a wall, on the ground or in a body, that who walks on it takes.</summary>
    internal static bool Lies(Arrow a) =>
        a.Collidable && a.State is (Arrow.ArrowStates.Stuck or Arrow.ArrowStates.LayingOnGround or Arrow.ArrowStates.Buried)
        && BotLoot.Lies(BotSearch.KindOf(a), BotSearch.FuseLeft(a) >= 0, a is BrambleArrow && brambleUsed?.GetValue(a) is true, Armed(a));

    static bool Armed(Arrow a) => a is TriggerArrow && (triggerPlayer?.GetValue(a) != null || triggerEnemy?.GetValue(a) != null);

    /// <summary>The frames before a bomb out of a chest goes off.</summary>
    internal static int BombIn(BombPickup bomb)
    {
        foreach (var c in bomb.Components) if (c is Tween { Active: true } t) return BotLoot.BombIn(t.Duration == BotLoot.BombUnpack, t.FramesLeft);
        return BotLoot.BombFuse;
    }
}
