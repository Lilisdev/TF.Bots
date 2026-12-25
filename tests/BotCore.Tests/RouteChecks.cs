using System;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>The shared fastest ways among moving blocks: what the first script of a way sees of them, and what it does not.</summary>
static class RouteChecks
{
    static (int frames, int script) Way(BotRoutes routes, BotWorld? live, in SimArcher archer, Vector2 item, int slice = int.MaxValue)
    {
        var items = new[] { item }; var chest = new[] { true }; var to = new[] { routes.To(item, true) };
        int[] frames = { BotRoutes.Far }, script = { -1 };
        for (int next = 0; next < BotRoutes.ScriptCount;) next = routes.Try(archer, items, chest, to, frames, script, next, slice, live);
        return (frames[0], script[0]);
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
        live.AddMover(DangerChecks.Path(new Vector2(70, 210), Vector2.Zero), 0f, 0f, 10f, 20f);
        // Known limit, not a wish: from the first frame on the ground the tables give the rest, and they know no gate.
        check(Way(routes, live, archer, item).frames == open.frames, "ways: KNOWN LIMIT, a shut gate is announced as if it were open");
        live = new BotWorld(solid, new bool[768]); live.AddMover(DangerChecks.Path(new Vector2(70, 210), new Vector2(0f, -10f)), 0f, 0f, 10f, 20f);
        check(Way(routes, live, archer, item).frames == open.frames, "ways: a gate that opens before the archer is there costs nothing");
        // On a lift at the foot of the open part: the chest above is touched on the way up.
        live = new BotWorld(solid, new bool[768]); live.AddMover(DangerChecks.Path(new Vector2(230, 230), new Vector2(0f, -4f)), 0f, 0f, 30f, 10f);
        var on = archer; on.Pos.X = 245; var high = new Vector2(245, 120);
        var still = Way(routes, tiles, on, high); var lifted = Way(routes, live, on, high);
        check(lifted.frames < 32 && lifted.frames < still.frames, $"ways: a lift takes the archer up ({lifted.frames} frames, {still.frames} without)");
        check(Way(routes, live, on, high, 240) == lifted, "ways: in slices, the same way");
        check(live.T == 0, "ways: the frame is put back");
    }
}
