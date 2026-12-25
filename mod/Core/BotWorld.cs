using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>The level's walls for the bot's forward model (BotSim): solid and jump-through 10 px
/// tiles (32 × 24, the arena wraps), read once per level from the game's own colliders. Tile
/// precision is enough for TowerFall's tile-made arenas; moving platforms and crumbling blocks are
/// seen as they were when the level started (approximation, docs/bot.md).</summary>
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
    }

    // ---------------------------------------------------------------- padded grids
    /// <summary>Tiles of wrap margin on every side of the padded grids: the box queries near the
    /// borders read one flat array without the modulo (the browser interprets every call and
    /// division; out of the margin they fall back on SolidTile/ThruTile).</summary>
    internal const int Pad = 8, PadW = W + 2 * Pad, PadH = H + 2 * Pad;
    /// <summary>solid and thru with their wrapped copies around: tile (x, y) at (y + Pad) * PadW + x + Pad.</summary>
    readonly bool[] solidPad = new bool[PadW * PadH], thruPad = new bool[PadW * PadH];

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
    internal const int MaxMovers = 16, Horizon = 32;
    /// <summary>The frame of the forward model (0 = now) the box queries answer for.</summary>
    internal int T;
    int moverCount;
    // Each dynamic solid's box (left, top, right, bottom) at each frame of the horizon: solid m at frame t from
    // (m * Horizon + t) * 4. Flat: the browser interprets every two-dimensional index as a call.
    readonly float[] moverBox = new float[MaxMovers * Horizon * 4];

    /// <summary>Replaces the dynamic solids (none for a map with tiles only).</summary>
    internal void ClearMovers() => moverCount = 0;

    /// <summary>A dynamic solid overlaps the box at frame <paramref name="t"/> (no wrap: blocks
    /// stay inside the arena).</summary>
    public bool MoverBox(float x0, float y0, float x1, float y1, int t)
    {
        t = Math.Clamp(t, 0, Horizon - 1);
        var box = moverBox;
        for (int i = t * 4, end = moverCount * (Horizon * 4); i < end; i += Horizon * 4)
            if (x0 < box[i + 2] && x1 > box[i] && y0 < box[i + 3] && y1 > box[i + 1]) return true;
        return false;
    }

    /// <summary>The dynamic solid the box stands on at frame t (its top at the box's bottom),
    /// and how far it moves to the next frame; -1 if none.</summary>
    public int RiddenBy(float x0, float x1, float bottom, int t, out Vector2 delta)
    {
        delta = Vector2.Zero;
        t = Math.Clamp(t, 0, Horizon - 2);
        for (int m = 0; m < moverCount; m++)
        {
            int i = (m * Horizon + t) * 4;
            if (x0 < moverBox[i + 2] && x1 > moverBox[i] && Math.Abs(moverBox[i + 1] - bottom) <= 1f)
            {
                delta = new Vector2(moverBox[i + 4] - moverBox[i], moverBox[i + 5] - moverBox[i + 1]);
                return m;
            }
        }
        return -1;
    }

    public bool HasMovers => moverCount > 0;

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
        if (moverCount > 0 && MoverBox(x0, y0, x1, y1, T)) return true;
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

    /// <summary>Standing on a jump-through: its top edge exactly at the box's bottom.</summary>
    public bool OnThru(float x0, float x1, float bottom)
    {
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

    /// <summary>The solid tile under the pixel (x, y) (not wrapped: the padded grid's margin,
    /// else SolidTile's modulo); the same as SolidTile(Floor(x / Cell), Floor(y / Cell)).</summary>
    public bool SolidAt(float x, float y)
    {
        float q = x / Cell; int tx = (int)q; if (q < tx) tx--;
        q = y / Cell; int ty = (int)q; if (q < ty) ty--;
        if (tx >= -Pad && tx < W + Pad && ty >= -Pad && ty < H + Pad) return solidPad[(ty + Pad) * PadW + tx + Pad];
        return SolidTile(tx, ty);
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
