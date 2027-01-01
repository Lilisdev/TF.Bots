using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>The level's walls for the bot's forward model (BotSim): solid and jump-through 10 px
/// tiles (32 × 24, the arena wraps), read once per level from the game's own colliders. Tile
/// precision is enough for TowerFall's tile-made arenas; every other solid is a box read again at each
/// decision (AddMover), jump-through platforms are seen where they were when the level started.</summary>
/// <summary>TowerFall's Versus miasma as the bot models it (re-derived from the game's behaviour,
/// docs/bot.md, "Miasma"): it appears after <see cref="VersusAppearsAfter"/> frames of a round,
/// kills from <see cref="DeadlyAfter"/> frames after that, and covers both side borders by
/// (percent × 160 - 5) px each. The percent eases from -0.1 to 0.33 (cubic out, 540 frames), back
/// to 0.15 (cubic out, 180), then to 1.05 (cubic in-out, 660: the whole screen), then retreats
/// (cubic in, 240). A dodging archer is spared (it is pushed back out); it kills any other one.</summary>
internal static class BotMiasma
{
    public const int VersusAppearsAfter = 1500, DeadlyAfter = 120;

    static float Lerp(float a, float b, float t) => a + (b - a) * t;
    static float CubeIn(float t) => t * t * t;
    static float CubeOut(float t) => 1f - CubeIn(1f - t);
    static float CubeInOut(float t) => t <= 0.5f ? CubeIn(t * 2f) / 2f : CubeOut(t * 2f - 1f) / 2f + 0.5f;

    /// <summary>The miasma's percent <paramref name="f"/> frames after it appeared.</summary>
    public static float VersusPercent(float f)
    {
        if (f < 0f) return -0.1f;
        if (f < 540f) return Lerp(-0.1f, 0.33f, CubeOut(f / 540f));
        if (f < 720f) return Lerp(0.33f, 0.15f, CubeOut((f - 540f) / 180f));
        if (f < 1380f) return Lerp(0.15f, 1.05f, CubeInOut((f - 720f) / 660f));
        if (f < 1620f) return Lerp(1.05f, -0.1f, CubeIn((f - 1380f) / 240f));
        return -0.1f;
    }

    /// <summary>Each side's covered width at <paramref name="percent"/>.</summary>
    public static float Width(float percent) => Math.Max(0f, percent * 160f - 5f);
}

internal sealed partial class BotWorld
{
    internal const int W = 32, H = 24, Cell = 10, Width = W * Cell, Height = H * Cell;
    readonly bool[] solid = new bool[W * H];
    readonly bool[] thru = new bool[W * H];

    /// <summary>A world from its tiles alone (row-major, W × H; Bot.Arena's maps).</summary>
    internal BotWorld(bool[] solidTiles, bool[] thruTiles)
    {
        Array.Copy(solidTiles, solid, W * H);
        for (int i = 0; i < W * H; i++) thru[i] = !solid[i] && thruTiles[i];
        BuildPadded();
    }

    /// <summary>The same tiles as <paramref name="from"/>, its grids copied rather than made again.</summary>
    BotWorld(BotWorld from)
    {
        Array.Copy(from.solid, solid, solid.Length); Array.Copy(from.thru, thru, thru.Length);
        Array.Copy(from.solidPad, solidPad, solidPad.Length); Array.Copy(from.thruPad, thruPad, thruPad.Length); Array.Copy(from.boxPad, boxPad, boxPad.Length);
        Array.Copy(from.solidSum, solidSum, solidSum.Length); Array.Copy(from.thruSum, thruSum, thruSum.Length);
    }

    // ---------------------------------------------------------------- padded grids
    /// <summary>Tiles of wrap margin on every side of the padded grids: the box queries near the
    /// borders read one flat array without the modulo (the browser interprets every call and
    /// division; out of the margin they fall back on SolidTile/ThruTile).</summary>
    internal const int Pad = 8, PadW = W + 2 * Pad, PadH = H + 2 * Pad;
    /// <summary>The rules a network's inputs were worked out with when it learnt (before 26/12): arrows go through jump-throughs, landing slows
    /// nobody, a caught arrow holds nobody, no boots nor wings. On only while those inputs are written (NeuralObservation).</summary>
    public bool AsLearnt;

