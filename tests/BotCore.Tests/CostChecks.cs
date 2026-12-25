using System;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>What makes a plan cheaper must change nothing of it: the short way against the long one.</summary>
static class CostChecks
{
    internal static void Run(Action<bool, string> check) { Flights(check); Boxes(check); Allocations(check); }

    static void Flights(Action<bool, string> check)
    {
        BotSearch[] once = Draws.Searches(), whole = Draws.Searches(); int other = -1, homes = 0; const int Plans = 700;
        foreach (var s in whole) s.SharesFlights = false;
        for (int n = 0; n < Plans && other < 0; n++)
        {
            ulong a = Draws.Plan(once[n % once.Length], 5000 + n, out bool homing), b = Draws.Plan(whole[n % whole.Length], 5000 + n, out _);
            if (homing) homes++;
            if (a != b) other = n;
        }
        check(other < 0 && homes > Plans / 2, $"arrows that home, flown once for all runs: the same plans bit for bit ({Plans} drawn, {homes} with such arrows{(other < 0 ? "" : $", draw {other} differs")})");
    }

    static void Boxes(Action<bool, string> check)
    {
        var rng = new Random(3); int wrong = 0, hits = 0, nears = 0; var at = new Vector2[BotBoxes.Horizon];
        for (int n = 0; n < 200; n++)
        {
            var boxes = new BotBoxes();
            for (int k = n % 2 == 0 ? 90 : 9; k > 0; k--) { BotMotion.Constant(new Vector2(rng.Next(-20, 330), rng.Next(-20, 250)), new Vector2(rng.Next(-3, 4), rng.Next(-3, 4)), at); boxes.Add(at, -9f, -9f, 9f, 9f, k); }
            for (int q = 0; q < 200; q++)
            {
                float x0 = rng.Next(-100, 420), y0 = rng.Next(-100, 340), x1 = x0 + 8f, y1 = y0 + 14f; int t = rng.Next(BotBoxes.Horizon), from = q % 3 == 0 ? rng.Next(boxes.Count) : 0, first = -1;
                for (int m = from; m < boxes.Count && first < 0; m++) if (x0 < boxes.Right(m, t) && x1 > boxes.Left(m, t) && y0 < boxes.Bottom(m, t) && y1 > boxes.Top(m, t)) first = m;
                ulong some = boxes.Near(x0, y0, x1, y1);
                if (some != 0) nears++;
                if (first >= 0) hits++;
                if (boxes.Hit(some, x0, y0, x1, y1, t, from) != first) wrong++;
            }
        }
        check(wrong == 0 && hits > 1000 && nears < 40000, $"the boxes near: the same first one as among all of them ({hits} touched of 40000 asked, {wrong} wrong)");
    }

    /// <summary>The second time, everything a plan needs is there.</summary>
    static void Allocations(Action<bool, string> check)
    {
        long bytes = 0;
        var w = Bench.Tiles(3); w.AddMover(new[] { new Vector2(100, 100) }, 0f, 0f, 20f, 20f);
        var s = Draws.Search(Array.Find(Draws.Searching(), b => b.Name == "ORACLE")!, false); var path = new Vector2[BotSearch.H]; BotMotion.Constant(new Vector2(40, 120), new Vector2(4f, 0f), path);
        for (int n = 0; n < 3; n++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            s.Begin(w, new SimArcher { Pos = new Vector2(160, 120), Arrows = 3, Facing = 1 }); s.AddFoe(new SimArcher { Pos = new Vector2(230, 100), Arrows = 3, Facing = -1 });
            for (int k = 0; k < 12; k++) s.AddSeekingArrow(s.AddArrow(path, 3u), ArrowKind.Normal, new Vector2(36, 120), new Vector2(4f, 0f), 25f, 0, 0, 3u);
            s.Run(false, false, null, 0, null);
            bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        }
        check(bytes == 0, $"a plan of ORACLE with 12 arrows allocates nothing ({bytes} bytes)");
    }
}
