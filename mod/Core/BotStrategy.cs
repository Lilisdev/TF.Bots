using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>What a map allows, worked out once per level and only read afterwards (user, 22/12: "it
/// needs to remain super fast and static analyses"): the travel time in frames between every two
/// standing cells (BotPaths' moves), where a falling archer lands, and the most central cell.</summary>
internal sealed class BotMapInfo
{
    const int W = 32, H = 24;
    internal const int Far = 600;
    readonly short[] landing = new short[W * H];
    readonly byte[] fall = new byte[W * H];
    readonly ushort[] time;
    internal readonly Point[] Cells;
    internal readonly int Centre;
    int N => Cells.Length;

    internal BotMapInfo(BotPaths paths)
    {
        var cells = new List<Point>();
        var index = new int[W * H];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                index[y * W + x] = -1;
                if (paths.Stand(x, y)) { index[y * W + x] = cells.Count; cells.Add(new Point(x, y)); }
            }
        Cells = cells.ToArray();
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                var land = paths.StandOrLand(BotPaths.Centre(new Point(x, y)));
                landing[y * W + x] = land is Point p ? (short)index[p.Y * W + p.X] : (short)-1;
                if (land is Point q) fall[y * W + x] = (byte)Math.Min(255, FallFrames((q.Y - y + H) % H));
            }
        // Shortest times from every cell (Dijkstra, integer costs).
        var to = new int[N][]; var cost = new int[N][];
        for (int i = 0; i < N; i++)
        {
            var t = new List<int>(); var c = new List<int>();
            foreach (var s in paths.Next(Cells[i]))
            {
                int j = index[s.To.Y * W + s.To.X];
                if (j >= 0) { t.Add(j); c.Add(Frames(Cells[i], s)); }
            }
            to[i] = t.ToArray(); cost[i] = c.ToArray();
        }
        time = new ushort[N * N];
        Array.Fill(time, (ushort)Far);
        var queue = new PriorityQueue<int, int>();
        for (int i = 0; i < N; i++)
        {
            var row = time.AsSpan(i * N, N);
            row[i] = 0; queue.Enqueue(i, 0);
            while (queue.TryDequeue(out int a, out int d))
            {
                if (d > row[a]) continue;
                for (int k = 0; k < to[a].Length; k++)
                {
                    int nd = d + cost[a][k], b = to[a][k];
                    if (nd < row[b]) { row[b] = (ushort)nd; queue.Enqueue(b, nd); }
                }
            }
        }
        long best = long.MaxValue;
        for (int j = 0; j < N; j++)
        {
            long sum = 0;
            for (int i = 0; i < N; i++) sum += time[i * N + j];
            if (sum < best) { best = sum; Centre = j; }
        }
    }

    int[]? tour;
    /// <summary>Stops all around the level, clockwise on the screen: in each eighth of a turn round its middle, the standing cell
    /// farthest from it. Fewer where an eighth has no floor. Made on first use.</summary>
    internal int[] Tour => tour ??= Around();
    int[] Around()
    {
        var best = new int[8]; var far = new float[8]; Array.Fill(best, -1);
        for (int i = 0; i < N; i++)
        {
            // In half-widths and half-heights: a level is wider than it is high.
            float dx = (Cells[i].X + 0.5f - W / 2f) / (W / 2f), dy = (Cells[i].Y + 0.5f - H / 2f) / (H / 2f);
            int eighth = (int)Math.Floor((Math.Atan2(dy, dx) + Math.PI) / (Math.PI / 4)) & 7;
            float d = dx * dx + dy * dy;
            // Only stops with a way there and back: with others in the round, the archer went to and fro between the few it could reach.
            if (d > far[eighth] && time[i * N + Centre] < Far && time[Centre * N + i] < Far) { far[eighth] = d; best[eighth] = i; }
        }
        // A round needs stops on every side: with half a turn or more between two, it is only a way to and fro.
        int gap = 0, run = 0;
        for (int k = 0; k < 16; k++) { run = best[k & 7] >= 0 ? 0 : run + 1; gap = Math.Max(gap, run); }
        return gap >= 4 ? [] : Array.FindAll(best, i => i >= 0);
    }

    static int FallFrames(int cells) => cells == 0 ? 0 : 4 + cells * 4;

    static int Frames(Point from, BotPaths.Step s)
    {
        int dx = Math.Abs(s.To.X - from.X); dx = Math.Min(dx, W - dx);
        int down = (s.To.Y - from.Y + H) % H;
        return s.How switch
        {
            BotPaths.Move.Walk => 7,
            BotPaths.Move.Jump => 14 + 5 * dx,
            _ => 5 + FallFrames(down),
        };
    }

    static int At(Vector2 p) { var c = BotPaths.CellOf(p); return c.Y * W + c.X; }

    /// <summary>The standing cell under this position (its index in Cells), -1 if none.</summary>
    internal int CellUnder(Vector2 p) => landing[At(p)];

    /// <summary>Frames from this position (falling first) to the cell; Far when out of reach.</summary>
    internal int Time(Vector2 from, int goal)
    {
        int k = At(from), a = landing[k];
        return a < 0 || goal < 0 ? Far : Math.Min(Far, fall[k] + time[a * N + goal]);
    }
}