    /// <summary>solid and thru with their wrapped copies around: tile (x, y) at (y + Pad) * PadW + x + Pad.</summary>
    readonly bool[] solidPad = new bool[PadW * PadH], thruPad = new bool[PadW * PadH];

    /// <summary>How many tiles of the padded grids lie above and left of a corner: whether a whole box of them is empty, in four reads.</summary>
    readonly int[] solidSum = new int[(PadW + 1) * (PadH + 1)], thruSum = new int[(PadW + 1) * (PadH + 1)];

    static void Sum(bool[] tiles, int[] sum)
    {
        for (int y = 0; y < PadH; y++)
            for (int x = 0, row = 0; x < PadW; x++)
            {
                if (tiles[y * PadW + x]) row++;
                sum[(y + 1) * (PadW + 1) + x + 1] = sum[y * (PadW + 1) + x + 1] + row;
            }
    }

    /// <summary>None of <paramref name="sum"/>'s tiles from (x0, y0) to (x1, y1), both included. False as well when the padded grids do not reach that far.</summary>
    static bool Empty(int[] sum, int x0, int y0, int x1, int y1)
    {
        if (x0 < -Pad || y0 < -Pad || x1 >= W + Pad || y1 >= H + Pad) return false;
        int above = (y0 + Pad) * (PadW + 1) + Pad, below = (y1 + Pad + 1) * (PadW + 1) + Pad;
        return sum[below + x1 + 1] - sum[below + x0] - sum[above + x1 + 1] + sum[above + x0] == 0;
    }

    void BuildPadded()
    {
        for (int y = 0; y < PadH; y++)
            for (int x = 0; x < PadW; x++)
            {
                int i = Wy(y - Pad) * W + Wx(x - Pad);
                solidPad[y * PadW + x] = solid[i]; thruPad[y * PadW + x] = thru[i];
            }
        for (int y = 0; y < PadH; y++)
            for (int x = 0, a = Column(0, y), b; x < PadW; x++, a = b)
            {
                b = Column(x + 1, y);
                int bits = 0;
                if ((a | b) == 0) { boxPad[y * PadW + x] = 0; continue; }
                for (int tall = 1; tall <= 3; tall++)
                {
                    int m = (1 << tall) - 1;
                    if ((a & m) != 0) bits |= 1 << (2 * tall - 2);
                    if (((a | b) & m) != 0) bits |= 2 << (2 * tall - 2);
                }
                boxPad[y * PadW + x] = (byte)bits;
            }
        Sum(solidPad, solidSum); Sum(thruPad, thruSum);
    }

    /// <summary>The solid tiles of three rows from padded tile (x, y) down (bit 0 the first), wrapped past the padding.</summary>
    int Column(int x, int y)
    {
        int bits = 0, i = y * PadW + x;
        if (x < PadW && y + 2 < PadH) return (solidPad[i] ? 1 : 0) | (solidPad[i + PadW] ? 2 : 0) | (solidPad[i + 2 * PadW] ? 4 : 0);
        for (int k = 0; k < 3; k++) if (solid[Wy(y + k - Pad) * W + Wx(x - Pad)]) bits |= 1 << k;
        return bits;
    }

    /// <summary>What a box whose first tile is this padded one meets, by its size: bit 2 * (rows - 1) + columns - 1 for
    /// 1 to 3 rows and 1 or 2 columns. An archer's boxes are never larger: one read instead of a loop over the tiles.</summary>
    readonly byte[] boxPad = new byte[PadW * PadH];

    // ---------------------------------------------------------------- dynamic solids
    /// <summary>The frame of the forward model (0 = now) the box queries answer for.</summary>
    internal int T;
    readonly BotBoxes movers = new();
    const int Block = 0, JumpPad = 1, Yielding = 2;
    /// <summary>The jump-through platforms that move.</summary>
    readonly BotBoxes rafts = new();
    bool blocked, rafted;

