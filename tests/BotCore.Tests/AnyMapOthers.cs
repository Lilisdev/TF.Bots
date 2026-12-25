using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>The same drawn levels for the brains that are not the search: the policy network (SYNAPSE's file), ECHO past its reading of the
/// game, and NOVA. That reading, and the co-op brain, only the real game can check.</summary>
static partial class AnyMap
{
    static List<string> Each(string who, int each, int seed, Func<string, Random, bool, string?> play)
    {
        var wrong = new List<string>();
        foreach (var shape in Shapes)
            for (int n = 0; n < each; n++)
            {
                string? bad; try { bad = play(shape, new Random(seed + n * 7919), n % 3 == 0); } catch (Exception e) { bad = e.GetType().Name + " " + e.Message + " " + e.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
                if (bad != null) { wrong.Add($"{who}, {shape}, draw {n}: {bad}"); break; }
            }
        return wrong;
    }

    internal static List<string> Neural(int each, int seed)
    {
        var bot = Shipped().Single(b => b.Brain.Kind == TfBot.TfBotReader.NeuralKind);
        var brain = new NeuralBrain(NeuralNet.Read(new System.IO.MemoryStream(bot.FileBytes[bot.Brain.PolicyNet!]))); var s = new NeuralScene();
        return Each("network", each, seed, (shape, rng, crowded) =>
        {
            var (solid, thru) = Tiles(shape, rng); var w = new BotWorld(solid, thru) { SeekTurn = rng.Next(4) == 0 ? 2f : 1f, DrillsOn = rng.Next(4) == 0 }; int many = crowded ? 60 : rng.Next(4);
            for (int k = 0; k < many; k++) w.AddMover(Path(rng), 0f, 0f, rng.Next(0, 60), rng.Next(0, 60));
            s.Clear(); s.World = w; s.Paths = new BotPaths(solid, thru); s.Me = Archer(w, rng); s.RoundTime = (float)rng.NextDouble();
            for (int k = 0; k < (crowded ? 9 : rng.Next(4)); k++) s.AddFoe(Archer(w, rng));
            for (int k = 0; k < (crowded ? 70 : rng.Next(5)); k++)
                s.Arrows.Add(new NeuralArrow { Pos = Anywhere(rng), Speed = new Vector2(rng.Next(-6, 7), rng.Next(-6, 7)), Counter = rng.Next(30), Flying = rng.Next(2) == 0, HurtsMe = rng.Next(2) == 0, HurtsFoes = (uint)rng.Next(8) });
            for (int k = rng.Next(6); k > 0; k--) s.Pending.Add(new SimInput { MoveX = rng.Next(-1, 2), Jump = rng.Next(2) == 0 });
            var h = new BotHazards(); var kinds = Enum.GetValues<HazardKind>();
            for (int k = crowded ? 60 : rng.Next(4); k > 0; k--) h.Add(kinds[rng.Next(kinds.Length)], Path(rng), -7f, -7f, 7f, 7f, 0, rng.Next(3) == 0 ? 14 : 0, Anywhere(rng));
            if (rng.Next(4) == 0) { h.GhostTarget = 0; h.GhostAt = Anywhere(rng); h.GhostPush = 0.1f; h.GhostMax = 2f; }
            s.Hazards = h; s.Seat = 0;
            brain.Reset(); brain.Played(brain.Decide(s)); brain.Decide(s);
            foreach (float v in brain.LastObservation) if (!float.IsFinite(v)) return "sees " + v;
            foreach (float v in brain.LastLogits) if (!float.IsFinite(v)) return "answers " + v;
            return NeuralGuard.Steps > NeuralGuard.MaxSteps + BotBoxes.Horizon ? NeuralGuard.Steps + " steps" : null;
        });
    }

    /// <summary>A network of ECHO's shape with drawn weights: ECHO's own is not shipped ("anymap N FILE.hfnn" takes it).</summary>
    internal static NeuralNet EchoNet(int seed)
    {
        int[] sizes = { EchoMind.Inputs, 32, 16, EchoMind.Outputs }; int n = 0; for (int l = 0; l + 1 < sizes.Length; l++) n += sizes[l] * sizes[l + 1] + sizes[l + 1];
        var rng = new Random(seed); var p = new float[n]; for (int i = 0; i < n; i++) p[i] = (rng.NextSingle() - 0.5f) * 0.6f;
        return new NeuralNet(sizes, p, EchoMind.Repeat);
    }

    internal static List<string> Echo(int each, int seed, NeuralNet? own = null)
    {
        var mind = new EchoMind(own ?? EchoNet(1)); mind.Begin(seed); var s = new NeuralScene(); var arrows = Enum.GetValues<ArrowKind>(); var kinds = Enum.GetValues<HazardKind>();
        return Each("ECHO", each, seed, (shape, rng, crowded) =>
        {
            var (solid, thru) = Tiles(shape, rng); var w = new BotWorld(solid, thru) { SeekTurn = rng.Next(4) == 0 ? 2f : 1f, DrillsOn = rng.Next(4) == 0 };
            for (int k = crowded ? 60 : rng.Next(4); k > 0; k--) w.AddMover(Path(rng), 0f, 0f, rng.Next(0, 60), rng.Next(0, 60));
            var h = new BotHazards(); for (int k = crowded ? 60 : rng.Next(4); k > 0; k--) h.Add(kinds[rng.Next(kinds.Length)], Path(rng), -7f, -7f, 7f, 7f, 0, rng.Next(3) == 0 ? 14 : 0, Anywhere(rng));
            Vector2? Lying() => rng.Next(3) == 0 ? null : Anywhere(rng);
            mind.Reset();
            for (int d = 0; d < 4; d++)
            {
                var me = Archer(w, rng);
                mind.Arrows.Clear(); mind.Bombs.Clear(); mind.Brambles.Clear();
                for (int k = crowded ? 70 : rng.Next(5); k > 0; k--)
                {
                    mind.Arrows.Add(new ValueArrow { Pos = Anywhere(rng), Vel = new Vector2(rng.Next(-6, 7), rng.Next(-6, 7)), HurtsMe = rng.Next(2) == 0, HurtsFoe = rng.Next(2) == 0, Kind = arrows[rng.Next(arrows.Length)], Fuse = rng.Next(-1, 60) });
                    mind.Bombs.Add(new ValueHazard { Pos = Anywhere(rng), Frames = rng.Next(60) }); mind.Brambles.Add(new ValueHazard { Pos = Anywhere(rng), Frames = rng.Next(60) });
                }
                s.Clear(); s.World = w; s.Me = me; s.Hazards = h; s.Seat = 0;
                mind.See(w, me, arrows[rng.Next(arrows.Length)], Lying(), Archer(w, rng), arrows[rng.Next(arrows.Length)], Lying());
                var b = mind.Decide(s, me.Aiming, out _);
                foreach (float v in mind.Seen) if (!float.IsFinite(v)) return "sees " + v;
                foreach (float v in mind.Said) if (!float.IsFinite(v)) return "answers " + v;
                if (Math.Abs(b.MoveX) > 1 || Math.Abs(b.MoveY) > 1 || !float.IsFinite(b.Aim.X + b.Aim.Y)) return $"plays {b.MoveX},{b.MoveY} aim {b.Aim}";
                if (NeuralGuard.Steps > NeuralGuard.MaxSteps + BotBoxes.Horizon) return NeuralGuard.Steps + " steps";
            }
            return null;
        });
    }

    internal static List<string> Nova(int each, int seed) => Each("NOVA", each, seed, (shape, rng, crowded) =>
    {
        var logic = new NovaLogic(rng.Next(4)); var w = logic.world; var (solid, _) = Tiles(shape, rng);
        for (int x = 0; x < NovaWorld.Columns; x++) for (int y = 0; y < NovaWorld.Rows; y++) { w.Solid[x, y] = solid[y * NovaWorld.Columns + x]; w.Deadly[x, y] = rng.Next(crowded ? 3 : 40) == 0; }
        var kinds = Enum.GetValues<ArrowKind>();
        for (int k = 0; k < (crowded ? 70 : rng.Next(5)); k++) w.AddThreat(kinds[rng.Next(kinds.Length)], Anywhere(rng), new Vector2(rng.Next(-6, 7), rng.Next(-6, 7)));
        for (int k = 0; k < (crowded ? 9 : rng.Next(3)); k++) { w.Enemies.Add(Anywhere(rng)); if (k % 2 == 0) w.ArmedEnemies.Add(Anywhere(rng)); w.LooseArrows.Add(Anywhere(rng)); }
        for (int t = 0; t < 8; t++)
        {
            var b = logic.Next(new NovaArcher(Anywhere(rng), new Vector2(rng.Next(-5, 6), rng.Next(-5, 6)), rng.Next(2) == 0, rng.Next(6) == 0, rng.Next(12), rng.Next(2) == 0, rng.Next(5)));
            if (Math.Abs(b.MoveX) > 1 || Math.Abs(b.MoveY) > 1) return $"moves {b.MoveX},{b.MoveY}";
        }
        return null;
    });
}
