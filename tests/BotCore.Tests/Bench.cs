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

    static List<BotWorld> Worlds(string scene)
    {
        var worlds = new List<BotWorld>();
        for (int k = 0; k < 6; k++)
        {
            var w = Tiles(k + 1); var rng = new Random(100 + k);
            if (scene != "plain") for (int b = 0; b < (scene == "decor" ? 24 : 12); b++) Block(w, new Vector2(10 + rng.Next(28) * 10, 30 + rng.Next(18) * 10), 20f, 20f);
#if !BEFORE
            if (scene == "decor") { w.AddFloor(BotWorld.Floor.Coals, 0f, 60f, 230f); w.AddFloor(BotWorld.Floor.Ice, 200f, 320f, 230f); }
#endif
            worlds.Add(w);
        }
        return worlds;
    }

    /// <summary>Two builds of this program in one process, each in a load context of its own, asked for the same drawn plan one just after the
    /// other, the first one in turn: what the machine does meanwhile falls on both. A plan's time is its best over the passes kept.
    /// versus A.dll B.dll SCENE ARROWS PLANS PASSES SEED NETWORK.hfnn</summary>
    static int Versus(string[] args)
    {
        string scene = args[3]; int arrows = int.Parse(args[4]), plans = int.Parse(args[5]), passes = int.Parse(args[6]), seed = int.Parse(args[7]); const int Warm = 3;
        var ask = new Func<int, long[]>[2];
        for (int v = 0; v < 2; v++)
        {
            var own = new System.Runtime.Loader.AssemblyLoadContext("v" + v).LoadFromAssemblyPath(System.IO.Path.GetFullPath(args[1 + v]));
            ask[v] = (Func<int, long[]>)own.GetType("BotCore.Tests.Bench")!.GetMethod("Open", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!.Invoke(null, [scene, args[8], arrows, seed])!;
        }
        var best = new long[2][]; var sums = new ulong[2];
        for (int v = 0; v < 2; v++) { best[v] = new long[plans]; Array.Fill(best[v], long.MaxValue); }
        for (int pass = 0; pass < Warm + passes; pass++)
        {
            var now = new ulong[] { 1469598103934665603UL, 1469598103934665603UL };
            for (int p = 0; p < plans; p++)
                for (int n = 0; n < 2; n++)
                {
                    int v = (p + pass + n) & 1; var got = ask[v](p);
                    if (pass >= Warm) best[v][p] = Math.Min(best[v][p], got[0]);
                    now[v] = (now[v] ^ (ulong)got[1]) * 1099511628211UL;
                }
            for (int v = 0; v < 2; v++) { if (pass > 0 && now[v] != sums[v]) throw new InvalidOperationException("a pass made other plans"); sums[v] = now[v]; }
        }
        double a = 0, b = 0; for (int p = 0; p < plans; p++) { a += best[0][p]; b += best[1][p]; }
        double ms = 1000.0 / Stopwatch.Frequency / plans;
        Console.WriteLine(FormattableString.Invariant($"versus {scene} {arrows} seed {seed}: {a * ms:0.0000} {b * ms:0.0000} ms a plan, ratio {b / a:0.0000}, sums {sums[0]:x16} {sums[1]:x16}"));
        return 0;
    }

    /// <summary>One side of <see cref="Versus"/>: plan p, always the same; its ticks and the sum of its scores.</summary>
    static Func<int, long[]> Open(string scene, string net, int arrows, int seed)
    {
        var s = new BotSearch(); Setup(s, net); var worlds = Worlds(scene); var path = new List<Vector2>();
        return p =>
        {
            var rng = new Random(seed * 100003 + p); var w = worlds[p % worlds.Count]; w.T = 0;
            var me = Draw(w, rng); var foe = Draw(w, rng); var from = Free(w, rng); int dir = rng.Next(8);
            long t0 = Stopwatch.GetTimestamp();
            Ask(s, w, me, foe, from, dir, scene, arrows, rng, path);
            long took = Stopwatch.GetTimestamp() - t0; ulong sum = 1469598103934665603UL;
            for (int c = 0; c < s.CandCount; c++) sum = (sum ^ (uint)BitConverter.SingleToInt32Bits(s.Searched[c] ? s.Score[c] : 0f)) * 1099511628211UL;
            return [took, (long)sum];
        };
    }

    static void Ask(BotSearch s, BotWorld w, in SimArcher me, in SimArcher foe, Vector2 from, int dir, string scene, int arrows, Random rng, List<Vector2> path)
    {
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
    }

    /// <summary>Milliseconds a plan for each round, and the sum.</summary>
    internal static void Run(string scene, int plans, int rounds, string? net = null, int arrows = -1)
    {
        var s = new BotSearch(); Setup(s, net); var worlds = Worlds(scene);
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
                Ask(s, w, me, foe, from, dir, scene, arrows, rng, path);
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
#if !BEFORE
    /// <summary>What SYNAPSE is told of drawn positions with arrows, every input bit for bit: a build of the core gives its inputs as another
    /// does, or not ("sees POSITIONS SEED"). <paramref name="change"/>: something done to each position first.</summary>
    internal static ulong Sees(int positions, int seed, Action<NeuralScene>? change = null)
    {
        var all = new List<TfBot.TfBotFile>(); var a = typeof(Bench).Assembly;
        foreach (var n in a.GetManifestResourceNames()) if (n.EndsWith(".tfbot")) { using var from = a.GetManifestResourceStream(n)!; using var to = new System.IO.MemoryStream(); from.CopyTo(to); all.Add(TfBot.TfBotReader.Read(to.ToArray())); }
        var bot = all.Find(b => b.Brain.Kind == TfBot.TfBotReader.NeuralKind)!;
        var brain = new NeuralBrain(NeuralNet.Read(new System.IO.MemoryStream(bot.FileBytes[bot.Brain.PolicyNet!]))); var s = new NeuralScene(); ulong sum = 1469598103934665603UL;
        var worlds = Worlds("plain");
        for (int p = 0; p < positions; p++)
        {
            var rng = new Random(seed * 100003 + p); var w = worlds[p % worlds.Count]; w.T = 0; s.Clear(); s.World = w;
            s.Me = Draw(w, rng); if (rng.Next(3) == 0) { s.Me.Dodging = s.Me.DodgeCooldown = true; s.Me.DodgeEnd = rng.Next(20); }
            for (int k = 1 + rng.Next(3); k > 0; k--) s.AddFoe(Draw(w, rng));
            for (int k = rng.Next(6); k > 0; k--)
            {
                var at = Free(w, rng); var d = (rng.Next(3) == 0 ? s.Foes[0].Pos : s.Me.Pos) + new Vector2(rng.Next(-20, 21), rng.Next(-20, 21)) - at; float far = Math.Max(1f, d.Length());
                s.Arrows.Add(new NeuralArrow { Pos = at, Speed = d * (4f / far), Counter = rng.Next(26), Flying = rng.Next(5) > 0, HurtsMe = true, HurtsFoes = (uint)rng.Next(8) });
            }
            for (int k = rng.Next(4); k > 0; k--) s.Pending.Add(new SimInput { MoveX = rng.Next(-1, 2), Jump = rng.Next(2) == 0 });
            change?.Invoke(s);
            brain.Reset(); brain.Decide(s);
            foreach (float v in brain.LastObservation) sum = (sum ^ (uint)BitConverter.SingleToInt32Bits(v)) * 1099511628211UL;
        }
        return sum;
    }
#endif

    /// <summary>bench SCENE PLANS ROUNDS [NETWORK.hfnn or -] [ARROWS]</summary>
    internal static int Go(string[] args) { if (args[0] == "versus") return Versus(args); if (args[0] == "sees") { Console.WriteLine($"sees {args[1]} seed {args[2]}: {Sees(int.Parse(args[1]), int.Parse(args[2])):x16}"); return 0; } Run(args[1], int.Parse(args[2]), int.Parse(args[3]), args.Length > 4 && args[4] != "-" ? args[4] : null, args.Length > 5 ? int.Parse(args[5]) : -1); return 0; }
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
