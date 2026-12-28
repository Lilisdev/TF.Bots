using System;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>VANGUARD (user, 28/12): the cancelled slide, the wall hyperdash and the way round the level.</summary>
static class TourChecks
{
    static BotWorld Room(out BotPaths paths, int apart = 0)
    {
        const int W = BotWorld.W, H = BotWorld.H; var solid = new bool[W * H];
        for (int x = 0; x < W; x++) solid[x] = solid[(H - 1) * W + x] = true;
        for (int y = 0; y < H; y++) solid[y * W] = solid[y * W + W - 1] = true;
        // Jump-through ledges up both sides, so many cells apart (a jump rises 3), and one across the top.
        var thru = new bool[W * H]; int top = H - 1;
        if (apart > 0) for (int y = H - 1 - apart; y >= 5; y -= apart) { top = y; for (int x = 0; x < 6; x++) thru[y * W + 1 + x] = thru[y * W + W - 2 - x] = true; }
        if (apart > 0) for (int x = 9; x < 23; x++) thru[top * W + x] = true;
        paths = new BotPaths(solid, thru); return new BotWorld(solid, thru);
    }

    static SimArcher Stand(float x) => new() { Pos = new Vector2(x, 222f), OnGround = true, Facing = 1, Arrows = 3, Grace = BotSim.JumpGrace, Walls = true };

    /// <summary>The archer after so many frames of this move, as the search plays it.</summary>
    static SimArcher Play(BotWorld w, SimArcher a, BotMacro m, int frames)
    {
        bool jump = false, dodge = false;
        for (int t = 0; t < frames; t++)
        {
            var i = m.Input(t); i.JumpPressed = i.Jump && !jump; i.DodgePressed = i.DodgeCheck && !dodge; jump = i.Jump; dodge = i.DodgeCheck;
            w.T = t; BotSim.Step(w, ref a, i, out _);
        }
        return a;
    }

    internal static void Run(Action<bool, string> check)
    {
        var w = Room(out _);
        float Way(BotMacro m) => Play(w, Stand(60), m, 20).Pos.X - 60f;
        float walk = Way(new(BotMacro.Kind.Walk, 1)), dodged = Way(new(BotMacro.Kind.Dodge, 1)), skate = Way(new(BotMacro.Kind.Skate, 1, 1));
        check(skate > walk * 1.5f && skate > dodged && Play(w, Stand(60), new(BotMacro.Kind.Skate, 1, 1), 20).OnGround, $"the cancelled slide speeds along the floor ({skate:0} px in 20 frames; walking {walk:0}, a dodge {dodged:0})");
        // The wall's face is at x = 310: from 4 to 16 px of room.
        foreach (float x in new[] { 290f, 296f, 302f })
        {
            var hyper = Play(w, Stand(x), new(BotMacro.Kind.WallHyper, 1), 20); var plain = Play(w, Stand(x), new(BotMacro.Kind.WallJump, 1), 20);
            check(!hyper.Dodging && hyper.Speed.X < -BotEval.HyperPx && hyper.Pos.X < plain.Pos.X - 10f && hyper.Pos.Y < 210f,
                $"the wall hyperdash from x {x:0}: faster off the wall than a wall jump (at {hyper.Pos.X:0},{hyper.Pos.Y:0} going {hyper.Speed.X:0.0}; the wall jump at {plain.Pos.X:0})");
        }
        foreach (bool walls in new[] { false, true })
        {
            var all = BotMacro.Skater(walls);
            check(all.Length <= BotSearch.MaxCand - 4 && BotMacro.All.All(m => all.Contains(m)) && all.Distinct().Count() == all.Length && all.Any(m => m.What == BotMacro.Kind.WallHyper) == walls,
                $"its moves: every one of ORACLE's, none twice, room left for the running one ({all.Length} of {BotSearch.MaxCand})");
        }

        w = Room(out var paths, 3); var map = paths.Info; var tour = map.Tour;
        double Angle(int cell) => Math.Atan2(map.Cells[cell].Y + 0.5 - 12, (map.Cells[cell].X + 0.5 - 16) * 0.75);
        bool turns = true; for (int i = 1; i < tour.Length; i++) turns &= Angle(tour[i]) > Angle(tour[i - 1]);
        check(tour.Length >= 6 && turns, $"the way round: {tour.Length} stops, one way round");
        // An archer that is always where it was sent: every stop, in order, then again.
        var s = new BotStrategy(); var p = new BotParams { StratPull = 1f, StratTour = 0.5f, StratCentre = 0f };
        var me = Stand(160); var seen = new System.Collections.Generic.List<int>();
        for (int k = 0; k < 10 * 2 * tour.Length; k++)
        {
            s.Think(paths, me, default, false, [], [], 0, p);
            if (s.Now == BotStrategy.Plan.Tour && (seen.Count == 0 || seen[^1] != s.Goal)) { seen.Add(s.Goal); me.Pos = BotPaths.Centre(map.Cells[s.Goal]); }
        }
        int first = Array.IndexOf(tour, seen.Count > 0 ? seen[0] : -1);
        // After each stop, the next one round that is not already at hand (BotStrategy.Close frames away).
        int After(int goal)
        {
            int at = Array.IndexOf(tour, goal);
            for (int k = 1; k <= tour.Length; k++) if (map.Time(BotPaths.Centre(map.Cells[goal]), tour[(at + k) % tour.Length]) is >= BotStrategy.Close and < BotMapInfo.Far) return tour[(at + k) % tour.Length];
            return -1;
        }
        int wrong = 0; for (int k = 1; k < seen.Count; k++) if (seen[k] != After(seen[k - 1])) wrong++;
        // The first goal is only the stop nearest to the start: it may be at hand from the one before it, so the lap is told by the second.
        check(first >= 0 && seen.Count > tour.Length && wrong == 0 && seen.Distinct().Count() >= tour.Length - 2 && seen.Skip(2).Contains(seen[1]),
            $"it goes from stop to stop, always the same way, then again ({seen.Count} goals, {seen.Distinct().Count()} of {tour.Length} stops, {wrong} out of order: {string.Join(' ', seen.Select(g => Array.IndexOf(tour, g)))})");
        // One that never gets there gives the stop up.
        s = new BotStrategy(); me = Stand(160); var tried = new System.Collections.Generic.HashSet<int>();
        for (int k = 0; k < 10 * 60; k++) { s.Think(paths, me, default, false, [], [], 0, p); tried.Add(s.Goal); }
        check(tried.Count >= 3, $"a stop it cannot get to is given up ({tried.Count} stops tried in 600 frames)");
        Room(out var low, 5); s = new BotStrategy(); s.Think(low, me, default, false, [], [], 0, p);
        check(low.Info.Tour.Length == 0 && s.Now != BotStrategy.Plan.Tour, $"ledges out of reach: no round rather than to and fro on the floor ({low.Info.Tour.Length} stops)");
        s = new BotStrategy(); s.Think(paths, me, default, false, [], [], 0, new BotParams { StratPull = 1f });
        check(s.Now == BotStrategy.Plan.Centre && s.Stop < 0, "no other bot goes round");
        check(BotStyles.All.Where(b => BotStyles.VersusOnly(b.Id)).Select(b => b.Name).SequenceEqual(new[] { "VANGUARD" }), "VANGUARD alone, of the built-in styles, is left out of the Co-op menus");
    }
}