    /// <summary>No dynamic solid any more (a map with tiles only).</summary>
    internal void ClearMovers() { movers.Clear(); rafts.Clear(); blocked = rafted = HasPads = false; }

    /// <summary>A dynamic solid at <paramref name="at"/>[t] at each frame of the horizon, its sides from there
    /// (<see cref="BotBoxes.Add"/>). <paramref name="pad"/>: a jump from it goes higher (BotSim.PadJumpSpeed). <paramref name="yields"/>:
    /// it opens by itself when an archer comes near (the proximity block): never a shut door (<see cref="ShutTiles"/>).</summary>
    internal void AddMover(ReadOnlySpan<Vector2> at, float l, float t, float r, float b, bool pad = false, bool yields = false)
    {
        movers.Add(at, l, t, r, b, pad ? JumpPad : yields ? Yielding : Block);
        blocked = true; HasPads |= pad;
    }

    /// <summary>The tiles under a block that is at rest at the end of what is foreseen, one bit a column, one number a row
    /// (cleared first); false: there is none. A block still moving then is left out (where it will be is not known), and one
    /// that yields.</summary>
    internal bool ShutTiles(Span<uint> rows)
    {
        rows.Clear(); bool any = false;
        const int last = BotBoxes.Horizon - 1;
        for (int m = 0; m < movers.Count; m++)
        {
            float l = movers.Left(m, last), t = movers.Top(m, last), r = movers.Right(m, last), b = movers.Bottom(m, last);
            if (movers.SourceOf(m) == Yielding || l != movers.Left(m, last - 1) || t != movers.Top(m, last - 1) || r <= l) continue;
            // Its copies past a border give the same tiles; only what is on the screen counts.
            for (int y = Math.Max(0, (int)MathF.Floor(t / Cell)); y < H && y * Cell < b - 0.01f; y++)
                for (int x = Math.Max(0, (int)MathF.Floor(l / Cell)); x < W && x * Cell < r - 0.01f; x++) { rows[y] |= 1u << x; any = true; }
        }
        return any;
    }

    /// <summary>A moving jump-through platform, the same way.</summary>
    internal void AddRaft(ReadOnlySpan<Vector2> at, float l, float t, float r, float b) { rafts.Add(at, l, t, r, b, 0); rafted = true; }

    /// <summary>A dynamic solid overlaps the box at frame <paramref name="t"/>.</summary>
    public bool MoverBox(float x0, float y0, float x1, float y1, int t) =>
        blocked && movers.Near(x0, y0, x1, y1) is not 0 and var some && movers.Hit(some, x0, y0, x1, y1, Math.Clamp(t, 0, BotBoxes.Horizon - 1)) >= 0;

    /// <summary>The dynamic solid or moving platform the box stands on at frame t (its top at the box's bottom),
    /// and how far it moves to the next frame; -1 if none.</summary>
    public int RiddenBy(float x0, float x1, float bottom, int t, out Vector2 delta)
    {
        delta = Vector2.Zero;
        t = Math.Clamp(t, 0, BotBoxes.Horizon - 2);
        var on = movers; int m = Under(on, x0, x1, bottom, t, false);
        if (m < 0 && rafted) m = Under(on = rafts, x0, x1, bottom, t, false);
        if (m >= 0) delta = new Vector2(on.Left(m, t + 1) - on.Left(m, t), on.Top(m, t + 1) - on.Top(m, t));
        return m;
    }

    static int Under(BotBoxes movers, float x0, float x1, float bottom, int t, bool padsOnly)
    {
        if (movers.Count == 0) return -1;
        ulong some = movers.Near(x0, bottom - 1f, x1, bottom + 1f);
        for (int m = movers.Next(some); m >= 0; m = movers.Next(some, m + 1))
            if (x0 < movers.Right(m, t) && x1 > movers.Left(m, t) && Math.Abs(movers.Top(m, t) - bottom) <= 1f && (!padsOnly || movers.SourceOf(m) == JumpPad)) return m;
        return -1;
    }

