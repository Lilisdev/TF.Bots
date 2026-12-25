using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>Levels nobody made: drawn tiles, empty, full, without a floor, with more things than any list holds, archers in a wall or
/// past a border. On each one, every search style must give a plan: no failure, a finite score, a bounded amount of work.</summary>
static partial class AnyMap
{
    internal static readonly string[] Shapes = { "empty", "full", "noise", "dense", "wells", "no floor", "one tile", "jump-throughs", "ordinary" };

    static (bool[] solid, bool[] thru) Tiles(string shape, Random rng)
    {
        const int W = BotWorld.W, H = BotWorld.H; var solid = new bool[W * H]; var thru = new bool[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                int i = y * W + x;
                solid[i] = shape switch
                {
                    "full" => true, "noise" => rng.Next(4) == 0, "dense" => rng.Next(10) < 8, "wells" => x % 4 == 0, "no floor" => y is 5 or 12 && x % 9 < 4,
                    "one tile" => i == 400, "ordinary" => y == 23 || y == 0 || (y % 6 == 0 && x % 11 < 5), _ => false,
                };
                thru[i] = shape == "jump-throughs" ? y % 4 == 3 : shape is "noise" or "ordinary" && rng.Next(20) == 0;
            }
        return (solid, thru);
    }

    static Vector2 Anywhere(Random rng) => new(rng.Next(-12, 333) + (float)rng.NextDouble(), rng.Next(-12, 253) + (float)rng.NextDouble());
    static SimArcher Archer(BotWorld w, Random rng)
    {
        var a = new SimArcher { Pos = Anywhere(rng), Speed = new Vector2(rng.Next(-5, 6), rng.Next(-5, 6)), Facing = rng.Next(2) * 2 - 1, Arrows = rng.Next(7), Dodging = rng.Next(6) == 0, DodgeEnd = rng.Next(12), Aiming = rng.Next(6) == 0 };
        // One archer in three plays by some of the match variants.
        if (rng.Next(3) == 0)
        {
            a.NoDodge = rng.Next(3) == 0; a.FarDodge = rng.Next(3) == 0; a.Heavy = rng.Next(3) == 0; a.Clumsy = rng.Next(3) == 0;
            a.Floors = (sbyte)rng.Next(-1, 2); a.AirJump = (byte)rng.Next(3); if (a.NoDodge && !a.Dodging) a.DodgeCooldown = true;
        }
        a.OnGround = BotSim.Grounded(w, a.Pos); return a;
    }
    static Vector2[] Path(Random rng) { var p = new Vector2[BotBoxes.Horizon]; BotMotion.Constant(Anywhere(rng), new Vector2(rng.Next(-4, 5), rng.Next(-4, 5)), p); return p; }

    /// <summary>One plan on a drawn level; what is wrong with it, or null.</summary>
    static string? Plan(BotSearch s, string shape, Random rng, bool crowded)
    {
        var (solid, thru) = Tiles(shape, rng); var w = new BotWorld(solid, thru) { SeekTurn = rng.Next(4) == 0 ? 2f : 1f, DrillsOn = rng.Next(4) == 0 }; var paths = new BotPaths(solid, thru);
        int many = crowded ? 60 : rng.Next(4);
        for (int k = 0; k < many; k++) w.AddMover(Path(rng), 0f, 0f, rng.Next(0, 60), rng.Next(0, 60), k % 5 == 0);
        for (int k = 0; k < many / 4; k++) w.AddRaft(Path(rng), 0f, 0f, 40f, 5f);
        w.AddFloor((BotWorld.Floor)(1 << rng.Next(3)), rng.Next(-20, 300), rng.Next(300, 360), rng.Next(0, 24) * 10);
        var me = Archer(w, rng);
        s.Begin(w, me); s.Paths = paths; s.Seat = rng.Next(4);
        var kinds = Enum.GetValues<HazardKind>();
        for (int k = 0; k < many * 2; k++) s.Hazards.Add(kinds[rng.Next(kinds.Length)], Path(rng), -7f, -7f, 7f, 7f, (uint)rng.Next(16), rng.Next(30), Anywhere(rng));
        var arrows = Enum.GetValues<ArrowKind>();
        for (int k = 0; k < (crowded ? 7 : rng.Next(4)); k++) s.AddFoe(Archer(w, rng), (BlastKind)rng.Next(3), arrows[rng.Next(arrows.Length)], k % 4);
        for (int k = 0; k < (crowded ? 3 : rng.Next(2)); k++) s.AddAlly(Archer(w, rng));
        for (int k = 0; k < (crowded ? 70 : rng.Next(5)); k++)
        {
            var path = new List<Vector2>(); int long_ = rng.Next(BotSearch.H + 1); var at = Anywhere(rng); var speed = new Vector2(rng.Next(-6, 7), rng.Next(-6, 7));
            for (int t = 0; t < long_; t++) path.Add(at += speed);
            var kind = arrows[rng.Next(arrows.Length)]; int n = s.AddArrow(path, (uint)rng.Next(16), kind);
            s.AddSeekingArrow(n, kind, at, speed, 5f, 3, 0, (uint)rng.Next(16));
            s.AddPickup(Anywhere(rng), k % 2 == 0); s.AddBramble(Anywhere(rng), rng.Next(BotSearch.H), rng.Next(30), new Vector2(5, 5)); s.AddBlast(Anywhere(rng), rng.Next(40), (BlastKind)rng.Next(3));
        }
        s.SetShotBlast((BlastKind)rng.Next(3)); s.SetShotKind(arrows[rng.Next(arrows.Length)]);
        var step = paths.FirstStep(BotPaths.CellOf(me.Pos), BotPaths.CellOf(Anywhere(rng)));
        BotMacro? goTo = step is { } go ? BotPaths.ToMacro(go, me.Pos) : null;
        _ = paths.StepsTo(me.Pos, Anywhere(rng), 20, out _);
        s.Run(rng.Next(2) == 0, rng.Next(2) == 0, null, 0, goTo);
        int searched = 0; for (int c = 0; c < s.CandCount; c++) if (s.Searched[c]) { searched++; if (!float.IsFinite(s.Score[c])) return $"candidate {c} scores {s.Score[c]}"; }
        return searched == 0 ? "no plan at all" : s.Nodes > 200000 ? $"{s.Nodes} nodes" : null;
    }

