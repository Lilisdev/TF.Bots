using System;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>What lies in a level and what the arrows do, against figures worked out from the game's rules (docs/things.md).</summary>
static partial class Program
{
    static void Things() { Loot(); Bombs(); }

    static void Loot()
    {
        bool Takes(LootKind k, bool room = true, bool shield = false, bool wings = false, bool boots = false, bool mirror = false) => BotLoot.Takes(k, room, shield, wings, boots, mirror);
        Check(Takes(LootKind.Shield) && !Takes(LootKind.Shield, shield: true) && Takes(LootKind.Shield, wings: true, boots: true, mirror: true), "loot: a second shield is left where it is");
        Check(Takes(LootKind.Wings, shield: true) && !Takes(LootKind.Wings, wings: true), "loot: second wings too");
        Check(Takes(LootKind.Boots) && !Takes(LootKind.Boots, boots: true) && !Takes(LootKind.Mirror, mirror: true), "loot: second boots and a second mirror too");
        Check(Takes(LootKind.Arrows) && !Takes(LootKind.Arrows, room: false) && Takes(LootKind.Other, false, true, true, true, true), "loot: arrows want room in the quiver, an orb wants nothing");
        Check(!BotLoot.Lies(ArrowKind.Bomb, true, false, false) && !BotLoot.Lies(ArrowKind.SuperBomb, true, false, false) && BotLoot.Lies(ArrowKind.Bomb, false, false, false), "loot: a lit bomb arrow is no arrow to pick up");
        Check(!BotLoot.Lies(ArrowKind.Bramble, false, true, false) && BotLoot.Lies(ArrowKind.Bramble, false, false, false), "loot: nor a bramble arrow among its brambles");
        Check(!BotLoot.Lies(ArrowKind.Trigger, false, false, true) && BotLoot.Lies(ArrowKind.Trigger, false, false, false), "loot: nor a trigger arrow still armed");
    }

    static void Bombs()
    {
        Check(BotLoot.BombIn(true, 30f) == 70 && BotLoot.BombIn(true, 0.5f) == 41 && BotLoot.BombIn(false, 12f) == 12, "a bomb out of a chest: 30 frames to come out, 40 to go off");
        var w = Room(); var h = new BotHazards(); h.AddBomb(new Vector2(140, 214), 20);
        int near = Dies(w, h, Standing(140)), far = Dies(w, h, Standing(190)), slow = Dies(w, h, Standing(140) with { Dodging = true, DodgeEnd = 40 });
        Check(near is >= 19 and <= 21 && far == BotSearch.H && slow < BotSearch.H, $"a bomb kills who is near when it goes off, dodging or not, not before ({near}, {slow}) nor farther ({far})");
        h.Clear(); h.AddBomb(new Vector2(140, 214), BotBoxes.Horizon + 5);
        Check(!h.Any, "a bomb that goes off later than the bots look is not there yet");
    }
}
