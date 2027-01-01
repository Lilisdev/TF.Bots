using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Shared analysis: a whole programmed way to a goal (an item, or a standing cell), as the buttons of
/// every frame. BotRoutes gives the first script and a time read from tables; here the scripts are chained and
/// played to the end in the model from the archer's exact state, so the length is the one really simulated.
/// It decides nothing. Tiles only: enemies, arrows and moving blocks are not seen.</summary>
internal sealed class BotPlan
{
    internal const int MaxFrames = 300, MaxScripts = 16;
    /// <summary>Buttons and the archer's place after each frame.</summary>
    internal readonly List<SimInput> Buttons = new();
    internal readonly List<Vector2> Path = new();
    /// <summary>It got there in the model; otherwise the plan stops where it was lost.</summary>
    internal bool Arrives;
    /// <summary>What the tables announced at the start (BotRoutes.Far: no way).</summary>
    internal int Announced = BotRoutes.Far;
    internal int Frames => Buttons.Count;

    /// <summary>An item to touch: <paramref name="to"/> from BotRoutes.To. A cell to stand on: BotRoutes.ToCell and
    /// <paramref name="goal"/> = <see cref="NoItem"/>.</summary>
    internal static BotPlan Make(BotRoutes routes, BotWorld world, in SimArcher archer, Vector2 goal, bool chest, int[] to)
    {
        var plan = new BotPlan(); var a = archer; a.Walls = true; bool pj = false, pd = false, centred = false;
        for (int n = 0; n < MaxScripts && plan.Frames < MaxFrames; n++)
        {
            int here = a.OnGround && !a.Dodging ? routes.At(a.Pos) : -1;
            if (BotRoutes.Touching(a.Pos, goal, chest) && !(chest && a.Dodging) || here >= 0 && to[here] == 0) { plan.Arrives = true; if (n == 0) plan.Announced = 0; return plan; }
            // The script that gets there soonest, touching the goal or landing on a cell nearer to it than this one:
            // the tables count from the middle of a cell, so a cell's own time is no progress.
            int limit = here >= 0 ? to[here] : BotRoutes.Far, best = BotRoutes.Far, script = -1, stop = 0;
            for (int k = 0; k < BotRoutes.ScriptCount; k++)
            {
                var b = a; bool j = pj, d = pd;
                for (int t = 0; t < 60 && t + 1 < best; t++)
                {
                    BotSim.Step(world, ref b, BotRoutes.ButtonsOf(k, t, ref j, ref d), out _);
                    int cell = b.OnGround && !b.Dodging ? routes.At(b.Pos) : -1;
                    int f = BotRoutes.Touching(b.Pos, goal, chest) && !(chest && b.Dodging) ? t + 1 : cell >= 0 && to[cell] < limit ? t + 1 + to[cell] : BotRoutes.Far;
                    if (f < best) { best = f; script = k; stop = t + 1; }
                }
            }
            if (n == 0) plan.Announced = Math.Min(best, limit);
            // Or first the middle of this cell, at rest and with the dodge back: from there the tables hold.
            if (here >= 0 && !centred && limit < BotRoutes.Far)
            {
                var b = a; int used = 0; var middle = BotPaths.Centre(routes.Cells[here]).X;
                while (used < 45 && routes.At(b.Pos) == here && !Rested(b, middle)) { BotSim.Step(world, ref b, Toward(b, middle), out _); used++; }
                if (used > 0 && Rested(b, middle) && routes.At(b.Pos) == here && used + limit < best)
                {
                    for (int t = 0; t < used; t++) plan.Play(world, ref a, Toward(a, middle));
                    pj = pd = false; centred = true; continue;
                }
            }
            if (script < 0) return plan;
            for (int t = 0; t < stop && plan.Frames < MaxFrames; t++) plan.Play(world, ref a, BotRoutes.ButtonsOf(script, t, ref pj, ref pd));
            centred = false;
        }
        return plan;
    }

    static bool Rested(in SimArcher a, float x) => a.OnGround && !a.Dodging && !a.DodgeCooldown && Math.Abs(a.Speed.X) < 0.01f && Math.Abs(BotWorld.Delta(x - a.Pos.X, BotWorld.Width)) < 1.5f;

    /// <summary>Walks to this column and stops there (it lets go in time: 0.2 px a frame of friction).</summary>
    static SimInput Toward(in SimArcher a, float x)
    {
        float d = BotWorld.Delta(x - a.Pos.X, BotWorld.Width), slide = a.Speed.X * Math.Abs(a.Speed.X) / 0.4f, left = d - slide;
        return new SimInput { MoveX = Math.Abs(left) < 0.8f ? 0 : Math.Sign(left) };
    }

    /// <summary>For a cell goal: a place nothing touches.</summary>
    internal static readonly Vector2 NoItem = new(float.NaN, float.NaN);

    void Play(BotWorld w, ref SimArcher a, in SimInput i) { BotSim.Step(w, ref a, i, out _); Buttons.Add(i); Path.Add(a.Pos); }
}