/// <summary>What the bot is trying to do (user, 22/12: "get to a chest, get the center, get on top,
/// survive, attack ... each should be thought, they should compute as well for enemies and maybe try
/// to understand their intent"). A few times a second every strategy gets a value and a goal cell for
/// both archers; the search then pulls its lines toward the best goal (BotEval.Own, one table read a
/// candidate). It proposes, the search still decides: deaths and kills outweigh the pull.
/// Off while <see cref="BotParams.StratPull"/> is 0.</summary>
internal sealed class BotStrategy
{
    internal enum Plan : byte { None, Chest, Arrow, Centre, Top, Survive, Attack, Tour }
    const int Plans = 8, Every = 10, Past = 20;

    internal BotMapInfo? Map { get; private set; }
    internal Plan Now { get; private set; }
    internal int Goal { get; private set; } = -1;
    /// <summary>0..1: how much this goal matters now.</summary>
    internal float Pull { get; private set; }
    /// <summary>What the enemy seems to be after, and how sure (0..1).</summary>
    internal Plan FoeIntent { get; private set; }
    internal float FoeSure { get; private set; }
    internal readonly long[] Chosen = new long[Plans];

    BotPaths? mapOf;
    readonly Vector2[] foePast = new Vector2[Past];
    int foeCount, wait;

    internal void Think(BotPaths paths, in SimArcher me, in SimArcher foe, bool hasFoe, Vector2[] items, bool[] chest, int itemCount, BotParams p)
    {
        if (!ReferenceEquals(mapOf, paths)) { mapOf = paths; Map = paths.Info; stop = -1; Reset(); }
        var map = Map!;
        if (hasFoe)
        {
            // A jump in its position: another round, or another enemy.
            if (foeCount > 0 && ArrowPath.Distance(foePast[(foeCount - 1) % Past], foe.Pos) > 30f) Reset();
            foePast[foeCount++ % Past] = foe.Pos;
        }
        if (--wait > 0) return;
        wait = Every;

        int foeAt = hasFoe ? map.CellUnder(foe.Pos) : -1;
        // The nearest chest and arrow, by travel time, for each archer.
        Nearest(map, me.Pos, items, chest, itemCount, true, out int myChest, out int myChestTime);
        Nearest(map, me.Pos, items, chest, itemCount, false, out int myArrow, out int myArrowTime);
        ReadIntent(map, me, foe, hasFoe, items, chest, itemCount);
        if (Contest && hasFoe && Contested(map, me.Pos, foe.Pos, items, chest, itemCount) is int c && c >= 0)
        { myChest = map.CellUnder(items[c]); myChestTime = map.Time(me.Pos, myChest); }

        int foeArrows = hasFoe ? foe.Arrows : 0;
        Plan best = Plan.None; float bestValue = 0f; int bestGoal = -1;
        void Offer(Plan plan, float value, int goal)
        {
            if (goal < 0) return;
            if (plan == Now) value *= 1.25f;   // no zigzag between near-equal plans
            if (value > bestValue) { best = plan; bestValue = value; bestGoal = goal; }
        }
        // Ammunition first: in 406 human matches, having more arrows is what won rounds go with.
        float need = me.Arrows switch { 0 => 1f, 1 => 0.7f, 2 => 0.35f, _ => 0.15f };
        Offer(Plan.Arrow, p.StratArrow * need * Race(map, myArrowTime, foe, hasFoe, myArrow), myArrow);
        Offer(Plan.Chest, p.StratChest * (0.4f + 0.6f * need) * Race(map, myChestTime, foe, hasFoe, myChest), myChest);
        Offer(Plan.Centre, p.StratCentre, map.Centre);
        if (p.StratTour > 0f) Offer(Plan.Tour, p.StratTour, NextStop(map, me.Pos));
        if (hasFoe && foeAt >= 0)
        {
            float edge = Math.Clamp((me.Arrows - foeArrows) / 3f, -1f, 1f);
            if (me.Arrows > 0)
            {
                // Attack where it is going when that is clear, else where it is.
                int meet = FoeSure > 0.5f ? IntentGoal(map, foe, items, chest, itemCount) : -1;
                Offer(Plan.Attack, p.StratAttack * (0.5f + 0.5f * edge), meet >= 0 ? meet : foeAt);
            }
            Offer(Plan.Top, p.StratTop, Above(map, me.Pos, foeAt));
            if (foeArrows > 0 && edge < 0f) Offer(Plan.Survive, p.StratSurvive * -edge, Away(map, me.Pos, foe.Pos));
        }
        Now = best; Goal = bestGoal; Pull = Math.Min(1f, bestValue);
        Chosen[(int)best]++;
    }

