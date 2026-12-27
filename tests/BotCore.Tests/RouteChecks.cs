using System;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>The shared fastest ways among moving blocks: what the first script of a way sees of them, and what it does not.</summary>
static class RouteChecks
{
    static (int frames, int script) Way(BotRoutes routes, BotWorld? live, in SimArcher archer, Vector2 item, int slice = int.MaxValue)
    {
        var items = new[] { item }; var chest = new[] { true }; var to = new[] { routes.To(item, true, live) };
        int[] frames = { BotRoutes.Far }, script = { -1 };
        for (int next = 0; next < BotRoutes.ScriptCount;) next = routes.Try(archer, items, chest, to, frames, script, next, slice, live);
        return (frames[0], script[0]);
    }

    /// <summary>A block at <paramref name="from"/> for <paramref name="frames"/> frames, then at <paramref name="to"/>.</summary>
    static Vector2[] Then(Vector2 from, Vector2 to, int frames)
    {
        var p = new Vector2[BotBoxes.Horizon];
        for (int t = 0; t < p.Length; t++) p[t] = t < frames ? from : to;
        return p;
    }

    /// <summary>A room the same left and right, a corridor on each side: the right half of the tables is read from the left one,
    /// and a gate shuts it all the same. A low block in the open is jumped over.</summary>
    static void Mirrored(Action<bool, string> check)
    {
        var solid = new bool[768];
        for (int x = 0; x < 32; x++) { solid[x] = solid[23 * 32 + x] = true; if (x < 12 || x >= 20) solid[20 * 32 + x] = true; }
        for (int y = 0; y < 24; y++) solid[y * 32] = solid[y * 32 + 31] = true;
        var tiles = new BotWorld(solid, new bool[768]); var routes = new BotRoutes(tiles, new BotPaths(solid, new bool[768]));
        foreach (bool right in new[] { false, true })
        {
            string side = right ? "right" : "left";
            float X(float x) => right ? 320f - x : x;
            var item = new Vector2(X(30), 225); var from = new SimArcher { Pos = new Vector2(X(160), 222), OnGround = true, Facing = 1, Grace = BotSim.JumpGrace };
            int open = Way(routes, null, from, item).frames;
            var live = new BotWorld(solid, new bool[768]); live.AddMover(DangerChecks.Path(new Vector2(right ? X(80) : 70, 210), Vector2.Zero), 0f, 0f, 10f, 20f);
            check(routes.Mirrored && open < BotRoutes.Far && Way(routes, live, from, item).frames == BotRoutes.Far, $"ways: a shut gate in the {side} half ({open} frames open)");
            // Behind the gate, the cells past it still lead to the chest: none before it do.
            var d = routes.To(item, true, live);
            check(d[routes.At(new Vector2(X(45), 222))] < BotRoutes.Far && d[routes.At(new Vector2(X(105), 222))] == BotRoutes.Far, $"ways: the {side} half, open behind the gate and shut before it");
            live = new BotWorld(solid, new bool[768]); live.AddMover(DangerChecks.Path(new Vector2(right ? X(150) : 140, 220), Vector2.Zero), 0f, 0f, 10f, 10f);
            var far = from; far.Pos.X = X(185);
            int over = Way(routes, live, far, item).frames, flat = Way(routes, null, far, item).frames;
            check(over < BotRoutes.Far && over >= flat, $"ways: a low block in the {side} half is jumped over ({over} frames, {flat} without)");
        }
    }

