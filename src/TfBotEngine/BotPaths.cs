using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Where the bot can stand and how it gets from one place to another: a breadth-first
/// search over the level's 10 px tiles (32 × 24, wrapping at the screen edges). A place is an empty
/// cell (and the one above it: the archer is 14 px tall) over a solid tile or a jump-through.
/// Moves: walk one cell along the floor, step off and fall to the floor below, jump up to 3 cells
/// and up to 3 cells sideways (a held jump rises ~34 px), drop through a jump-through.</summary>
internal sealed partial class BotPaths
{
    const int W = 32, H = 24, Cell = 10;
    public enum Move { Walk, Fall, Jump, Drop }
    public readonly struct Step
    {
        public readonly Point To; public readonly Move How;
        public Step(Point to, Move how) { To = to; How = how; }
    }

    readonly bool[,] solid = new bool[W, H];
    readonly bool[,] thru = new bool[W, H];

    /// <summary>A map from its tiles alone (row-major, W × H; Bot.Arena's maps).</summary>
    internal BotPaths(bool[] solidTiles, bool[] thruTiles)
    {
        for (int x = 0; x < W; x++)
            for (int y = 0; y < H; y++)
            {
                solid[x, y] = solidTiles[y * W + x];
                thru[x, y] = !solid[x, y] && thruTiles[y * W + x];
            }
    }

    BotMapInfo? info;
    /// <summary>The level's static analysis (BotStrategy), made on first use.</summary>
    internal BotMapInfo Info => info ??= new BotMapInfo(this);

    static int Wx(int x) => ((x % W) + W) % W;
    static int Wy(int y) => ((y % H) + H) % H;
    bool Solid(int x, int y) => solid[Wx(x), Wy(y)];
    bool Free(int x, int y) => !Solid(x, y) && !Solid(x, y - 1);
    bool Floor(int x, int y) => Solid(x, y + 1) || thru[Wx(x), Wy(y + 1)];
    public bool Stand(int x, int y) => Free(x, y) && Floor(x, y);

    /// <summary>The cell where an archer at this position stands (its feet are ~8 px below its centre).</summary>
    public static Point CellOf(Vector2 p) => new(Wx((int)Math.Floor(p.X / Cell)), Wy((int)Math.Floor((p.Y + 2f) / Cell)));
    public static Vector2 Centre(Point c) => new(c.X * Cell + 5f, c.Y * Cell + 2f);

    /// <summary>The landing cell when falling from (x, y): first floor below.</summary>
    Point? FallFrom(int x, int y)
    {
        for (int k = 0; k < H; k++)
        {
            int yy = y + k;
            if (Solid(x, yy)) return null;
            if (Floor(x, yy)) return new Point(Wx(x), Wy(yy));
        }
        return null;
    }

    /// <summary>The moves out of a standing cell (Bot.Arena checks its maps' reachability with them).</summary>
    internal IEnumerable<Step> Next(Point c)
    {
        int x = c.X, y = c.Y;
        foreach (int dir in new[] { -1, 1 })
        {
            int nx = x + dir;
            if (Free(nx, y))
            {
                if (Floor(nx, y)) yield return new Step(new Point(Wx(nx), y), Move.Walk);
                else if (FallFrom(nx, y) is Point land) yield return new Step(land, Move.Fall);
            }
        }
        // Jumps: straight up the column, then sideways at the top; the landing cell must be a place.
        for (int up = 1; up <= 3; up++)
        {
            if (!Free(x, y - up)) break;
            for (int side = -3; side <= 3; side++)
            {
                int nx = x + side, ny = y - up;
                bool clear = true;
                for (int s = 1; s <= Math.Abs(side) && clear; s++) clear = Free(x + Math.Sign(side) * s, ny);
                if (clear && Stand(nx, ny)) yield return new Step(new Point(Wx(nx), Wy(ny)), Move.Jump);
            }
        }
        if (thru[Wx(x), Wy(y + 1)] && FallFrom(x, y + 2) is Point below) yield return new Step(below, Move.Drop);
    }

    /// <summary>The first step from <paramref name="from"/> toward <paramref name="to"/> (or toward
    /// the reachable place nearest to it), null when already there.</summary>
    readonly Dictionary<Point, (Point prev, Step step)> cameFrom = new();
    readonly Queue<Point> queue = new();

    public Step? FirstStep(Point from, Point to) => FirstStep(from, to, out _);