    // The tour: BotMapInfo.Tour's stops in turn. A stop is passed when near, out of reach, or not reached in Patience thoughts.
    internal const int Close = 25, Patience = 18;
    int stop = -1, tried;
    internal int Stop => stop;
    int NextStop(BotMapInfo map, Vector2 me)
    {
        var tour = map.Tour;
        if (tour.Length < 2) return -1;
        if (stop < 0)
        {
            int near = BotMapInfo.Far;
            for (int i = 0; i < tour.Length; i++) if (map.Time(me, tour[i]) is int t && t < near) { near = t; stop = i; }
            if (stop < 0) return -1;
            tried = 0;
        }
        for (int k = 0; k < tour.Length; k++)
        {
            int t = map.Time(me, tour[stop]);
            if (t >= Close && t < BotMapInfo.Far && tried < Patience) { tried++; return tour[stop]; }
            stop = (stop + 1) % tour.Length; tried = 0;
        }
        return -1;
    }

    void Reset() { foeCount = 0; wait = 0; Now = Plan.None; Goal = -1; Pull = 0f; FoeIntent = Plan.None; FoeSure = 0f; }

    // Trial, off. TFBOTS_PREVIEW=chestrace: every bot; chestrace:ID: that kind alone, so that a duel can tell. On for good only if it wins more.
    static readonly string[] trials = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Split(',');
    internal static bool ContestFor(string kindId) => ContestIn(trials, kindId);
    internal static bool ContestIn(string[] words, string kindId) => Array.IndexOf(words, "chestrace") >= 0 || Array.IndexOf(words, "chestrace:" + kindId) >= 0;
    /// <summary>TFBOTS_PREVIEW=nodrags (trials): a round nothing ends any more is played as any other.</summary>
    internal static readonly bool NoDrags = Array.IndexOf(trials, "nodrags") >= 0;
    /// <summary>TFBOTS_PREVIEW=oldarrows:ID (trials): that kind knows neither the homing nor the prism arrows' rule, to be played against.</summary>
    internal static bool OldArrows(string kindId) => Array.IndexOf(trials, "oldarrows:" + kindId) >= 0;
    /// <summary>This bot races for the chest worth it, not for the nearest.</summary>
    internal bool Contest;