    public bool HasMovers => blocked || rafted;
    /// <summary>The level has jump pads.</summary>
    public bool HasPads { get; private set; }
    /// <summary>The box stands on a jump pad at frame <see cref="T"/>.</summary>
    public bool OnPad(float x0, float x1, float bottom) => HasPads && Under(movers, x0, x1, bottom, Math.Clamp(T, 0, BotBoxes.Horizon - 1), true) >= 0;

    // ---------------------------------------------------------------- floors
    /// <summary>What covers a floor. Coals throw an archer up, ice slides, mud slows.</summary>
    [Flags]
    internal enum Floor : byte { Plain = 0, Coals = 1, Ice = 2, Mud = 4 }
    /// <summary>By the tile under the archer's feet.</summary>
    readonly Floor[] floors = new Floor[W * H];
    public bool HasFloors { get; private set; }
    /// <summary>How much harder the arrows turn toward the archers (2: Super Seeking Arrows).</summary>
    public float SeekTurn = 1f;
    /// <summary>A drill arrow goes through every wall, not one (Infinite Drills).</summary>
    public bool DrillsOn;

    internal void ClearFloors() { if (HasFloors) Array.Clear(floors); HasFloors = false; }

    /// <summary>The floor whose top is at <paramref name="top"/>, from <paramref name="left"/> to <paramref name="right"/>.</summary>
    internal void AddFloor(Floor what, float left, float right, float top)
    {
        int y = Wy((int)Math.Round(top / Cell));
        for (int x = (int)Math.Floor(left / Cell); x * Cell < right; x++)
            if (x * Cell + Cell > left) { floors[y * W + Wx(x)] |= what; HasFloors = true; }
    }

    public Floor FloorUnder(float x0, float x1, float bottom)
    {
        int row = Wy((int)Math.Round(bottom / Cell)) * W; var f = Floor.Plain;
        for (int x = (int)Math.Floor(x0 / Cell); x * Cell < x1; x++) f |= floors[row + Wx(x)];
        return f;
    }

    /// <summary>The tiles as a text key (the same level read again has the same one).</summary>
    internal string TileKey()
    {
        var c = new char[W * H];
        for (int i = 0; i < c.Length; i++) c[i] = solid[i] ? '#' : thru[i] ? '-' : '.';
        return new string(c);
    }

    static int Wx(int x) => ((x % W) + W) % W;
    static int Wy(int y) => ((y % H) + H) % H;
    public bool SolidTile(int x, int y) => solid[Wy(y) * W + Wx(x)];
    public bool ThruTile(int x, int y) => thru[Wy(y) * W + Wx(x)];

    /// <summary>Any solid tile overlapping the box [x0, x1) × [y0, y1) (pixels, wrapped).</summary>
    public bool SolidBox(float x0, float y0, float x1, float y1)
    {
        if (blocked && MoverBox(x0, y0, x1, y1, T)) return true;
        // Floor(v / Cell) inline: the truncation, one less where it rounded a negative up.
        float q = x0 / Cell; int tx0 = (int)q; if (q < tx0) tx0--;
        q = (x1 - 0.01f) / Cell; int tx1 = (int)q; if (q < tx1) tx1--;
        q = y0 / Cell; int ty0 = (int)q; if (q < ty0) ty0--;
        q = (y1 - 0.01f) / Cell; int ty1 = (int)q; if (q < ty1) ty1--;
        if (tx0 >= -Pad && tx1 < W + Pad && ty0 >= -Pad && ty1 < H + Pad)
        {
            int columns = tx1 - tx0, rows = ty1 - ty0;
            if ((uint)columns < 2u && (uint)rows < 3u) return (boxPad[(ty0 + Pad) * PadW + Pad + tx0] >> (2 * rows + columns) & 1) != 0;
            var g = solidPad;
            for (int ty = ty0; ty <= ty1; ty++)
            {
                int row = (ty + Pad) * PadW + Pad;
                for (int tx = tx0; tx <= tx1; tx++)
                    if (g[row + tx]) return true;
            }
            return false;
        }
        for (int ty = ty0; ty <= ty1; ty++)
            for (int tx = tx0; tx <= tx1; tx++)
                if (SolidTile(tx, ty)) return true;
        return false;
    }

