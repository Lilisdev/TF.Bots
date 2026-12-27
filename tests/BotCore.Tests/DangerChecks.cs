using System;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>The shared danger analysis among moving blocks and several enemies.</summary>
static class DangerChecks
{
    static SimArcher At(float x, int arrows = 3) => new() { Pos = new Vector2(x, 222f), OnGround = true, Facing = 1, Arrows = arrows, Grace = 6 };

    static BotWorld Room()
    {
        var solid = new bool[768]; for (int x = 0; x < 32; x++) solid[x] = solid[23 * 32 + x] = true;
        return new BotWorld(solid, new bool[768]);
    }

    internal static Vector2[] Path(Vector2 from, Vector2 speed) { var p = new Vector2[BotBoxes.Horizon]; BotMotion.Constant(from, speed, p); return p; }

    internal static void Run(Action<bool, string> check)
    {
        var arrow = new[] { new BotDanger.Arrow { Pos = new Vector2(60, 222), Speed = new Vector2(4f, 0f), Counter = 25f, Kind = ArrowKind.Normal, Fuse = -1 } };
        var w = Room(); var open = BotDanger.Of(w, At(140), false, default, arrow);
        check(open.ArrowIn < BotDanger.None && open.CrushIn == BotDanger.None, $"danger: an arrow comes in an empty room ({open.ArrowIn})");
        // Out of the way now, across the arrow's path when it comes by.
        w.AddMover(Path(new Vector2(96, 150), new Vector2(0f, 8f)), 0f, 0f, 12f, 40f);
        check(BotDanger.Of(w, At(140), false, default, arrow).ArrowIn == BotDanger.None, "danger: a block that comes down stops the arrow");
        // A far bomb first: it plays every reaction to its blast, so nothing but the arrow's own flight moves the blocks after it.
        var after = new[] { new BotDanger.Arrow { Pos = new Vector2(300, 40), Kind = ArrowKind.Bomb, Fuse = 44, Stuck = true }, arrow[0] };
        check(BotDanger.Of(w, At(140), false, default, after).ArrowIn == BotDanger.None, "danger: the blocks move for the second arrow too");
        // In the way now, gone when it comes by.
        w = Room(); w.AddMover(Path(new Vector2(110, 180), new Vector2(0f, -10f)), 0f, 0f, 12f, 50f);
        check(BotDanger.Of(w, At(140), false, default, arrow).ArrowIn == open.ArrowIn, "danger: a block that goes away lets the arrow through");
        check(w.T == 0, "danger: the world's frame is put back");
        w = Room(); w.AddMover(Path(new Vector2(130, 150), new Vector2(0f, 4f)), 0f, 0f, 20f, 20f);
        int crush = BotDanger.Of(w, At(140), false, default, default).CrushIn;
        check(crush is > 8 and < 16, $"danger: a falling block crushes ({crush})");
        // Standing on a block that carries it away from the arrow's end of the room, up out of its line.
        w = Room(); w.AddMover(Path(new Vector2(120, 230), new Vector2(0f, -2f)), 0f, 0f, 40f, 10f);
        check(BotDanger.Of(w, At(140), false, default, arrow).ArrowIn == BotDanger.None, "danger: a rising block carries the archer over the arrow");
        w = Room(); var kinds = new[] { ArrowKind.Normal, ArrowKind.Normal };
        var near = BotDanger.OfAll(w, At(140), new[] { At(120, 0) }, kinds, default); var both = BotDanger.OfAll(w, At(140), new[] { At(120, 0), At(200) }, kinds, default);
        check(near.ShotIn == BotDanger.None && both.ShotIn < BotDanger.None && both.Risk >= near.Risk, $"danger: the second enemy's shot counts ({both.ShotIn})");
        var one = BotDanger.Of(w, At(140), true, At(200), arrow); var same = BotDanger.OfAll(w, At(140), new[] { At(200) }, kinds, arrow);
        check(one.Equals(same), "danger: one enemy, the same answer as before");
        // The nearest one in a straight line is behind a wall: 150 frames away. The other is there in 20.
        int rival = BotRace.Rival(true, 60, 80f, new[] { 150, 20 }, new[] { 50f, 60f });
        check(rival == 1, "race: the enemy that gets there first counts, not the nearest");
        // Three enemies as well placed as this archer: a quarter each, not a half.
        float One(params int[] f) => BotRace.Of(true, 60, 80f, f, f.Select(_ => 80f).ToArray(), 0.05f, 3).first;
        check(Math.Abs(One(60) - 0.5f) < 0.001f && Math.Abs(One(60, 60, 60) - 0.25f) < 0.001f, $"race: three equal enemies, a quarter each ({One(60, 60, 60)})");
        var pair = BotRace.Of(true, 60, 80f, new[] { 20 }, new[] { 60f }, 0.05f, 3); var more = BotRace.Of(true, 60, 80f, new[] { 20, 40 }, new[] { 60f, 70f }, 0.05f, 3);
        check(pair.takes == BotRace.Takes(true, 60, 20, 80f, 60f, 0.05f, 3) && pair.first == BotRace.First(true, 60, 20, 80f, 60f), "race: one enemy, the fitted numbers");
        check(more.takes < pair.takes && more.first < pair.first, $"race: a second enemy takes its share ({more.takes} < {pair.takes})");
        check(BotRace.Rival(true, 60, 80f, new[] { 20, 150 }, new[] { 60f, 50f }) == 0 && BotRace.Rival(true, 60, 80f, default, default) == -1, "race: in any order, and none without an enemy");
    }
}
