using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>The same drawn levels for the brains that are not the search: the policy network (SYNAPSE's file) and NOVA. ECHO and the co-op brain read the game itself: only the real game can check them.</summary>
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
            var (solid, thru) = Tiles(shape, rng); var w = new BotWorld(solid, thru); int many = crowded ? 60 : rng.Next(4);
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