    /// <summary>A jump-through whose top edge lies in (fromBottom, toBottom] under [x0, x1): a
    /// falling archer lands on it (they are only solid from above).</summary>
    public bool ThruCrossed(float x0, float x1, float fromBottom, float toBottom, out float top)
    {
        top = 0f;
        if (rafted && rafts.Near(x0, fromBottom - 1f, x1, toBottom + 1f) is not 0 and var some)
            for (int m = rafts.Next(some), now = Math.Clamp(T, 0, BotBoxes.Horizon - 1); m >= 0; m = rafts.Next(some, m + 1))
                // A pixel of slack: it may come up to meet the feet.
                if (x0 < rafts.Right(m, now) && x1 > rafts.Left(m, now) && rafts.Top(m, now) > fromBottom - 1f && rafts.Top(m, now) <= toBottom) { top = rafts.Top(m, now); return true; }
        float q = x0 / Cell; int tx0 = (int)q; if (q < tx0) tx0--;
        q = (x1 - 0.01f) / Cell; int tx1 = (int)q; if (q < tx1) tx1--;
        int ty0 = (int)Math.Ceiling(fromBottom / Cell);
        q = toBottom / Cell; int ty1 = (int)q; if (q < ty1) ty1--;
        bool padded = tx0 >= -Pad && tx1 < W + Pad && ty0 >= -Pad && ty1 < H + Pad;
        for (int ty = ty0; ty <= ty1; ty++)
        {
            float t = ty * Cell;
            if (t <= fromBottom || t > toBottom) continue;
            if (padded)
            {
                int row = (ty + Pad) * PadW + Pad;
                for (int tx = tx0; tx <= tx1; tx++)
                    if (thruPad[row + tx]) { top = t; return true; }
            }
            else
                for (int tx = tx0; tx <= tx1; tx++)
                    if (ThruTile(tx, ty)) { top = t; return true; }
        }
        return false;
    }

    /// <summary>An arrow (2 x 2 px) at (<paramref name="x"/>, <paramref name="y"/>) going <paramref name="down"/> px down meets a jump-through's
    /// top: it sticks there, as in a wall; going up, or in from a side, it passes (Actor.MoveV).</summary>
    internal bool ThruUnder(float x, float y, float down)
    {
        float from = y + 0.99f, to = from + down;
        // Tiles have their top on a multiple of 10: most steps cross none.
        return (rafted || (int)(from / Cell) != (int)(to / Cell)) && ThruCrossed(x - 1f, x + 1f, from, to, out _);
    }

    /// <summary>Standing on a jump-through: its top edge exactly at the box's bottom.</summary>
    public bool OnThru(float x0, float x1, float bottom)
    {
        if (rafted && Under(rafts, x0, x1, bottom, Math.Clamp(T, 0, BotBoxes.Horizon - 1), false) >= 0) return true;
        float r = bottom / Cell;
        int ty = (int)Math.Round(r);
        if (Math.Abs(r - ty) * Cell > 0.5f) return false;
        float q = x0 / Cell; int tx0 = (int)q; if (q < tx0) tx0--;
        q = (x1 - 0.01f) / Cell; int tx1 = (int)q; if (q < tx1) tx1--;
        if (tx0 >= -Pad && tx1 < W + Pad && ty >= -Pad && ty < H + Pad)
        {
            int row = (ty + Pad) * PadW + Pad;
            for (int tx = tx0; tx <= tx1; tx++)
                if (thruPad[row + tx]) return true;
            return false;
        }
        for (int tx = tx0; tx <= tx1; tx++)
            if (ThruTile(tx, ty)) return true;
        return false;
    }

