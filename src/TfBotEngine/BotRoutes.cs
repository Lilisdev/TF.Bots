using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Shared analysis, for any bot and any archer (user, 22/12: "calculer le chemin le plus rapide
/// pour atteindre chaque coffre, tous les bots devraient pouvoir le faire"): the frames an archer needs to
/// touch an item, and the buttons that start the way there. It decides nothing.
/// Once per level: from every standing cell, scripts of buttons (walks, jumps, wall jumps and ledge
/// climbs, drops, dodges, hyperdashes) run through BotSim; kept are the frames to every other cell and to
/// every place an item could be. Per question: the same scripts from the archer's exact state, then two
/// table reads. The tables are made from the tiles; each way in them keeps the tiles the body crosses, so <see cref="To"/>,
/// given the blocks, leaves out those through a shut one. <see cref="Try"/> plays the first script among the moving blocks
/// (a lift carries, a block stops it). Not seen: a block used as a floor after that, one that shuts later than the blocks
/// are foreseen, enemies and arrows.</summary>
internal sealed class BotRoutes
{
    internal const int Far = 999;
    const int W = 32, H = 24, G = 5, GW = 320 / G, GH = 240 / G, Depth = 60;

    /// <summary>A script: walk Run frames toward D0, then the button (jump held Hold frames, a drop or a
    /// dodge), then the stick toward Air; a second press at Again (wall jump, ledge climb, dodge cancel or
    /// hyperdash).</summary>
    internal readonly record struct Script(byte Kind, sbyte D0, byte Run, byte Hold, sbyte Air, byte Delay, byte Again, sbyte Air2);
    const byte Walk = 0, Jump = 1, Drop = 2, Dodge = 3;

    static readonly Script[] Scripts = Build();

    /// <summary>The frame from which a script only drifts: landing after it, the tables know the rest.</summary>
    static int Acted(in Script s) => s.Kind == Walk ? Depth : s.Kind == Jump ? s.Run + Math.Max(s.Delay, s.Again) + 2 : 4;

    static Script[] Build()
    {
        var l = new List<Script> { new(Walk, -1, 0, 0, -1, 0, 0, 0), new(Walk, 1, 0, 0, 1, 0, 0, 0), new(Walk, 0, 0, 0, 0, 0, 0, 0) };
        sbyte[] dirs = { -1, 0, 1 };
        foreach (byte run in new byte[] { 0, 6 })
            foreach (sbyte d0 in run == 0 ? new sbyte[] { 0 } : new sbyte[] { -1, 1 })
                foreach (byte hold in new byte[] { 1, 5, 10, 20 })
                    foreach (sbyte air in dirs)
                        foreach (byte delay in new byte[] { 0, 8 })
                            if (air != 0 || delay == 0) l.Add(new(Jump, d0, run, hold, air, delay, 0, 0));
        // Jump at a wall, let go, press again: a wall jump, or a climb from the ledge it grabbed.
        foreach (sbyte air in new sbyte[] { -1, 1 })
            foreach (byte again in new byte[] { 10, 14, 18, 24 })
                foreach (sbyte air2 in new sbyte[] { (sbyte)-air, air })
                    l.Add(new(Jump, 0, 0, (byte)(again - 2), air, 0, again, air2));
        foreach (sbyte air in dirs) l.Add(new(Drop, 0, 0, 0, air, 0, 0, 0));
        for (sbyte k = 0; k < 8; k++)
            foreach (sbyte air in dirs)
                foreach (byte again in new byte[] { 0, 1, 3 })   // full, cancelled, hyperdash
                    l.Add(new(Dodge, k, 0, 12, air, 0, again, 0));
        return l.ToArray();
    }

    static SimInput Buttons(in Script s, int t, ref bool pj, ref bool pd)
    {
        var i = new SimInput();
        switch (s.Kind)
        {
            case Walk: i.MoveX = s.Air; break;
            case Drop: if (t == 0) { i.MoveY = 1; i.Jump = true; } else i.MoveX = s.Air; break;
            case Jump:
                if (t < s.Run) { i.MoveX = s.D0; break; }
                int j = t - s.Run;
                i.MoveX = j >= s.Delay ? s.Air : s.D0; i.Jump = j < s.Hold;
                if (s.Again > 0 && j >= s.Again) { i.MoveX = j == s.Again ? s.Air : s.Air2; i.Jump = j < s.Again + 14; }
                break;
            default:
                var (dx, dy) = BotMacro.Eight[s.D0];
                bool press = t == 0 || (s.Again == 1 && t == 4);
                if (press) { i.Aim = Vector2.Normalize(new Vector2(dx, dy)); i.MoveX = dx; i.MoveY = dy > 0 ? 1 : 0; i.DodgeCheck = true; }
                else { i.MoveX = s.Air; i.Jump = s.Again == 3 && t >= 2 && t < 2 + s.Hold; }
                break;
        }
        i.JumpPressed = i.Jump && !pj; i.DodgePressed = i.DodgeCheck && !pd;
        pj = i.Jump; pd = i.DodgeCheck;
        return i;
    }

    readonly BotWorld world;
    readonly BotPaths paths;
    readonly int[] cellAt = new int[W * H];
    internal readonly Point[] Cells;
    readonly ushort[] between;            // [from * n + to] frames
    readonly byte[] chestAt, arrowAt;     // [cell * GW * GH + place] frames to touch an item there within one script
    readonly byte[] chestBy, arrowBy;     // ... and the script that does
    readonly ushort[] direct;             // [from * n + to] frames of the one script that lands there
    readonly uint[]?[] crossed;           // ... and the tiles its body crosses (BotWorld.ShutTiles' rows)
    int[]? twin;                          // the level the same left and right: each cell's twin
    int N => Cells.Length;

    readonly IEnumerator<int> build;
    /// <summary>The level's tables are ready (before: no answer).</summary>
    internal bool Ready { get; private set; }

    internal BotRoutes(BotWorld world, BotPaths paths, bool now = true)
    {
        this.world = world; this.paths = paths;
        var cells = new List<Point>();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                cellAt[y * W + x] = -1;
                if (paths.Stand(x, y)) { cellAt[y * W + x] = cells.Count; cells.Add(new Point(x, y)); }
            }
        Cells = cells.ToArray();
        int n = N;
        between = new ushort[n * n]; Array.Fill(between, (ushort)Far);
        chestAt = new byte[n * GW * GH]; arrowAt = new byte[n * GW * GH];
        chestBy = new byte[n * GW * GH]; arrowBy = new byte[n * GW * GH];
        direct = new ushort[n * n]; Array.Fill(direct, (ushort)Far);
        crossed = new uint[]?[n * n];
        Array.Fill(chestAt, (byte)255); Array.Fill(arrowAt, (byte)255);
        build = Tables().GetEnumerator();
        if (now) Build(int.MaxValue);
    }

    /// <summary>Works on the level's tables for about <paramref name="steps"/> simulated frames: a count, never
    /// a clock, so the same calls give the same tables at the same frame.</summary>
    internal void Build(int steps)
    {
        while (!Ready && steps > 0)
            if (build.MoveNext()) steps -= build.Current; else Ready = true;
    }

    /// <summary>The right half was read from the left one (a level the same on both sides).</summary>
    internal bool Mirrored { get; private set; }

    /// <summary>Each cell's twin on the other side; null when the level's tiles or cells differ left and right.</summary>
    int[]? Twins()
    {
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W / 2; x++)
                if (world.SolidTile(x, y) != world.SolidTile(W - 1 - x, y) || world.ThruTile(x, y) != world.ThruTile(W - 1 - x, y)) return null;
        var twin = new int[N];
        for (int c = 0; c < N; c++) if ((twin[c] = cellAt[Cells[c].Y * W + W - 1 - Cells[c].X]) < 0) return null;
        return twin;
    }

    IEnumerable<int> Tables()
    {
        int n = N;
        // Nearly every level is the same left and right: its right half is then read from the left one.
        twin = Twins(); Mirrored = twin != null;
        var rows = new uint[H];
        for (int c = 0; c < n; c++)
        {
            if (twin != null && twin[c] < c) continue;
            var start = Standing(c);
            int at = c * GW * GH;
            Mark(chestAt, chestBy, 0, at, start.Pos, 8, -10, 12, 0); Mark(arrowAt, arrowBy, 0, at, start.Pos, 11, -16, 14, 0);
            for (int k = 0; k < Scripts.Length; k++)
            {
                var s = Scripts[k]; Array.Clear(rows); Cross(rows, start.Pos);
                int used = 0, acted = Acted(s); bool air = false;
                var a = start; bool pj = false, pd = false;
                for (int t = 0; t < Depth; t++)
                {
                    used++;
                    BotSim.Step(world, ref a, Buttons(s, t, ref pj, ref pd), out _);
                    Cross(rows, a.Pos);
                    if (!a.Dodging) Mark(chestAt, chestBy, k, at, a.Pos, 8, -10, 12, t + 1);
                    Mark(arrowAt, arrowBy, k, at, a.Pos, 11, -16, 14, t + 1);
                    if (a.OnGround && !a.Dodging)
                    {
                        int to = CellOf(a.Pos);
                        if (to >= 0 && t + 1 < direct[c * n + to]) { direct[c * n + to] = (ushort)(t + 1); rows.CopyTo(crossed[c * n + to] ??= new uint[H]); }
                        if (to >= 0 && t >= acted && (air || s.Kind == Dodge)) break;
                    }
                    else if (!a.OnGround) air = true;
                }
                yield return used;
            }
            direct[c * n + c] = 0;
        }
        for (int c = 0; twin != null && c < n; c++)
        {
            int o = twin[c]; if (o >= c) continue;
            for (int j = 0; j < n; j++)
            {
                direct[c * n + twin[j]] = direct[o * n + j];
                if (crossed[o * n + j] is not { } theirs) continue;
                var mine = crossed[c * n + twin[j]] = new uint[H];
                for (int y = 0; y < H; y++) mine[y] = Reversed(theirs[y]);
            }
            for (int y = 0; y < GH; y++)
                for (int x = 0, from = (o * GH + y) * GW, to = (c * GH + y) * GW + GW - 1; x < GW; x++)
                {
                    chestAt[to - x] = chestAt[from + x]; arrowAt[to - x] = arrowAt[from + x];
                    chestBy[to - x] = chestBy[from + x]; arrowBy[to - x] = arrowBy[from + x];
                }
            yield return Depth;
        }
        // Shortest chains of scripts (Dijkstra from every cell).
        var next = new List<(int to, int cost)>[n];
        for (int i = 0; i < n; i++)
        {
            next[i] = new();
            for (int j = 0; j < n; j++) if (j != i && direct[i * n + j] < Far) next[i].Add((j, direct[i * n + j]));
        }
        var queue = new PriorityQueue<int, int>();
        for (int i = 0; i < n; i++)
        {
            if (twin != null && twin[i] < i) { for (int j = 0; j < n; j++) between[i * n + twin[j]] = between[twin[i] * n + j]; continue; }
            yield return Depth;
            int row = i * n;
            between[row + i] = 0; queue.Enqueue(i, 0);
            while (queue.TryDequeue(out int a, out int d))
            {
                if (d > between[row + a]) continue;
                foreach (var (b, cost) in next[a])
                    if (d + cost < between[row + b]) { between[row + b] = (ushort)(d + cost); queue.Enqueue(b, d + cost); }
            }
        }
    }

    /// <summary>The standing cell of an archer on the ground here; at a platform's edge its centre is over the
    /// void and one foot holds it: the cell under that foot.</summary>
    int CellOf(Vector2 p)
    {
        var c = BotPaths.CellOf(p); int at = cellAt[c.Y * W + c.X];
        if (at >= 0) return at;
        var l = BotPaths.CellOf(new Vector2(BotWorld.WrapX(p.X - 4f), p.Y)); at = cellAt[l.Y * W + l.X];
        if (at >= 0) return at;
        var r = BotPaths.CellOf(new Vector2(BotWorld.WrapX(p.X + 3.9f), p.Y));
        return cellAt[r.Y * W + r.X];
    }

    /// <summary>The archer the tables start from in a cell.</summary>
    SimArcher Standing(int c) => new() { Pos = BotPaths.Centre(Cells[c]), OnGround = true, Grace = BotSim.JumpGrace, Facing = 1, Walls = true };

    /// <summary>Adds the tiles under the archer's body (8 x 14, BotSim's).</summary>
    static void Cross(uint[] rows, Vector2 p)
    {
        int x0 = (int)MathF.Floor((p.X - 4f) / 10f), x1 = (int)MathF.Floor((p.X + 3.99f) / 10f);
        int y0 = (int)MathF.Floor((p.Y - 6f) / 10f), y1 = (int)MathF.Floor((p.Y + 7.99f) / 10f);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++) rows[(y + H) % H] |= 1u << ((x + W) % W);
    }

    static uint Reversed(uint row) { uint r = 0; for (int x = 0; x < W; x++) r |= (row >> x & 1u) << (W - 1 - x); return r; }

    static bool Meets(uint[] rows, uint[] shut) { for (int y = 0; y < H; y++) if ((rows[y] & shut[y]) != 0) return true; return false; }

    /// <summary>The script that touches a place from cell <paramref name="c"/> after <paramref name="frames"/> frames keeps out of
    /// the shut tiles. A right half read from the left one plays its twin's, seen in the mirror.</summary>
    bool Clear(int c, int script, int frames, uint[] shut)
    {
        bool mirror = twin != null && twin[c] < c;
        var a = Standing(mirror ? twin![c] : c); var rows = new uint[H]; bool pj = false, pd = false;
        for (int t = 0; ; t++)
        {
            var p = a.Pos; if (mirror) p.X = BotWorld.Width - p.X;
            Cross(rows, p);
            if (t >= frames) return !Meets(rows, shut);
            BotSim.Step(world, ref a, Buttons(Scripts[script], t, ref pj, ref pd), out _);
        }
    }

    static void Mark(byte[] table, byte[] by, int script, int at, Vector2 p, int dx, int up, int down, int t)
    {
        // Places whose middle is touched from p.
        int x0 = (int)Math.Ceiling((p.X - dx) / G - .5f), x1 = (int)Math.Floor((p.X + dx) / G - .5f);
        int y0 = (int)Math.Ceiling((p.Y + up) / G - .5f), y1 = (int)Math.Floor((p.Y + down) / G - .5f);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int k = at + ((y + GH) % GH) * GW + (x + GW) % GW;
                if (t < table[k]) { table[k] = (byte)t; by[k] = (byte)script; }
            }
    }

    static bool Touches(Vector2 p, Vector2 item, bool chest)
    {
        float dx = Math.Abs(BotWorld.Delta(item.X - p.X, BotWorld.Width)), dy = BotWorld.Delta(item.Y - p.Y, BotWorld.Height);
        return chest ? dx < 9f && dy > -11f && dy < 13f : dx < 12f && dy > -17f && dy < 15f;
    }

    /// <summary>Before the tables are ready: only what one script touches by itself.</summary>
    internal int[] Unknown() { var d = new int[N]; Array.Fill(d, Far); return d; }

    /// <summary>For an item: the frames from every cell to touching it (keep it while the item is there and the blocks are as
    /// they were). <paramref name="live"/>: the level with its blocks; no way goes through one that stays shut
    /// (<see cref="BotWorld.ShutTiles"/>).</summary>
    internal int[] To(Vector2 item, bool chest, BotWorld? live = null)
    {
        int n = N, place = (int)(BotWorld.WrapY(item.Y) / G) % GH * GW + (int)(BotWorld.WrapX(item.X) / G) % GW;
        var table = chest ? chestAt : arrowAt;
        var d = new int[n];
        var shut = new uint[H];
        if (live != null && live.ShutTiles(shut)) { Around(d, table, chest ? chestBy : arrowBy, place, shut); return d; }
        for (int i = 0; i < n; i++)
        {
            int best = Far;
            for (int j = 0; j < n; j++)
            {
                int last = table[j * GW * GH + place];
                if (last != 255) best = Math.Min(best, between[i * n + j] + last);
            }
            d[i] = best;
        }
        return d;
    }

    /// <summary><see cref="To"/> with shut tiles: the same chains of scripts, backwards from the item, without those that cross one.
    /// Only the fastest script of each step is kept, so a slower one that would get past is not found.</summary>
    void Around(int[] d, byte[] table, byte[] by, int place, uint[] shut)
    {
        int n = N; var queue = new PriorityQueue<int, int>();
        Array.Fill(d, Far);
        for (int c = 0; c < n; c++)
        {
            int k = c * GW * GH + place;
            if (table[k] != 255 && Clear(c, by[k], table[k], shut)) { d[c] = table[k]; queue.Enqueue(c, d[c]); }
        }
        while (queue.TryDequeue(out int b, out int at))
        {
            if (at > d[b]) continue;
            for (int a = 0; a < n; a++)
            {
                int cost = direct[a * n + b];
                if (cost < Far && a != b && at + cost < d[a] && !Meets(crossed[a * n + b]!, shut)) { d[a] = at + cost; queue.Enqueue(a, d[a]); }
            }
        }
    }

    /// <summary>The fastest way from this archer's exact state to each item: frames (Far: none found) and
    /// the script that starts it (its index, -1: none).</summary>
    internal void From(in SimArcher archer, ReadOnlySpan<Vector2> items, ReadOnlySpan<bool> chest, int[][] to, Span<int> frames, Span<int> script)
    {
        frames.Fill(Far); script.Fill(-1);
        for (int k = 0; k < items.Length; k++) if (Touches(archer.Pos, items[k], chest[k])) frames[k] = 0;
        Try(archer, items, chest, to, frames, script, 0, int.MaxValue);
    }

    /// <summary>The scripts from <paramref name="first"/> on, about <paramref name="steps"/> simulated frames of
    /// them, improving <paramref name="frames"/>; the next script to try (<see cref="ScriptCount"/>: done).
    /// <paramref name="live"/>: the same level with its moving blocks, frame 0 being the archer's; its <c>T</c> is put back.</summary>
    internal int Try(in SimArcher archer, ReadOnlySpan<Vector2> items, ReadOnlySpan<bool> chest, int[][] to, Span<int> frames, Span<int> script, int first, int steps, BotWorld? live = null)
    {
        var world = live ?? this.world; bool moving = world.HasMovers; int keep = world.T;
        if (moving) world.T = 0;
        // Left out: dodges while the dodge cools down (during a dodge the press cancels it: kept), drops
        // off solid ground. Jumps in the air stay: a wall jump, or the press buffered until the landing
        // (leaving them out cost 1.5 points of accuracy on human matches, 22/12).
        bool thru = archer.OnGround && world.OnThru(archer.Pos.X - 4f, archer.Pos.X + 4f, archer.Pos.Y + 8f);
        for (int s = first; s < Scripts.Length; s++)
        {
            if (steps <= 0) { world.T = keep; return s; }
            ref readonly var script_ = ref Scripts[s];
            if (script_.Kind == Dodge && archer.DodgeCooldown && !archer.Dodging) continue;
            if (script_.Kind == Drop && !thru) continue;
            int worst = 0;
            foreach (int f in frames) worst = Math.Max(worst, f);
            int acted = Acted(script_);
            var a = archer; a.Walls = true; bool pj = false, pd = false, air = false;
            for (int t = 0; t < Depth && t + 1 < worst; t++)
            {
                steps--;
                if (moving)
                {
                    world.T = Math.Min(t, BotBoxes.Horizon - 1);
                    if (t < BotBoxes.Horizon - 1) BotDanger.Ride(world, ref a, t);
                }
                BotSim.Step(world, ref a, Buttons(script_, t, ref pj, ref pd), out _);
                if (moving && world.MoverBox(a.Pos.X - 3f, a.Pos.Y - 5f, a.Pos.X + 3f, a.Pos.Y + 7f, world.T)) break;   // caught by a block: no way
                int cell = a.OnGround && !a.Dodging ? CellOf(a.Pos) : -1;
                for (int k = 0; k < items.Length; k++)
                {
                    int f = Touches(a.Pos, items[k], chest[k]) && !(chest[k] && a.Dodging) ? t + 1 : cell >= 0 ? t + 1 + to[k][cell] : Far;
                    if (f < frames[k]) { frames[k] = f; script[k] = s; }
                }
                // Landed after its action: from here the level's table knows the way.
                if (!a.OnGround) air = true;
                else if (cell >= 0 && t >= acted && (air || script_.Kind == Dodge)) break;
            }
        }
        world.T = keep;
        return Scripts.Length;
    }

    internal static int ScriptCount => Scripts.Length;

    /// <summary>The standing cell an archer is on (its index in Cells, -1: none).</summary>
    internal int At(Vector2 p) => CellOf(p);

    /// <summary>For a cell to stand on: the frames from every cell.</summary>
    internal int[] ToCell(int goal) { var d = new int[N]; for (int i = 0; i < d.Length; i++) d[i] = between[i * N + goal]; return d; }

    /// <summary>The buttons of a way's script at frame <paramref name="t"/> (a bot follows them if it wants).</summary>
    internal static SimInput ButtonsOf(int script, int t, ref bool prevJump, ref bool prevDodge) => Buttons(Scripts[script], t, ref prevJump, ref prevDodge);

    internal static bool Touching(Vector2 archer, Vector2 item, bool chest) => Touches(archer, item, chest);
}