    internal static List<TfBot.TfBotFile> Shipped()
    {
        var read = new List<TfBot.TfBotFile>(); var a = typeof(AnyMap).Assembly;
        foreach (var n in a.GetManifestResourceNames().Where(n => n.EndsWith(".tfbot")).Order(StringComparer.Ordinal)) { using var from = a.GetManifestResourceStream(n)!; using var to = new System.IO.MemoryStream(); from.CopyTo(to); read.Add(TfBot.TfBotReader.Read(to.ToArray(), n)); }
        return read;
    }

    /// <summary>Per shape, the first thing wrong (empty: nothing).</summary>
    internal static List<string> Run(int each, int seed)
    {
        var wrong = new List<string>();
        // The shipped files as the mod registers them, then each with every special arrow it could be asked to predict.
        var bots = Shipped().Where(b => b.Brain.Kind == TfBot.TfBotReader.SearchKind).ToArray();
        if (bots.Length < 6) wrong.Add($"only {bots.Length} search bots shipped");
        foreach (var bot in bots)
        foreach (bool all in new[] { false, true })
        {
            string name = bot.Name + (all ? " (every arrow)" : "");
            var s = new BotSearch { PlansFromNow = true }; var net = bot.Brain.ValueNet;
            BotSearchSetup.From(new TF.Bots.SearchBotSpec {
                Params = bot.Brain.Params, ValueNet = net != null ? bot.FileBytes[net.File] : null, ValueWeight = net?.Weight ?? 0f, ValueScale = net?.Scale ?? 1f, ValueTopK = net?.TopK ?? 0,
                ValueIncremental = net?.Incremental ?? false, Walls = bot.Brain.Models?.Walls, Blasts = bot.Brain.Models?.Blasts, Specials = bot.Brain.Models?.Specials }).Apply(s);
            if (all) foreach (var k in Enum.GetValues<ArrowKind>()) if (k != ArrowKind.Normal) s.ModelsSpecials |= BotSearch.SpecialBit(k);
            foreach (var shape in Shapes)
                for (int n = 0; n < each; n++)
                {
                    string? bad; try { bad = Plan(s, shape, new Random(seed + n * 7919), n % 3 == 0); } catch (Exception e) { bad = e.GetType().Name + " " + e.Message + " " + e.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
                    if (bad != null) { wrong.Add($"{name}, {shape}, draw {n}: {bad}"); break; }
                }
        }
        return wrong;
    }

    /// <summary>The travel times of a level (BotMapInfo), made on first use in a match.</summary>
    internal static List<string> Maps(int each)
    {
        var wrong = new List<string>();
        foreach (var shape in Shapes)
            for (int n = 0; n < each; n++)
                try { var (solid, thru) = Tiles(shape, new Random(n)); _ = new BotPaths(solid, thru).Info; }
                catch (Exception e) { wrong.Add($"{shape}, draw {n}: {e.GetType().Name} {e.Message}"); break; }
        return wrong;
    }
}
