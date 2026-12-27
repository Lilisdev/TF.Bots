using System;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>What makes a plan cheaper must change nothing of it: the short way against the long one.</summary>
static class CheapChecks
{
    internal static void Flights(Action<bool, string> check)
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

    internal static void Scores(Action<bool, string> check)
    {
        BotSearch[] once = Draws.Searches(), each = Draws.Searches(); int other = -1; const int Plans = 1400;
        foreach (var s in each) s.SharesScores = false;
        for (int n = 0; n < Plans && other < 0; n++) if (Draws.Plan(once[n % once.Length], 13000 + n, out _) != Draws.Plan(each[n % each.Length], 13000 + n, out _)) other = n;
        check(other < 0, $"a score given once a plan to the same end: the same plans bit for bit ({Plans} drawn{(other < 0 ? "" : $", draw {other} differs")})");
        // Two archers that differ while all between them is alike are too rare to be drawn: the kept scores are said to be another pair's.
        const System.Reflection.BindingFlags Own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic; var type = typeof(BotSearch);
        T Of<T>(BotSearch s, string name) => (T)type.GetField(name, Own)!.GetValue(s)!;
        int nets = 0, again = 0, anew = 0, late = 0;
        foreach (var s in Draws.Searches())
        {
            Draws.Plan(s, 13000, out _);
            if (type.GetField("leaf", Own)!.GetValue(s) == null) continue;
            var me = Of<BotRun[]>(s, "mine")[0]; var foe = Of<BotRun[]>(s, "theirs")[0]; nets++;
            type.GetMethod("ValueMine", Own)!.Invoke(s, new object[] { me });
            float Score() => (float)type.GetMethod("ValuePair", Own)!.Invoke(s, new object[] { me, foe, 0 })!;
            float right = Score();
            Array.Fill(Of<float[]>(s, "scoreValue"), 1e6f); if (Score() == 1e6f && right != 1e6f) again++;
            Array.Fill(Of<int[]>(s, "scoreWho"), -1); if (Score() == right) anew++;
            Array.Fill(Of<float[]>(s, "scoreValue"), 1e6f); Array.Fill(Of<int[]>(s, "scoreStamp"), -1); if (Score() == right) late++;   // left by another plan
        }
        check(nets > 0 && again == nets && anew == nets && late == nets, $"a score given once a plan is given again to the same two archers, never to others nor in another plan ({nets} searches with a network, {again}, {anew} and {late})");
    }

    internal static void Fours(Action<bool, string> check)
    {
        BotSearch[] four = Draws.Searches(), one = Draws.Searches(); int other = -1; const int Plans = 700;
        foreach (var s in one) s.Lanes = false;
        for (int n = 0; n < Plans && other < 0; n++) if (Draws.Plan(four[n % four.Length], 9000 + n, out _) != Draws.Plan(one[n % one.Length], 9000 + n, out _)) other = n;
        check(other < 0, $"arrows looked at four at a time: the same plans bit for bit ({Plans} drawn{(other < 0 ? "" : $", draw {other} differs")})");
    }