    internal static void Run(Action<bool, string> check)
    {
        // A corridor two tiles high, and a shelf far above the floor on the right.
        var solid = new bool[768];
        for (int x = 0; x < 32; x++) { solid[x] = solid[23 * 32 + x] = true; if (x < 18) solid[20 * 32 + x] = true; }
        for (int y = 0; y < 24; y++) solid[y * 32] = solid[y * 32 + 31] = true;
        var tiles = new BotWorld(solid, new bool[768]); var routes = new BotRoutes(tiles, new BotPaths(solid, new bool[768]));
        var archer = new SimArcher { Pos = new Vector2(40, 222), OnGround = true, Facing = 1, Grace = BotSim.JumpGrace };
        var item = new Vector2(100, 225); var open = Way(routes, null, archer, item);
        check(open.frames is > 10 and < 60, $"ways: a chest down the corridor ({open.frames} frames)");
        var live = new BotWorld(solid, new bool[768]);
        check(Way(routes, live, archer, item) == open, "ways: without a moving block, the same way");
        var gate = new Vector2(70, 210);
        live.AddMover(DangerChecks.Path(gate, Vector2.Zero), 0f, 0f, 10f, 20f);
        check(Way(routes, live, archer, item).frames == BotRoutes.Far, "ways: a chest behind a shut gate is not announced");
        check(Way(routes, null, archer, item) == open, "ways: the tables without blocks are as they were");
        live = new BotWorld(solid, new bool[768]); live.AddMover(DangerChecks.Path(gate, new Vector2(0f, -10f)), 0f, 0f, 10f, 20f);
        check(Way(routes, live, archer, item).frames == open.frames, "ways: a gate that opens before the archer is there costs nothing");
        live = new BotWorld(solid, new bool[768]); live.AddMover(Then(new Vector2(70, 180), gate, 8), 0f, 0f, 10f, 20f);
        check(Way(routes, live, archer, item).frames == BotRoutes.Far, "ways: a gate that comes down and stays shuts the way");
        live = new BotWorld(solid, new bool[768]); live.AddMover(Then(gate, new Vector2(70, 180), 8), 0f, 0f, 10f, 20f);
        check(Way(routes, live, archer, item).frames < BotRoutes.Far, "ways: a gate that goes up and stays lets through");
        live = new BotWorld(solid, new bool[768]); live.AddMover(DangerChecks.Path(gate, Vector2.Zero), 0f, 0f, 10f, 20f, yields: true);
        check(Way(routes, live, archer, item).frames < BotRoutes.Far, "ways: a block that opens when one comes near is no shut gate");
        // On its way down through the corridor, after the archer is past; where it will stop is not known.
        live = new BotWorld(solid, new bool[768]); live.AddMover(DangerChecks.Path(new Vector2(70, 150), new Vector2(0f, 1.9f)), 0f, 0f, 10f, 20f);
        // Asked of the tables too: one script alone may touch the chest, whatever they say. The same block, stopped there, shuts them.
        var stopped = new BotWorld(solid, new bool[768]); stopped.AddMover(DangerChecks.Path(new Vector2(70, 150 + 1.9f * (BotBoxes.Horizon - 1)), Vector2.Zero), 0f, 0f, 10f, 20f);
        int Table(BotWorld w) => routes.To(item, true, w)[routes.At(archer.Pos)];
        check(Way(routes, live, archer, item).frames < BotRoutes.Far && Table(live) < BotRoutes.Far && Table(stopped) == BotRoutes.Far, "ways: a block still moving is no shut gate");
        Mirrored(check);
        // On a lift at the foot of the open part: the chest above is touched on the way up.
        live = new BotWorld(solid, new bool[768]); live.AddMover(DangerChecks.Path(new Vector2(230, 230), new Vector2(0f, -4f)), 0f, 0f, 30f, 10f);
        var on = archer; on.Pos.X = 245; var high = new Vector2(245, 120);
        var still = Way(routes, tiles, on, high); var lifted = Way(routes, live, on, high);
        check(lifted.frames < 32 && lifted.frames < still.frames, $"ways: a lift takes the archer up ({lifted.frames} frames, {still.frames} without)");
        check(Way(routes, live, on, high, 240) == lifted, "ways: in slices, the same way");
        check(live.T == 0, "ways: the frame is put back");
    }
}
