using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Boxes that move over the search's horizon (left, top, right, bottom at each frame): the solid blocks
/// that are not tiles (BotWorld) and the level's dangers (BotSearch.AddHazard). As many as the level has. One that
/// comes near a border has a copy on the other side: the archers' hitboxes wrap there.</summary>
internal sealed class BotBoxes
{
    internal const int Horizon = 32;
    /// <summary>How far past a border an archer's box can ask.</summary>
    const float Reach = 16f;
    const int Pad = BotWorld.Pad, PadW = BotWorld.PadW, PadH = BotWorld.PadH;

    float[] box = new float[16 * Horizon * 4];
    int[] source = new int[16];
    /// <summary>Per tile, the boxes that touch it at some frame (bit m; the last bit: <see cref="Last"/> and all after): most
    /// questions end there, however many boxes there are, and the others look at those boxes alone.</summary>
    readonly ulong[] near = new ulong[PadW * PadH];
    const int Last = 63;

    /// <summary>Boxes, the copies across a border included.</summary>
    public int Count { get; private set; }

    public void Clear()
    {
        if (Count > 0) Array.Clear(near);
        Count = 0;
    }

    public void CopyTo(BotBoxes to)
    {
        if (Count == 0) { to.Clear(); return; }
        if (to.source.Length < Count) { to.source = new int[source.Length]; to.box = new float[box.Length]; }
        Array.Copy(box, to.box, Count * Horizon * 4); Array.Copy(source, to.source, Count); Array.Copy(near, to.near, near.Length);
        to.Count = Count;
    }

    /// <summary>The number given to <see cref="Add"/> for box <paramref name="m"/>.</summary>
    public int SourceOf(int m) => source[m];

    /// <summary>A thing whose position is <paramref name="at"/>[t] at frame t (gone from its end on), its sides
    /// <paramref name="l"/>, <paramref name="t"/>, <paramref name="r"/>, <paramref name="b"/> from there.</summary>
    public void Add(ReadOnlySpan<Vector2> at, float l, float t, float r, float b, int of)
    {
        for (int sx = -1; sx <= 1; sx++)
            for (int sy = -1; sy <= 1; sy++)
            {
                float dx = sx * BotWorld.Width, dy = sy * BotWorld.Height;
                bool asked = sx == 0 && sy == 0;
                for (int k = 0; k < at.Length && k < Horizon && !asked; k++)
                    asked = at[k].X + l + dx < BotWorld.Width + Reach && at[k].X + r + dx > -Reach && at[k].Y + t + dy < BotWorld.Height + Reach && at[k].Y + b + dy > -Reach;
                if (asked) AddOne(at, l + dx, t + dy, r + dx, b + dy, of);
            }
    }

    void AddOne(ReadOnlySpan<Vector2> at, float l, float t, float r, float b, int of)
    {
        if (Count == source.Length) { Array.Resize(ref source, Count * 2); Array.Resize(ref box, box.Length * 2); }
        source[Count] = of;
        ulong bit = 1ul << Math.Min(Count, Last);
        int i = Count * Horizon * 4;
        for (int k = 0; k < Horizon; k++, i += 4)
        {
            if (k >= at.Length) { box[i] = box[i + 1] = float.MaxValue; box[i + 2] = box[i + 3] = float.MinValue; continue; }
            box[i] = at[k].X + l; box[i + 1] = at[k].Y + t; box[i + 2] = at[k].X + r; box[i + 3] = at[k].Y + b;
            if (k > 0 && at[k] == at[k - 1]) continue;
            int x0 = Math.Max(-Pad, Cell(box[i])), x1 = Math.Min(BotWorld.W + Pad - 1, Cell(box[i + 2]));
            int y0 = Math.Max(-Pad, Cell(box[i + 1])), y1 = Math.Min(BotWorld.H + Pad - 1, Cell(box[i + 3]));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++) near[(y + Pad) * PadW + x + Pad] |= bit;
        }
        Count++;
    }

    static int Cell(float v) { float q = v / BotWorld.Cell; int c = (int)q; return q < c ? c - 1 : c; }

    /// <summary>The boxes that may come to these pixels at some frame, as bits for <see cref="Next"/>; 0: none does.</summary>
    public ulong Near(float x0, float y0, float x1, float y1)
    {
        int tx0 = Cell(x0), tx1 = Cell(x1), ty0 = Cell(y0), ty1 = Cell(y1);
        if (tx0 < -Pad || tx1 >= BotWorld.W + Pad || ty0 < -Pad || ty1 >= BotWorld.H + Pad) return ulong.MaxValue;
        var n = near; ulong some = 0;
        for (int ty = ty0; ty <= ty1; ty++)
        {
            int row = (ty + Pad) * PadW + Pad;
            for (int tx = tx0; tx <= tx1; tx++) some |= n[row + tx];
        }
        return some;
    }

    /// <summary>The first box from <paramref name="from"/> on among <paramref name="some"/> (<see cref="Near"/>'s); -1: none.</summary>
    public int Next(ulong some, int from = 0)
    {
        if (from < Last)
        {
            some &= ulong.MaxValue << from;
            if (some == 0) return -1;
            from = System.Numerics.BitOperations.TrailingZeroCount(some);
        }
        else if (some >> Last == 0) return -1;
        return from < Count ? from : -1;
    }

    /// <summary>The first box from <paramref name="from"/> on, of those <paramref name="some"/> says are near, that overlaps these
    /// pixels at frame <paramref name="t"/>; -1: none.</summary>
    public int Hit(ulong some, float x0, float y0, float x1, float y1, int t, int from = 0)
    {
        var b = box;
        for (int m = Next(some, from); m >= 0; m = Next(some, m + 1))
        {
            int i = (m * Horizon + t) * 4;
            if (x0 < b[i + 2] && x1 > b[i] && y0 < b[i + 3] && y1 > b[i + 1]) return m;
        }
        return -1;
    }

    public float Left(int m, int t) => box[(m * Horizon + t) * 4];
    public float Top(int m, int t) => box[(m * Horizon + t) * 4 + 1];
    public float Right(int m, int t) => box[(m * Horizon + t) * 4 + 2];
    public float Bottom(int m, int t) => box[(m * Horizon + t) * 4 + 3];
}