    /// <summary>A solid under the pixel (x, y), tile or block at frame <see cref="T"/> (not wrapped: the padded grid's margin,
    /// else SolidTile's modulo); the same as SolidTile(Floor(x / Cell), Floor(y / Cell)) on a level without blocks.</summary>
    public bool SolidAt(float x, float y)
    {
        if (blocked && MoverBox(x, y, x + 0.01f, y + 0.01f, T)) return true;
        float q = x / Cell; int tx = (int)q; if (q < tx) tx--;
        q = y / Cell; int ty = (int)q; if (q < ty) ty--;
        if (tx >= -Pad && tx < W + Pad && ty >= -Pad && ty < H + Pad) return solidPad[(ty + Pad) * PadW + tx + Pad];
        return SolidTile(tx, ty);
    }

    /// <summary>No solid from <paramref name="from"/> to <paramref name="d"/> further, looked for at <paramref name="n"/> points (the last one aside), nor a
    /// jump-through crossed downwards. What <see cref="SolidAt"/> and <see cref="ThruCrossed"/> say at each point, asked once a tile: a bolt looks along
    /// 160 px at every frame of every flight.</summary>
    internal bool Sees(Vector2 from, Vector2 d, int n)
    {
        bool down = d.Y > 0f; int wasX = int.MinValue, wasY = 0; ulong some = 0;
        for (int i = 1; i <= n; i++)
        {
            float x = WrapX(from.X + d.X * i / n), y = WrapY(from.Y + d.Y * i / n);
            if (i < n)
            {
                int tx = Tile(x), ty = Tile(y);
                if (tx != wasX || ty != wasY)
                {
                    if (tx >= -Pad && tx < W + Pad && ty >= -Pad && ty < H + Pad ? solidPad[(ty + Pad) * PadW + tx + Pad] : SolidTile(tx, ty)) return false;
                    wasX = tx; wasY = ty; some = blocked ? movers.Near(x, y, x, y) : 0;
                }
                if (blocked)
                {
                    // On a tile's edge the point's box, 0.01 px wide, reaches into the next one.
                    if (Tile(x + 0.01f) != tx || Tile(y + 0.01f) != ty) { if (MoverBox(x, y, x + 0.01f, y + 0.01f, T)) return false; }
                    else if (some != 0 && movers.Hit(some, x, y, x + 0.01f, y + 0.01f, Math.Clamp(T, 0, BotBoxes.Horizon - 1)) >= 0) return false;
                }
            }
            // Tiles have their top on a multiple of 10: most steps cross none.
            if (down && (rafted || (int)Math.Ceiling((y - d.Y / n) / Cell) <= Tile(y)) && ThruCrossed(x, x + 1f, y - d.Y / n, y, out _)) return false;
        }
        return true;

        static int Tile(float v) { float q = v / Cell; int c = (int)q; return q < c ? c - 1 : c; }
    }

    /// <summary>What an arrow that homes sees of the tiles between it and <paramref name="d"/> further (a bolt's sharp turn asks <see cref="Sees"/> too): one cell a
    /// column, or a row when it is steeper, rounded, and nothing outside the arena. Across a border the line is looked at from both sides.</summary>
    internal bool TilesClear(Vector2 from, Vector2 d)
    {
        var to = from + d; var there = new Vector2(WrapX(to.X), WrapY(to.Y));
        return CellsClear(from, to) && (there == to || CellsClear(there - d, there));
    }

    bool CellsClear(Vector2 from, Vector2 to)
    {
        float along0 = from.X / Cell, along1 = to.X / Cell, side0 = from.Y / Cell, side1 = to.Y / Cell;
        bool steep = Math.Abs(side1 - side0) > Math.Abs(along1 - along0);
        if (steep) (along0, side0, along1, side1) = (side0, along0, side1, along1);
        if (along0 > along1) (along0, side0, along1, side1) = (along1, side1, along0, side0);
        float slope = Math.Abs(side1 - side0) / (along1 - along0), rest = 0f; int step = side0 < side1 ? 1 : -1, side = (int)side0;
        // The box of every cell asked for below, a row more when the rounding is in doubt: most often it is empty.
        int first = (int)along0, end = (int)along1, far = side + step * (int)((end - first) * slope + 0.51f), low = Math.Min(side, far), high = Math.Max(side, far);
        if (steep ? Empty(solidSum, low, first, high, end) : Empty(solidSum, first, low, end, high)) return true;
        for (int along = (int)along0, last = (int)along1; along <= last; along++)
        {
            int x = steep ? side : along, y = steep ? along : side;
            if (x >= 0 && y >= 0 && x < W && y < H && solid[y * W + x]) return false;
            rest += slope;
            if (rest >= 0.5f) { side += step; rest -= 1f; }
        }
        return true;
    }