    internal static int Contested(BotMapInfo map, Vector2 me, Vector2 foe, Vector2[] items, bool[] chest, int n)
    {
        var at = new List<int>(); for (int k = 0; k < n; k++) if (chest[k]) at.Add(k);
        var mine = new int[at.Count]; var its = new int[at.Count];
        for (int k = 0; k < at.Count; k++) { int g = map.CellUnder(items[at[k]]); mine[k] = map.Time(me, g); its[k] = map.Time(foe, g); }
        int pick = BotChests.Pick(mine, its, (a, b) => map.Time(items[at[a]], map.CellUnder(items[at[b]])), BotMapInfo.Far);
        return pick < 0 ? -1 : at[pick];
    }

    static void Nearest(BotMapInfo map, Vector2 from, Vector2[] items, bool[] chest, int n, bool wantChest, out int goal, out int time)
    {
        goal = -1; time = BotMapInfo.Far;
        for (int k = 0; k < n; k++)
        {
            if (chest[k] != wantChest) continue;
            int g = map.CellUnder(items[k]), t = map.Time(from, g);
            if (t < time) { time = t; goal = g; }
        }
    }

    /// <summary>1 for something at hand, less when far, and little when the enemy gets there first.</summary>
    static float Race(BotMapInfo map, int mine, in SimArcher foe, bool hasFoe, int goal)
    {
        if (goal < 0 || mine >= BotMapInfo.Far) return 0f;
        float v = 90f / (90f + mine);
        if (hasFoe && map.Time(foe.Pos, goal) + 10 < mine) v *= 0.35f;
        return v;
    }

    /// <summary>The goal the enemy's last <see cref="Past"/> plans brought it nearest to, in travel time
    /// (a detour around a wall counts as progress, unlike straight distance).</summary>
    void ReadIntent(BotMapInfo map, in SimArcher me, in SimArcher foe, bool hasFoe, Vector2[] items, bool[] chest, int n)
    {
        FoeIntent = Plan.None; FoeSure = 0f;
        if (!hasFoe || foeCount < Past) return;
        var was = foePast[foeCount % Past];
        Nearest(map, foe.Pos, items, chest, n, true, out int c, out _);
        Nearest(map, foe.Pos, items, chest, n, false, out int a, out _);
        int top = 6; Plan best = Plan.None;   // less than this is no clear move
        void Test(Plan plan, int goal)
        {
            if (goal < 0) return;
            int gain = Math.Min(60, map.Time(was, goal) - map.Time(foePast[(foeCount - 1) % Past], goal));
            if (gain > top) { top = gain; best = plan; }
        }
        Test(Plan.Chest, c); Test(Plan.Arrow, a); Test(Plan.Attack, map.CellUnder(me.Pos)); Test(Plan.Centre, map.Centre);
        FoeIntent = best; FoeSure = best == Plan.None ? 0f : Math.Min(1f, top / (float)Past);
    }

    int IntentGoal(BotMapInfo map, in SimArcher foe, Vector2[] items, bool[] chest, int n)
    {
        if (FoeIntent is not (Plan.Chest or Plan.Arrow)) return -1;
        Nearest(map, foe.Pos, items, chest, n, FoeIntent == Plan.Chest, out int goal, out _);
        return goal;
    }

    /// <summary>The quickest cell 3 to 8 cells above the enemy, within 6 columns of it.</summary>
    static int Above(BotMapInfo map, Vector2 me, int foeAt)
    {
        var f = map.Cells[foeAt]; int best = -1, time = 150;
        for (int i = 0; i < map.Cells.Length; i++)
        {
            int up = f.Y - map.Cells[i].Y, dx = Math.Abs(f.X - map.Cells[i].X);
            if (up is < 3 or > 8 || Math.Min(dx, 32 - dx) > 6) continue;
            int t = map.Time(me, i);
            if (t < time) { time = t; best = i; }
        }
        return best;
    }

    /// <summary>The cell the bot reaches with the most time to spare on the enemy, not too far away.</summary>
    static int Away(BotMapInfo map, Vector2 me, Vector2 foe)
    {
        int best = -1; float spare = float.NegativeInfinity;
        for (int i = 0; i < map.Cells.Length; i++)
        {
            int mine = map.Time(me, i);
            if (mine > 120) continue;
            float s = Math.Min(200, map.Time(foe, i)) - 1.5f * mine;
            if (s > spare) { spare = s; best = i; }
        }
        return best;
    }
}
