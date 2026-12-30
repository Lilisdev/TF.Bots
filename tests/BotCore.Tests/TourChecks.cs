using System;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>DRIFT (user, 28/12): the cancelled slide, the wall hyperdash and the way round the level.</summary>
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
        check(BotStyles.All.Where(b => BotStyles.VersusOnly(b.Id)).Select(b => b.Name).SequenceEqual(new[] { "DRIFT" }), "DRIFT alone, of the built-in styles, is left out of the Co-op menus");
        Rules(check);
    }

    /// <summary>User, 30/12: DRIFT never jumps; SWIRL dodges only into a hyperdash, or to catch an arrow. Every move a plan may pick, from drawn places.</summary>
    static void Rules(Action<bool, string> check)
    {
        var w = Room(out var paths, 3); var rng = new Random(30); var arrow = new System.Collections.Generic.List<Vector2>();
        int jumps = 0, drops = 0, moves = 0, plain = 0, hypers = 0, grabs = 0, air = 0, picks = 0;
        for (int n = 0; n < 600; n++)
        {
            bool ground = n % 3 != 0; float x = 20f + rng.Next(280);
            var me = Stand(x); me.Facing = rng.Next(2) * 2 - 1;
            if (!ground) { me.Pos.Y = 60f + rng.Next(140); me.OnGround = false; me.Grace = 0; me.Speed = new Vector2(rng.Next(-15, 16) / 10f, rng.Next(-20, 21) / 10f); }
            else if (n % 2 == 0) me.Pos = new Vector2(20f + rng.Next(40), (BotWorld.H - 4) * 10f - 8f);   // on a jump-through
            var foe = Stand(20f + rng.Next(280)); bool flying = n % 4 == 1; arrow.Clear();
            if (flying) for (int t = 0; t < BotSearch.H + 1; t++) arrow.Add(new Vector2(BotWorld.WrapX(me.Pos.X - 40f + 4f * t), me.Pos.Y));
            foreach (bool drift in new[] { true, false })
            {
                var p = BotStyles.All.Single(b => b.Name == (drift ? "DRIFT" : "SWIRL")).Params; var s = new BotSearch(); BotSearchSetup.Style(p).Apply(s);
                w.T = 0; s.Begin(w, me); s.Paths = paths; s.AddFoe(foe); if (flying) s.AddArrow(arrow, 3u);
                s.Run(false, false, null, 0, new BotMacro(BotMacro.Kind.JumpHeld, 1));
                for (int c = 0; c < s.CandCount; c++)
                {
                    if (!s.Searched[c]) continue;
                    picks++; var m = s.Cands[c]; var a = me; a.Walls = true; bool jump = false, dodge = false, was = false; int since = -1;
                    for (int t = 0; t < BotSearch.H; t++)
                    {
                        var i = m.Input(t); i.JumpPressed = i.Jump && !jump; i.DodgePressed = i.DodgeCheck && !dodge; jump = i.Jump; dodge = i.DodgeCheck;
                        float vy = a.Speed.Y; w.T = t; BotSim.Step(w, ref a, i, out _);
                        if (drift) { if (i.Jump && a.Speed.Y < vy - 1f) jumps++; if (m.What == BotMacro.Kind.Drop && t == 1) { if (a.Pos.Y > me.Pos.Y) drops++; else jumps++; } moves++; continue; }
                        if (a.Dodging && !was) { if (since >= 0) plain++; since = t; }
                        else if (since >= 0 && i.Jump && a.Speed.Y < 0f && !a.Dodging && Math.Abs(a.Speed.X) > BotEval.HyperPx) { hypers++; since = -1; }
                        if (a.Dodging && flying && Math.Abs(arrow[t].X - a.Pos.X) <= 7f && Math.Abs(arrow[t].Y - a.Pos.Y) <= 9f && since >= 0) { grabs++; since = -1; }
                        was = a.Dodging;
                    }
                    if (since >= 0) { plain++; if (!ground) air++; }
                }
            }
        }
        check(jumps == 0 && drops > 0 && moves > 0, $"DRIFT never jumps, and still drops through ledges ({jumps} jumps, {drops} drops in {picks} moves)");
        check(plain == 0 && hypers > 0 && grabs > 0, $"SWIRL: no dodge but a hyperdash or a catch ({plain} plain, {air} of them in the air, {hypers} hyperdashes, {grabs} catches)");
        var free = new BotSearch(); BotSearchSetup.Style(new BotParams { Acrobat = 1f }).Apply(free); w.T = 0; free.Begin(w, Stand(160)); free.AddFoe(Stand(250)); free.Run(false, false, null, 0, null);
        check(Enumerable.Range(0, free.CandCount).Any(c => free.Searched[c] && free.Cands[c].What == BotMacro.Kind.Dodge) && Enumerable.Range(0, free.CandCount).Any(c => free.Searched[c] && free.Cands[c].What == BotMacro.Kind.JumpHeld), "the other bots dodge and jump as before");
    }
}