    /// <summary>No moving block nor jump-through on the way (<see cref="Sees"/> without the tiles).</summary>
    internal bool OthersClear(Vector2 from, Vector2 d, int n)
    {
        if (!blocked && d.Y <= 0f) return true;
        float x0 = Math.Min(from.X, from.X + d.X), x1 = Math.Max(from.X, from.X + d.X), y0 = Math.Min(from.Y, from.Y + d.Y), y1 = Math.Max(from.Y, from.Y + d.Y);
        // Nothing in the whole box, a little wider than what is asked for below. The blocks have copies near the borders only: not across one.
        if ((d.Y <= 0f || Empty(thruSum, (int)Math.Floor((x0 - 0.01f) / Cell), (int)Math.Ceiling((y0 - 0.01f) / Cell), (int)Math.Floor((x1 + 1.01f) / Cell), (int)Math.Floor((y1 + 0.01f) / Cell)))
            && (!blocked && !rafted || x0 >= 0f && y0 >= 0f && x1 < Width && y1 < Height
                && (!blocked || movers.Near(x0 - 1f, y0 - 1f, x1 + 1f, y1 + 1f) == 0) && (!rafted || d.Y <= 0f || rafts.Near(x0 - 2f, y0 - 2f, x1 + 2f, y1 + 2f) == 0))) return true;
        for (int i = 1; i <= n; i++)
        {
            float x = WrapX(from.X + d.X * i / n), y = WrapY(from.Y + d.Y * i / n);
            if (blocked && i < n && MoverBox(x, y, x + 0.01f, y + 0.01f, T)) return false;
            // Tiles have their top on a multiple of 10: most steps cross none.
            if (d.Y > 0f && (rafted || (int)Math.Ceiling((y - d.Y / n) / Cell) <= (int)Math.Floor(y / Cell)) && ThruCrossed(x, x + 1f, y - d.Y / n, y, out _)) return false;
        }
        return true;
    }

    /// <summary>The <paramref name="size"/> × <paramref name="size"/> tiles from (<paramref name="x"/>, <paramref name="y"/>), row by
    /// row: solid 1, jump-through 0.5, else 0. The whole square lies within the padding.</summary>
    internal void Tiles(int x, int y, int size, Span<float> into)
    {
        bool[] s = solidPad, t = thruPad;
        int k = 0;
        for (int row = (y + Pad) * PadW + Pad + x, end = row + size * PadW; row < end; row += PadW)
            for (int i = row; i < row + size; i++) into[k++] = s[i] ? 1f : t[i] ? 0.5f : 0f;
    }

    int wrapsX = -1;
    /// <summary>The left and right borders are open somewhere (a row where the archer's two
    /// cells are free in both the first and the last column): the arena wraps across, its side
    /// edges are no corners (BotEval's pull to the middle column is left out). Tiles only, read
    /// once.</summary>
    public bool WrapsX
    {
        get
        {
            if (wrapsX < 0)
            {
                wrapsX = 0;
                for (int y = 0; y < H && wrapsX == 0; y++)
                    if (!SolidTile(0, y) && !SolidTile(0, y + 1) && !SolidTile(W - 1, y) && !SolidTile(W - 1, y + 1)) wrapsX = 1;
            }
            return wrapsX == 1;
        }
    }