    /// <summary><see cref="FirstStep(Point, Point)"/>, with the whole path's steps in
    /// <paramref name="length"/> (0 when there is no step).</summary>
    public Step? FirstStep(Point from, Point to, out int length)
    {
        length = 0;
        if (!Stand(from.X, from.Y)) return null;
        // Reused between calls (no garbage per plan); the dictionary is only looked up, never
        // iterated, so its order cannot reach a decision.
        cameFrom.Clear(); queue.Clear();
        queue.Enqueue(from); cameFrom[from] = (from, default);
        Point best = from; float bestD = Dist(from, to);
        int visited = 0;
        while (queue.Count > 0 && visited++ < 800)
        {
            var c = queue.Dequeue();
            float d = Dist(c, to);
            if (d < bestD) { best = c; bestD = d; if (d == 0f) break; }
            foreach (var s in Next(c))
            {
                if (cameFrom.ContainsKey(s.To)) continue;
                cameFrom[s.To] = (c, s);
                queue.Enqueue(s.To);
            }
        }
        if (best == from) return null;
        var at = best;
        length = 1;
        while (cameFrom[at].prev != from) { at = cameFrom[at].prev; length++; }
        return cameFrom[at].step;
    }

    /// <summary>The standing cell of an archer at <paramref name="p"/>, or where it lands when in
    /// the air (null: inside a solid, or no floor below in the whole column).</summary>
    internal Point? StandOrLand(Vector2 p)
    {
        var c = CellOf(p);
        if (Stand(c.X, c.Y)) return c;
        if (Solid(c.X, c.Y)) return null;
        return FallFrom(c.X, c.Y);
    }

    readonly int[] depth = new int[W * H];
    readonly Point[] frontier = new Point[W * H];

    /// <summary>Path steps (walk, fall, jump, drop; BFS) from where an archer at
    /// <paramref name="from"/> stands, or lands when in the air, to a place whose pickup box (22 ×
    /// 30, as BotSearch's) holds <paramref name="item"/>; -1 beyond <paramref name="maxSteps"/> or
    /// unreachable. <paramref name="visited"/>: cells looked at (the search's node count). Wall
    /// shots (docs/bot.md, "Wall shots (10/12)"): can the bot take its arrow back soon.</summary>
    internal int StepsTo(Vector2 from, Vector2 item, int maxSteps, out int visited)
    {
        visited = 0;
        var start = CellOf(from);
        if (!Stand(start.X, start.Y))
        {
            if (Solid(start.X, start.Y) || FallFrom(start.X, start.Y) is not Point land) return -1;
            start = land;
        }
        Array.Fill(depth, -1);
        int head = 0, tail = 0;
        frontier[tail++] = start; depth[start.Y * W + start.X] = 0;
        while (head < tail)
        {
            var c = frontier[head++]; visited++;
            int d = depth[c.Y * W + c.X];
            var at = Centre(c);
            float dx = BotWorld.Delta(item.X - at.X, BotWorld.Width), dy = BotWorld.Delta(item.Y - at.Y, BotWorld.Height);
            if (Math.Abs(dx) <= 12f && dy >= -17f && dy <= 15f) return d;
            if (d >= maxSteps) continue;
            foreach (var s in Next(c))
            {
                int k = s.To.Y * W + s.To.X;
                if (depth[k] >= 0) continue;
                depth[k] = d + 1; frontier[tail++] = s.To;
            }
        }
        return -1;
    }

    /// <summary>A step as the macro-action the search gives its navigation bonus to.</summary>
    internal static BotMacro ToMacro(Step s, Vector2 from)
    {
        float dx = BotWorld.Delta(Centre(s.To).X - from.X, BotWorld.Width);
        int dir = Math.Abs(dx) > 2f ? Math.Sign(dx) : 0;
        return s.How switch
        {
            Move.Jump => new BotMacro(BotMacro.Kind.JumpHeld, dir),
            Move.Drop => new BotMacro(BotMacro.Kind.Drop),
            _ => dir == 0 ? new BotMacro(BotMacro.Kind.Idle) : new BotMacro(BotMacro.Kind.Walk, dir),
        };
    }

    static float Dist(Point a, Point b)
    {
        int dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
        dx = Math.Min(dx, W - dx); dy = Math.Min(dy, H - dy);
        return dx + dy;
    }
}
