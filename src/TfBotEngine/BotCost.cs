using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace TF.Bots.Core;

/// <summary>Whether a bot thinks too long for this device, from the time of its decisions (docs/speed.md, "The warning").</summary>
internal sealed class BotCost
{
    /// <summary>Milliseconds a decision may take. A picture lasts 16.7. Between what is known: ORACLE takes 0.3 to 0.6 on a PC, and took 4 to 13 on
    /// a phone where the game then fell to 11 pictures a second.</summary>
    internal const double Limit = 3;
    /// <summary>Slow is said late: .NET's code is many times slower until it is compiled for good. Fast is said at once.</summary>
    internal const double SettleMs = 3000;
    internal const int Few = 20, Enough = 60;

    readonly double[] last = new double[Few], sorted = new double[Few];
    int count; double began = double.NaN;
    /// <summary>null: not known yet.</summary>
    internal bool? Slow { get; private set; }
    /// <summary>The median of the last <see cref="Few"/> decisions.</summary>
    internal double Usual { get; private set; }
    /// <summary>Search nodes a second this device gives that bot on a core of its own, with room left (<see cref="Share"/>): from the trial's plans,
    /// once known (user, 1/1: « la machine doit être testée en avance pour pouvoir fournir ce calcul »); 0: not known, or not a search.</summary>
    internal double NodesHere { get; private set; }
    internal const double Share = 0.75;
    readonly double[] nodes = new double[Few];

    /// <summary>One more decision, which took <paramref name="ms"/>, over at <paramref name="now"/> (milliseconds of any clock).</summary>
    internal void Add(double ms, double now, int searched = 0)
    {
        if (Slow != null) return;
        if (double.IsNaN(began)) began = now;
        nodes[count % Few] = searched;
        last[count++ % Few] = ms;
        if (count < Few) return;
        last.CopyTo(sorted, 0); Array.Sort(sorted); Usual = sorted[Few / 2];
        if (Usual <= Limit) Slow = false;
        else if (count >= Enough && now - began >= SettleMs) Slow = true;
        if (Slow != null && Usual > 0) { var n = (double[])nodes.Clone(); Array.Sort(n); NodesHere = n[Few / 2] / Usual * 1000 * Share; }
    }
}

/// <summary>Plans of a search bot on made-up moments, for their time only: a few platforms, an enemy, an arrow in flight. No game, nothing kept.</summary>
internal sealed class BotTrial
{
    readonly BotSearch search = new() { PlansFromNow = true };
    readonly BotWorld world; readonly Random rng = new(7); readonly List<Vector2> path = new();

    internal BotTrial(BotSearchSetup setup)
    {
        setup.Apply(search);
        var solid = new bool[BotWorld.W * BotWorld.H];
        for (int x = 0; x < BotWorld.W; x++) for (int y = 0; y < BotWorld.H; y++) solid[y * BotWorld.W + x] = y == BotWorld.H - 1 || y % 5 == 4 && (x + y) % 11 < 5;
        world = new BotWorld(solid, new bool[solid.Length]);
    }

    Vector2 Free()
    {
        while (true)
        {
            var p = new Vector2(10 + rng.Next(300), 20 + rng.Next(200));
            if (!world.SolidBox(p.X - 4f, p.Y - 6f, p.X + 4f, p.Y + 8f)) return p;
        }
    }

    SimArcher Archer()
    {
        var a = new SimArcher { Pos = Free(), Arrows = 3, Facing = 1, Speed = new Vector2(rng.Next(-3, 4) * 0.5f, 0f) };
        a.OnGround = BotSim.Grounded(world, a.Pos);
        return a;
    }

    /// <summary>One plan; the scores it looked at.</summary>
    internal int Plan()
    {
        world.T = 0; search.Begin(world, Archer()); search.AddFoe(Archer());
        path.Clear(); var at = Free(); var speed = new Vector2(rng.Next(2) * 8 - 4, 0f); float counter = 25f;
        while (path.Count < BotSearch.H && BotSim.ArrowStep(world, ref at, ref speed, ref counter)) path.Add(at);
        search.AddArrow(path, 3u);
        search.Run(false, false, null, 0, null);
        return search.Nodes;
    }
}
