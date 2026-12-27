using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>What the graph of a level's moves (BotPlatform) costs while it is being made: the mod makes 2,000 simulated frames of it at
/// each plan, on the game's thread, until it is whole.</summary>
static partial class AnyMap
{
    /// <summary>The graph made share by share on other threads, as the mod does for several bots: whole at the frame the count says and the same,
    /// however the threads go.</summary>
    internal static void NavChecks(Action<bool, string> check)
    {
        var (solid, thru) = Tiles("ordinary", new Random(5)); var w = new BotWorld(solid, thru); var paths = new BotPaths(solid, thru);
        var alone = new BotPlatform(w, paths); int shares = 0; while (!alone.Complete) { alone.BuildSome(BotPlatform.StepsAPlan); shares++; }
        var cells = new List<Point>(); for (int y = 1; y < BotWorld.H; y++) for (int x = 0; x < BotWorld.W; x++) if (paths.Stand(x, y)) cells.Add(new Point(x, y));
        const int bots = 3; int due = (shares + bots - 1) / bots, frame = 0; bool together = true;
        var g = new BotPlatform(new BotWorld(solid, thru), new BotPaths(solid, thru));
        for (; frame < 5000; frame++)
        {
            var tasks = new List<System.Threading.Tasks.Task>(); int said = 0;
            for (int b = 0; b < bots; b++) if (g.Ready(frame)) said++; else { g.Owe(); tasks.Add(System.Threading.Tasks.Task.Run(g.Make)); }
            if (said is not (0 or bots)) together = false;
            if (said > 0) break;
            // The last frames' shares are left under way: Ready is what waits for them.
            if (frame % 2 == 0) System.Threading.Tasks.Task.WaitAll(tasks.ToArray());
        }
        check(frame == due, $"nav: whole at frame {frame} for {shares} shares and {bots} bots ({due} expected), whatever the threads do");
        // Without any thread: what is owed is made by the next frame's look, and only by it.
        var late = new BotPlatform(new BotWorld(solid, thru), new BotPaths(solid, thru)); for (int k = 1; k < shares; k++) late.Owe();
        bool before = late.Ready(1); late.Owe(); bool same = late.Ready(1), next = late.Ready(2);
        check(!before && next, "nav: shares owed that no thread made are made at the next look");
        check(!same, "nav: a share asked for in this frame answers in the next one only");
        check(together, "nav: every bot of a frame gets the same answer");
        static string Line(BotPlatform p, Point c) => string.Join(" ", p.EdgesOf(c).Select(e => $"{e.To.X},{e.To.Y}:{Convert.ToHexString(e.Plan.Acts)}"));
        check(cells.All(c => Line(alone, c) == Line(g, c)), $"nav: the same graph as made at once ({cells.Count} cells, {cells.Sum(c => alone.EdgesOf(c).Count)} moves)");
    }

    /// <summary>"nav LEVELS SEED": drawn "ordinary" levels, one made before the clock counts. Beside it, a whole plan of ORACLE and of SHIMMER on
    /// the same levels, on the same machine: only the ratio means something elsewhere.</summary>
    internal static void NavCost(int levels, int seed)
    {
        var bots = new[] { "ORACLE", "SHIMMER" }.Select(n => (Name: n, Bot: Shipped().Single(b => b.Name == n))).ToArray();
        var calls = new List<double>(); var made = new List<int>(); var first = new List<double>(); var plans = bots.Select(_ => new List<double>()).ToArray();
        for (int k = -1; k < levels; k++)
        {
            var rng = new Random(seed * 1009 + k + 1); var (solid, thru) = Tiles("ordinary", rng); var w = new BotWorld(solid, thru); var paths = new BotPaths(solid, thru);
            var cells = new List<Point>(); for (int y = 1; y < BotWorld.H; y++) for (int x = 0; x < BotWorld.W; x++) if (paths.Stand(x, y)) cells.Add(new Point(x, y));
            if (cells.Count < 2) continue;
            SimArcher At() => new() { Pos = BotPaths.Centre(cells[rng.Next(cells.Count)]), OnGround = true, Grace = BotSim.JumpGrace, Facing = 1, Arrows = 3, Walls = true };
            var graph = new BotPlatform(w, paths); var me = At(); var goal = At().Pos; int n = 0; var here = new List<double>();
            while (!graph.Complete && n < 5000)
            {
                long from = Stopwatch.GetTimestamp(); graph.BuildSome(2000); here.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds); n++;
            }
            long then = Stopwatch.GetTimestamp(); graph.NavMacro(me, goal, 2000); double after = Stopwatch.GetElapsedTime(then).TotalMilliseconds;
            for (int b = 0; b < bots.Length; b++)
            {
                var s = new BotSearch { PlansFromNow = true }; Setup(bots[b].Bot).Apply(s);
                for (int p = 0; p < 40; p++)
                {
                    w.T = 0; s.Begin(w, At()); s.Paths = paths; s.AddFoe(At());
                    long at = Stopwatch.GetTimestamp(); s.Run(false, false, null, 0, null); double ms = Stopwatch.GetElapsedTime(at).TotalMilliseconds;
                    if (k >= 0 && p >= 10) plans[b].Add(ms);
                }
            }
            if (k < 0) continue;
            calls.AddRange(here); made.Add(n); first.Add(after);
            Console.WriteLine(FormattableString.Invariant($"level {k}: {cells.Count} standing cells, whole after {n} plans, {here.Sum():0.0} ms in all; the first answer then {after:0.00} ms"));
        }
        static double At100(List<double> v, double q) { var o = v.Order().ToArray(); return o.Length == 0 ? double.NaN : o[(int)(q * (o.Length - 1))]; }
        Console.WriteLine(FormattableString.Invariant($"nav: whole after {made.Min()} to {made.Max()} plans, median {made.Order().ElementAt(made.Count / 2)}; a plan's share {At100(calls, .5):0.00} ms, 99 % {At100(calls, .99):0.00}, worst {calls.Max():0.00}; first answer {At100(first, .5):0.00} ms, worst {first.Max():0.00}"));
        for (int b = 0; b < bots.Length; b++) Console.WriteLine(FormattableString.Invariant($"{bots[b].Name}: a plan {At100(plans[b], .5):0.00} ms, 99 % {At100(plans[b], .99):0.00}; the graph's share is {At100(calls, .5) / At100(plans[b], .5):0.0} times that"));
    }
}
