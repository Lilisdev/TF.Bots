using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests
{

/// <summary>Plans over drawn positions: their time, and a sum of every score to compare two builds of the core.
/// Scenes: "plain" (tiles only: both builds must give the same sum), "blocks" (12 still blocks, as Darkfang), "bolts" (the same, the enemy about to shoot a bolt), then, for
/// this core only, "decor" (24 blocks, 3 spikeballs, 4 orbs, lava, coals, ice). With a number of arrows, that many fly from drawn
/// places toward drawn ones, half of them the enemy's, and each homes as the game's do.</summary>
internal static class Bench
{
    internal static BotWorld Tiles(int seed)
    {
        var solid = new bool[BotWorld.W * BotWorld.H]; var thru = new bool[solid.Length]; var rng = new Random(seed);
        void Put(bool[] into, int x, int y, int w, int h) { for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) into[j * BotWorld.W + i % BotWorld.W] = true; }
        Put(solid, 0, 23, 13, 1); Put(solid, 19, 23, 13, 1); Put(solid, 0, 0, 13, 1); Put(solid, 19, 0, 13, 1);
        for (int k = 0; k < 9; k++) Put(solid, rng.Next(28), 4 + rng.Next(17), 2 + rng.Next(6), 1 + rng.Next(2));
        for (int k = 0; k < 3; k++) Put(thru, rng.Next(28), 5 + rng.Next(15), 3 + rng.Next(3), 1);
        return new BotWorld(solid, thru);
    }

    static Vector2 Free(BotWorld w, Random rng)
    {
        while (true)
        {
            var p = new Vector2(10 + rng.Next(300), 20 + rng.Next(200));
            if (!w.SolidBox(p.X - 4f, p.Y - 6f, p.X + 4f, p.Y + 8f)) return p;
        }
    }

    static SimArcher Draw(BotWorld w, Random rng)
    {
        var a = new SimArcher { Pos = Free(w, rng), Arrows = rng.Next(4), Facing = rng.Next(2) * 2 - 1, Speed = new Vector2(rng.Next(-3, 4) * 0.5f, rng.Next(-6, 6) * 0.5f) };
        a.OnGround = BotSim.Grounded(w, a.Pos); if (a.OnGround) a.Speed.Y = 0f;
        return a;
    }

    static void Setup(BotSearch s, string? net)
    {
        // ORACLE's own network, blended as its file says.
        if (net != null) { using var f = System.IO.File.OpenRead(net); s.Value = new BotValueNet(NeuralNet.Read(f)); s.ValueWeight = 0.5f; s.ValueScale = 5000f; s.ValueTopK = 6; }
        s.ModelsWalls = true; s.Macros = BotMacro.WithAerial(BotMacro.Aerial.None, walls: true); s.ModelsBlasts = s.ScoresBlastKills = true; s.PlansFromNow = true;
        s.ModelsSpecials = BotSearch.SpecialBit(ArrowKind.Drill) | BotSearch.SpecialBit(ArrowKind.Bramble) | BotSearch.SpecialBit(ArrowKind.Laser) | BotSearch.SpecialBit(ArrowKind.Bolt) | BotSearch.SpecialBit(ArrowKind.Feather) | BotSearch.SpecialBit(ArrowKind.Prism);
    }

#if BEFORE
    static void Block(BotWorld w, Vector2 at, float width, float height) => w.AddStill(at.X, at.Y, at.X + width, at.Y + height);
#else
    static void Block(BotWorld w, Vector2 at, float width, float height)
    {
        Span<Vector2> path = stackalloc Vector2[BotBoxes.Horizon]; path.Fill(at);
        w.AddMover(path, 0f, 0f, width, height);
    }

    static void Decor(BotWorld w, BotHazards h, Random rng)
    {
        Span<Vector2> path = stackalloc Vector2[BotBoxes.Horizon];
        for (int k = 0; k < 3; k++) { BotMotion.Spikeball(new Vector2(60 + 100 * k, 110), 40f, (float)rng.NextDouble(), 1f, k % 2 * 2 - 1, path); h.Add(HazardKind.Deadly, path, -7f, -7f, 7f, 7f); }
        for (int k = 0; k < 4; k++) { path.Fill(new Vector2(50 + 70 * k, 40)); h.Add(HazardKind.Orb, path, -6f, -4f, 6f, 4f); }
        path.Fill(new Vector2(0f, 228f)); h.Add(HazardKind.LavaBelow, path, 0f, 0f, 320f, 12f);
    }
#endif

    /// <summary>Arrows at any time of their flight, one in two shot by the enemy (it cannot home to him), the others by nobody left.</summary>
    static void Fly(BotSearch s, BotWorld w, in SimArcher me, in SimArcher foe, int arrows, Random rng, List<Vector2> path)
    {
        for (int k = 0; k < arrows; k++)
        {
            var from = Free(w, rng); var to = (k % 4 < 3 ? me.Pos : foe.Pos) + new Vector2(rng.Next(-60, 61), rng.Next(-60, 61));
            var d = to - from; float far = Math.Max(1f, d.Length()), counter = rng.Next(26); var speed = d * (4f / far); int flown = 25 - (int)counter;
            path.Clear(); var at = from; var v = speed; float c = counter;
            while (path.Count < BotSearch.H && BotSim.ArrowStep(w, ref at, ref v, ref c)) path.Add(at);
            uint who = k % 2 == 0 ? 1u : 3u;
            int index = s.AddArrow(path, who);
            s.AddSeekingArrow(index, ArrowKind.Normal, from, speed, counter, flown, 0, who);
        }
    }

    /// <summary>Milliseconds a plan for each round, and the sum.</summary>
    internal static void Run(string scene, int plans, int rounds, string? net = null, int arrows = -1)
    {
        var s = new BotSearch(); Setup(s, net);
        var worlds = new List<BotWorld>(); var maps = new List<int>();
        for (int k = 0; k < 6; k++)
        {
            var w = Tiles(k + 1); var rng = new Random(100 + k);
            if (scene != "plain") for (int b = 0; b < (scene == "decor" ? 24 : 12); b++) Block(w, new Vector2(10 + rng.Next(28) * 10, 30 + rng.Next(18) * 10), 20f, 20f);
#if !BEFORE
            if (scene == "decor") { w.AddFloor(BotWorld.Floor.Coals, 0f, 60f, 230f); w.AddFloor(BotWorld.Floor.Ice, 200f, 320f, 230f); }
#endif
            worlds.Add(w);
        }
        Counter asked = new(false), spent = new(true);
        for (int r = 0; r < rounds; r++)
        {
            long did = 0, took = 0;
            var rng = new Random(7); ulong sum = 1469598103934665603UL; long nodes = 0, bytes = 0; double ms = 0;
            var path = new List<Vector2>();
            for (int p = 0; p < plans; p++)
            {
                var w = worlds[p % worlds.Count]; w.T = 0;
                var me = Draw(w, rng); var foe = Draw(w, rng); var from = Free(w, rng); int dir = rng.Next(8);
                long held = GC.GetAllocatedBytesForCurrentThread(), did0 = asked.Read(), took0 = spent.Read(), t0 = Stopwatch.GetTimestamp();
                s.Begin(w, me);
#if !BEFORE
                if (scene == "decor") Decor(w, s.Hazards, rng);
#endif
                s.AddFoe(foe, shotKind: scene == "bolts" ? ArrowKind.Bolt : ArrowKind.Normal);
                if (arrows >= 0) Fly(s, w, me, foe, arrows, rng, path);
                else
                {
                path.Clear(); var at = from; var speed = new Vector2(MathF.Cos(dir * MathF.PI / 4f) * 4f, MathF.Sin(dir * MathF.PI / 4f) * 4f); float counter = 25f;
                while (path.Count < BotSearch.H && BotSim.ArrowStep(w, ref at, ref speed, ref counter)) path.Add(at);
                s.AddArrow(path, 3u);
                }
                s.Run(false, false, null, 0, null);
                ms += Stopwatch.GetElapsedTime(t0).TotalMilliseconds; did += asked.Read() - did0; took += spent.Read() - took0; nodes += s.Nodes; bytes += GC.GetAllocatedBytesForCurrentThread() - held;
                for (int c = 0; c < s.CandCount; c++) sum = (sum ^ (uint)BitConverter.SingleToInt32Bits(s.Searched[c] ? s.Score[c] : 0f)) * 1099511628211UL;
            }
            Console.WriteLine(FormattableString.Invariant($"bench {scene} round {r}: {ms / plans:0.0000} ms a plan, {nodes / plans} nodes, {bytes} bytes allocated, {plans} plans, sum {sum:x16}{(asked.Works ? $", {did / plans} instructions, {took / plans} cycles" : "")}"));
        }
    }

#if BEFORE || ALONE
    static int Main(string[] args)
    {
#if DRAWS
        if (args[0] == "draws") return Draws.Go(args);
#endif
        return Go(args);
    }
#endif
    /// <summary>bench SCENE PLANS ROUNDS [NETWORK.hfnn or -] [ARROWS]</summary>
    internal static int Go(string[] args) { Run(args[1], int.Parse(args[2]), int.Parse(args[3]), args.Length > 4 && args[4] != "-" ? args[4] : null, args.Length > 5 ? int.Parse(args[5]) : -1); return 0; }
}
}

#if BEFORE
namespace TF.Bots.Core
{
    /// <summary>A still block in the core before BotBoxes.</summary>
    internal sealed partial class BotWorld
    {
        internal void AddStill(float l, float t, float r, float b)
        {
            if (moverCount >= MaxMovers) return;
            // One line of floats or a table of four columns, by the version: the same bytes.
            var still = new float[Horizon * 4]; for (int k = 0; k < still.Length; k += 4) { still[k] = l; still[k + 1] = t; still[k + 2] = r; still[k + 3] = b; }
            System.Buffer.BlockCopy(still, 0, moverBox, moverCount * Horizon * 16, Horizon * 16);
            moverCount++;
        }
    }
}
#endif