    // ---------------------------------------------------------------- miasma
    /// <summary>Frames of the miasma's future the world holds (the search's horizon, then the
    /// evaluation's look further ahead: BotEval scores the room left at the last frame).</summary>
    internal const int MiasmaHorizon = 64;
    readonly float[] miasmaLeft = new float[MiasmaHorizon], miasmaRight = new float[MiasmaHorizon];
    readonly bool[] miasmaDeadly = new bool[MiasmaHorizon];
    /// <summary>A miasma is in the level (deadly now or later in <see cref="MiasmaHorizon"/>).</summary>
    public bool HasMiasma { get; private set; }

    internal void ClearMiasma() => HasMiasma = false;

    /// <summary>The Versus miasma <paramref name="since"/> frames after it appeared, for frames
    /// 0..MiasmaHorizon-1 from now (BotMiasma's timeline); <paramref name="deadlyNow"/>: the game's
    /// miasma already kills (the bot saw it appear a few frames late).</summary>
    internal void SetMiasma(float since, bool deadlyNow = false)
    {
        HasMiasma = false;
        for (int t = 0; t < MiasmaHorizon; t++)
        {
            float f = since + t;
            float w = BotMiasma.Width(BotMiasma.VersusPercent(f));
            miasmaLeft[t] = miasmaRight[t] = w;
            miasmaDeadly[t] = (deadlyNow || f >= BotMiasma.DeadlyAfter) && w > 0f;
            HasMiasma |= miasmaDeadly[t];
        }
    }

    /// <summary>A miasma whose widths do not move (one the bot cannot follow: a boss's, or a
    /// Versus one off its timeline), or the drill's linear one (<paramref name="leftSpeed"/> px a frame).</summary>
    internal void SetMiasma(float left, float right, bool deadly, float leftSpeed = 0f, float rightSpeed = 0f, float leftMax = Width, float rightMax = Width)
    {
        HasMiasma = false;
        for (int t = 0; t < MiasmaHorizon; t++)
        {
            miasmaLeft[t] = Math.Clamp(left + leftSpeed * t, 0f, leftMax); miasmaRight[t] = Math.Clamp(right + rightSpeed * t, 0f, rightMax);
            miasmaDeadly[t] = deadly && miasmaLeft[t] + miasmaRight[t] > 0f;
            HasMiasma |= miasmaDeadly[t];
        }
    }

    public float MiasmaLeft(int t) => miasmaLeft[Math.Clamp(t, 0, MiasmaHorizon - 1)];
    public float MiasmaRight(int t) => miasmaRight[Math.Clamp(t, 0, MiasmaHorizon - 1)];
    public bool MiasmaDeadly(int t) => HasMiasma && miasmaDeadly[Math.Clamp(t, 0, MiasmaHorizon - 1)];

    /// <summary>Pixels between the archer's body (8 px wide around <paramref name="x"/>) and the
    /// miasma at frame <paramref name="t"/>; negative: the body is in it. The two sides' covered
    /// columns, [0, left) and [320 - right, 320), are one arc across the wrap. 1000: no miasma.</summary>
    public float MiasmaMargin(float x, int t)
    {
        t = Math.Clamp(t, 0, MiasmaHorizon - 1);
        float l = miasmaLeft[t], r = miasmaRight[t];
        if (!HasMiasma || l + r <= 0f) return 1000f;
        x = WrapX(x);
        return Math.Min(x - 4f - l, Width - r - (x + 4f));
    }

    /// <summary>The archer at <paramref name="x"/> is in a deadly miasma at frame <paramref name="t"/>
    /// (the game hurts it unless it dodges: Player.Hurt spares the dodge state).</summary>
    public bool InMiasma(float x, int t) => MiasmaDeadly(t) && MiasmaMargin(x, t) < 0f;

    public static float WrapX(float x) { if (x >= Width) x -= Width; else if (x < 0f) x += Width; return x; }
    public static float WrapY(float y) { if (y >= Height) y -= Height; else if (y < 0f) y += Height; return y; }
    public static float Delta(float d, float size) { if (d > size / 2f) d -= size; else if (d < -size / 2f) d += size; return d; }
}
