using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>Not a check: how right the shared analyses are, on drawn levels, against the model itself (BotPlan plays the whole
/// way in BotSim). "measure routes|doors|race LEVELS SEED". Nothing here is the game, nor a human.</summary>
static class Measure
{
    static readonly string[] Shapes = { "ledges", "small ledges", "walls", "jump-throughs", "holes", "noise", "corridors" };
    const int W = BotWorld.W, H = BotWorld.H, Pairs = 20;

    /// <summary>A level of a shape, the same left and right as most of the game's arenas.</summary>
    static (bool[] solid, bool[] thru) Level(string shape, Random rng)
    {
        var solid = new bool[W * H]; var thru = new bool[W * H];
        void Fill(bool[] g, int x, int y, int w, int h)
        {
            for (int j = y; j < y + h; j++)
                for (int i = x; i < x + w; i++)
                    if (j is >= 0 and < H && i is >= 0 and < W / 2) g[j * W + i] = g[j * W + W - 1 - i] = true;
        }
        Fill(solid, 0, 23, 16, 1);
        switch (shape)
        {
            case "ledges": for (int y = 19; y > 2; y -= 4) for (int k = 0; k < 2; k++) Fill(solid, rng.Next(0, 14), y + rng.Next(-1, 2), rng.Next(3, 8), 1); break;
            case "small ledges": for (int k = 0; k < 22; k++) Fill(solid, rng.Next(0, 16), rng.Next(3, 22), rng.Next(1, 3), 1); break;
            case "walls": for (int k = 0; k < 6; k++) Fill(solid, rng.Next(0, 15), rng.Next(3, 20), rng.Next(1, 3), rng.Next(4, 10)); break;
            case "jump-throughs": for (int y = 19; y > 2; y -= 3) Fill(thru, rng.Next(0, 12), y, rng.Next(3, 9), 1); break;
            case "holes":
                Array.Clear(solid);
                for (int y = 22; y > 2; y -= 5) for (int k = 0; k < 2; k++) Fill(solid, rng.Next(0, 13), y + rng.Next(-1, 2), rng.Next(3, 7), 1);
                break;
            case "noise": for (int y = 1; y < 23; y++) for (int x = 0; x < 16; x++) if (rng.Next(100) < 12) Fill(solid, x, y, 1, 1); break;
            case "corridors":
                for (int y = 19; y > 2; y -= 4) { Fill(solid, 0, y, 16, 1); int at = rng.Next(0, 13); for (int x = at; x < at + 3; x++) solid[y * W + x] = solid[y * W + W - 1 - x] = false; }
                break;
        }
        for (int i = 0; i < thru.Length; i++) thru[i] &= !solid[i];
        return (solid, thru);
    }

    static SimArcher At(BotRoutes routes, Random rng)
    {
        var at = BotPaths.Centre(routes.Cells[rng.Next(routes.Cells.Length)]); at.X += rng.Next(-3, 4);
        return new SimArcher { Pos = at, OnGround = true, Facing = rng.Next(2) * 2 - 1, Arrows = 3, Grace = BotSim.JumpGrace, Walls = true };
    }

    static Vector2 Item(BotRoutes routes, Random rng) { var c = routes.Cells[rng.Next(routes.Cells.Length)]; return new Vector2(c.X * 10 + 5, c.Y * 10 + 5); }

    static int Announced(BotRoutes routes, in SimArcher a, Vector2 item, int[] to, BotWorld? live = null)
    {
        int[] frames = { BotRoutes.Far }, script = { -1 };
        routes.From(a, new[] { item }, new[] { true }, new[] { to }, frames, script);
        if (live != null) { frames[0] = BotRoutes.Far; if (BotRoutes.Touching(a.Pos, item, true)) frames[0] = 0; routes.Try(a, new[] { item }, new[] { true }, new[] { to }, frames, script, 0, int.MaxValue, live); }
        return frames[0];
    }

    static IEnumerable<(string shape, BotWorld world, BotRoutes routes, bool[] solid, bool[] thru, Random rng)> Levels(int levels, int seed)
    {
        foreach (var shape in Shapes)
            for (int n = 0; n < levels; n++)
            {
                var rng = new Random(seed + n * 7919 + Array.IndexOf(Shapes, shape));
                var (solid, thru) = Level(shape, rng); var world = new BotWorld(solid, thru);
                var routes = new BotRoutes(world, new BotPaths(solid, thru));
                if (routes.Cells.Length > 4) yield return (shape, world, routes, solid, thru, rng);
            }
    }

    static string Pc(int n, int of) => of == 0 ? "-" : (100.0 * n / of).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " %";

    /// <summary>Per shape: of the ways announced, how many the model then does, and how far off the time is.</summary>
    static void Routes(int levels, int seed)
    {
        var seen = Shapes.ToDictionary(s => s, _ => (pairs: 0, said: 0, done: 0, late: 0, over: new List<int>()));
        foreach (var (shape, world, routes, _, _, rng) in Levels(levels, seed))
            for (int k = 0; k < Pairs; k++)
            {
                var a = At(routes, rng); var item = Item(routes, rng); var to = routes.To(item, true);
                int said = Announced(routes, a, item, to);
                var s = seen[shape]; s.pairs++;
                if (said < BotRoutes.Far)
                {
                    s.said++;
                    var plan = BotPlan.Make(routes, world, a, item, true, to);
                    if (plan.Arrives) { s.done++; s.over.Add(plan.Frames - said); if (plan.Frames > said * 1.25f + 10f) s.late++; }
                }
                seen[shape] = s;
            }
        Console.WriteLine("shape | pairs | announced | of them done by the model | of those done, over 25 % + 10 frames slower | median and 90th of done - announced");
        foreach (var shape in Shapes)
        {
            var s = seen[shape]; s.over.Sort();
            Console.WriteLine($"{shape} | {s.pairs} | {Pc(s.said, s.pairs)} | {Pc(s.done, s.said)} | {Pc(s.late, s.done)} | {(s.done > 0 ? s.over[s.done / 2] : 0)}, {(s.done > 0 ? s.over[s.done * 9 / 10] : 0)}");
        }
    }

    /// <summary>The same with four shut blocks in the way: announced without looking at them, then looking.</summary>
    static void Doors(int levels, int seed)
    {
        int pairs = 0; var said = new int[2]; var done = new int[2]; var cost = new[] { new List<double>(), new List<double>() }; var bytes = new List<long>();
        foreach (var (_, _, routes, solid, thru, rng) in Levels(levels, seed))
        {
            long before = GC.GetTotalMemory(true); var again = new BotRoutes(new BotWorld(solid, thru), new BotPaths(solid, thru));
            bytes.Add(GC.GetTotalMemory(true) - before); GC.KeepAlive(again);
            var live = new BotWorld(solid, thru);
            for (int k = 0, placed = 0; k < 200 && placed < 4; k++)
            {
                int x = rng.Next(1, 30), y = rng.Next(1, 22);
                if (live.SolidTile(x, y)) continue;
                var at = new Vector2[BotBoxes.Horizon]; Array.Fill(at, new Vector2(x * 10, y * 10));
                live.AddMover(at, 0f, 0f, 10f, rng.Next(1, 4) * 10); placed++;
            }
            for (int k = 0; k < Pairs; k++)
            {
                var a = At(routes, rng); var item = Item(routes, rng);
                if (live.SolidBox(a.Pos.X - 4f, a.Pos.Y - 6f, a.Pos.X + 4f, a.Pos.Y + 8f) || live.SolidAt(item.X, item.Y)) continue;
                pairs++;
                for (int m = 0; m < 2; m++)
                {
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var to = routes.To(item, true, m == 0 ? null : live);
                    cost[m].Add(clock.Elapsed.TotalMilliseconds);
                    if (Announced(routes, a, item, to, live) >= BotRoutes.Far) continue;
                    said[m]++;
                    if (BotPlan.Make(routes, live, a, item, true, to).Arrives) done[m]++;
                }
            }
        }
        Console.WriteLine($"{pairs} pairs among shut blocks");
        bytes.Sort(); Console.WriteLine($"a level's tables: median {bytes[bytes.Count / 2] / 1024} KB, most {bytes[^1] / 1024} KB");
        foreach (var c in cost) { c.Sort(); Console.WriteLine($"one item's table: median {c[c.Count / 2]:0.000} ms, 99th {c[c.Count * 99 / 100]:0.000} ms"); }
        for (int m = 0; m < 2; m++) Console.WriteLine($"{(m == 0 ? "tables without the blocks" : "tables around the shut blocks")}: announced {said[m]}, of them done {done[m]} ({Pc(done[m], said[m])}), announced and not done {said[m] - done[m]}");
    }

    /// <summary>One, two or three rivals that all go for the chest at once: who the model gets there first, against what
    /// BotRace says (First and Takes).</summary>
    static void Race(int levels, int seed)
    {
        Console.WriteLine("rivals | races | how | mean said first | first in the model | Brier | mean said takes | takes within 120 in the model | Brier");
        for (int foes = 1; foes <= 3; foes++)
        {
            int races = 0; double won = 0, soon = 0; var sum = new double[2, 2]; var brier = new double[2, 2];
            foreach (var (_, world, routes, _, _, rng) in Levels(levels, seed))
                for (int k = 0; k < Pairs; k++)
                {
                    var item = Item(routes, rng); var to = routes.To(item, true);
                    var who = new SimArcher[foes + 1]; var frames = new int[foes + 1]; var dist = new float[foes + 1]; var real = new int[foes + 1];
                    for (int p = 0; p <= foes; p++)
                    {
                        who[p] = At(routes, rng); frames[p] = Announced(routes, who[p], item, to);
                        float dx = BotWorld.Delta(item.X - who[p].Pos.X, BotWorld.Width), dy = BotWorld.Delta(item.Y - who[p].Pos.Y, BotWorld.Height);
                        dist[p] = MathF.Sqrt(dx * dx + dy * dy);
                        var plan = BotPlan.Make(routes, world, who[p], item, true, to); real[p] = plan.Arrives ? plan.Frames : BotRoutes.Far;
                    }
                    int best = real.Min(); if (best >= BotRoutes.Far) continue;
                    double mine = real[0] == best ? 1.0 / real.Count(r => r == best) : 0, within = best <= BotRace.Within ? mine : 0;
                    races++; won += mine; soon += within;
                    var theirs = frames.AsSpan(1); var far = dist.AsSpan(1);
                    int rival = BotRace.Rival(true, frames[0], dist[0], theirs, far);
                    var all = BotRace.Of(true, frames[0], dist[0], theirs, far, 0.05f, 3);
                    var said = new[,] { { BotRace.First(true, frames[0], theirs[rival], dist[0], far[rival]), BotRace.Takes(true, frames[0], theirs[rival], dist[0], far[rival], 0.05f, 3) }, { all.first, all.takes } };
                    for (int m = 0; m < 2; m++)
                    {
                        sum[m, 0] += said[m, 0]; brier[m, 0] += (said[m, 0] - mine) * (said[m, 0] - mine);
                        sum[m, 1] += said[m, 1]; brier[m, 1] += (said[m, 1] - within) * (said[m, 1] - within);
                    }
                }
            string F(double v) => (v / races).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
            for (int m = 0; m < 2; m++) Console.WriteLine($"{foes} | {races} | {(m == 0 ? "against the closest rival only" : "against every rival")} | {F(sum[m, 0])} | {F(won)} | {F(brier[m, 0])} | {F(sum[m, 1])} | {F(soon)} | {F(brier[m, 1])}");
        }
    }

    internal static void Go(string[] args)
    {
        int levels = int.Parse(args[2]), seed = int.Parse(args[3]);
        if (args[1] == "routes") Routes(levels, seed); else if (args[1] == "doors") Doors(levels, seed); else Race(levels, seed);
    }
}