    /// <summary>BotWorld.Sees against the long way: every point asked for by itself.</summary>
    internal static void Sight(Action<bool, string> check)
    {
        var rng = new Random(9); int wrong = 0, seen = 0, all = 0, cells = 0, others = 0, clear = 0, free = 0; var at = new Vector2[BotBoxes.Horizon];
        for (int n = 0; n < 300; n++)
        {
            var w = Bench.Tiles(n);
            if (n % 3 != 0) for (int k = 0; k < 6; k++) { BotMotion.Constant(new Vector2(rng.Next(320), rng.Next(240)), new Vector2(rng.Next(-2, 3), rng.Next(-2, 3)), at); if (n % 3 == 1 || k % 2 == 0) w.AddMover(at, -9f, -9f, 9f, 9f); else w.AddRaft(at, 0f, 0f, 30f, 5f); }
            for (int q = 0; q < 200; q++)
            {
                // Whole pixels half the time: on the tiles' edges.
                bool whole = q % 2 == 0; float Any(int to) => whole ? rng.Next(to) : (float)rng.NextDouble() * to;
                var from = new Vector2(Any(320), Any(240)); var d = new Vector2(Any(320) - 160f, Any(240) - 120f); int many = Math.Max(1, (int)(d.Length() / 5f)); w.T = rng.Next(BotBoxes.Horizon);
                bool sees = Long(w, from, d, many); all++;
                if (sees) seen++;
                if (w.Sees(from, d, many) != sees) wrong++;
                bool tiles = LongTiles(w, from, d), rest = LongOthers(w, from, d, many);
                if (tiles) clear++; if (rest) free++;
                if (w.TilesClear(from, d) != tiles) cells++;
                if (w.OthersClear(from, d, many) != rest) others++;
            }
            w.T = 0;
        }
        check(wrong == 0 && seen > all / 20 && seen < all * 19 / 20, $"in sight or not, asked once a tile: the same answer ({wrong} wrong of {all}, {seen} in sight)");
        check(cells == 0 && clear > all / 20 && clear < all * 19 / 20, $"an empty box of cells said at once: the same answer ({cells} wrong of {all}, {clear} clear)");
        check(others == 0 && free > all / 20 && free < all * 19 / 20, $"nor block nor jump-through in the box, said at once: the same answer ({others} wrong of {all}, {free} free)");
    }
    /// <summary>BotWorld.TilesClear, every cell asked for.</summary>
    static bool LongTiles(BotWorld w, Vector2 from, Vector2 d)
    {
        var to = from + d; var there = new Vector2(BotWorld.WrapX(to.X), BotWorld.WrapY(to.Y));
        return Cells(from, to) && (there == to || Cells(there - d, there));
        bool Cells(Vector2 a, Vector2 b)
        {
            float p = a.X / 10f, q = b.X / 10f, r = a.Y / 10f, s = b.Y / 10f; bool steep = Math.Abs(s - r) > Math.Abs(q - p);
            if (steep) (p, r, q, s) = (r, p, s, q);
            if (p > q) (p, r, q, s) = (q, s, p, r);
            float slope = Math.Abs(s - r) / (q - p), rest = 0f; int side = (int)r;
            for (int k = (int)p; k <= (int)q; k++)
            {
                int x = steep ? side : k, y = steep ? k : side;
                if (x >= 0 && y >= 0 && x < BotWorld.W && y < BotWorld.H && w.SolidTile(x, y)) return false;
                rest += slope; if (rest >= 0.5f) { side += r < s ? 1 : -1; rest -= 1f; }
            }
            return true;
        }
    }
    /// <summary>BotWorld.OthersClear, every point asked for.</summary>
    static bool LongOthers(BotWorld w, Vector2 from, Vector2 d, int n)
    {
        for (int i = 1; i <= n; i++)
        {
            float x = BotWorld.WrapX(from.X + d.X * i / n), y = BotWorld.WrapY(from.Y + d.Y * i / n);
            if (i < n && w.MoverBox(x, y, x + 0.01f, y + 0.01f, w.T)) return false;
            if (d.Y > 0f && w.ThruCrossed(x, x + 1f, y - d.Y / n, y, out _)) return false;
        }
        return true;
    }
    static bool Long(BotWorld w, Vector2 from, Vector2 d, int n)
    {
        for (int i = 1; i <= n; i++)
        {
            float x = BotWorld.WrapX(from.X + d.X * i / n), y = BotWorld.WrapY(from.Y + d.Y * i / n);
            if (i < n && w.SolidAt(x, y)) return false;
            if (d.Y > 0f && w.ThruCrossed(x, x + 1f, y - d.Y / n, y, out _)) return false;
        }
        return true;
    }

    internal static void Boxes(Action<bool, string> check)
    {
        var rng = new Random(3); int wrong = 0, hits = 0, nears = 0; var at = new Vector2[BotBoxes.Horizon];
        // First, that it goes on to the next one: Hit would look at the same box for ever.
        var two = new BotBoxes(); for (int k = 0; k < 2; k++) two.Add(at, -9f, -9f, 9f, 9f, k);
        bool goesOn = two.Next(3, 0) == 0 && two.Next(3, 1) == 1 && two.Next(3, 2) == -1;
        check(goesOn, "the boxes near: one after the other, then none");
        if (!goesOn) return;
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
    internal static void Allocations(Action<bool, string> check)
    {
        long bytes = 0; string each = "";
        var w = Bench.Tiles(3); w.AddMover(new[] { new Vector2(100, 100) }, 0f, 0f, 20f, 20f);
        var s = Draws.Search(Array.Find(Draws.Searching(), b => b.Name == "ORACLE")!, false); var path = new Vector2[BotSearch.H]; BotMotion.Constant(new Vector2(40, 120), new Vector2(4f, 0f), path);
        for (int n = 0; n < 3; n++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            s.Begin(w, new SimArcher { Pos = new Vector2(160, 120), Arrows = 3, Facing = 1 }); s.AddFoe(new SimArcher { Pos = new Vector2(230, 100), Arrows = 3, Facing = -1 });
            for (int k = 0; k < 12; k++) s.AddSeekingArrow(s.AddArrow(path, 3u), ArrowKind.Normal, new Vector2(36, 120), new Vector2(4f, 0f), 25f, 0, 0, 3u);
            s.Run(false, false, null, 0, null);
            bytes = GC.GetAllocatedBytesForCurrentThread() - before; each += $" {bytes}";
        }
        check(bytes == 0, $"a plan of ORACLE with 12 arrows allocates nothing ({bytes} bytes; plan by plan:{each})");
    }
}
