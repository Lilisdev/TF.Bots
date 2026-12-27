using System;
using System.Collections.Generic;
using System.Linq;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Exact platform planner on the bot's forward model (BotSim): the input sequence, frame
/// by frame, that brings the archer from its exact state to stand in a target cell. Actions per
/// frame: run left/right/none × jump held or not (a press on its first frame, so variable jumps
/// come from how long it is held), drop through a jump-through, and a dodge in any of the 8
/// directions (a ground dodge down-diagonal is the slide; a jump within its grace frames is the
/// hyperdash). Wrap, solids and jump-throughs are BotSim's own; a frame whose archer a moving
/// block would crush, or a flying arrow would hit (not dodging), is cut.
///
/// Two parts. (1) A local A* search over frames from the exact state: every state is simulated
/// exactly, states are merged on a grid (1 px, 1/4 px/frame, all flags and counters), the
/// estimate never overestimates, so the plan found is the fastest one up to that merge. (2) For
/// targets out of the local search's budget, a per-map reachability graph between standing
/// cells: its edges are input primitives (walks, jumps of many heights and drifts, drops, full,
/// cancelled and hyperdash dodges) simulated exactly from an archer standing still in the middle
/// of each cell, the fastest per landing cell; the route is the graph's shortest one (Dijkstra,
/// in frames), each edge replayed exactly from the real state and repaired by the local search
/// when the real state lands elsewhere. The result is always an exactly simulated sequence; it is
/// the fastest within the local search's reach, and approximately the fastest beyond it.</summary>
internal sealed partial class BotPlatform
{
    /// <summary>The bot's navigation uses this planner (BotInput.PathMacro, Bot.Arena --nav
    /// platform) instead of the tile path-finder (BotPaths), once the map's graph is made. On
    /// because Bot.Arena's `test` passes (docs/bot.md).</summary>
    public static bool Enabled = true;

    const int W = BotWorld.W, H = BotWorld.H;
    internal const byte ActMoveJump = 6, ActDrop = 6, ActDodge = 7, ActCount = 15;
    public bool AllowDodge = true;
    /// <summary>A jump during a dodge's grace frames (the hyperdash) is allowed (off: tests compare).</summary>
    public bool AllowHyper = true;
    /// <summary>A new DODGE press during a dodge ends it with its speed kept (the game's
    /// DodgingUpdate; with the stick held the same way the speed then decays by 0.03 a frame
    /// only: the dodge-cancel slide). Off: tests compare with full dodges only.</summary>
    public bool AllowCancel = true;
    /// <summary>States the local search may expand, and its deepest frame.</summary>
    public int LocalBudget = 20000, LocalDepth = 90;
    /// <summary>The deepest frame of a graph edge's primitive.</summary>
    public int EdgeDepth = 90;

    readonly BotWorld world;
    readonly BotPaths stand;
    public BotPlatform(BotWorld world, BotPaths stand) { this.world = world; this.stand = stand; }

    /// <summary>Movement techniques a plan uses (reports and tests).</summary>
    [Flags]
    public enum Technique { None = 0, Run = 1, Jump = 2, Drop = 4, Dodge = 8, Hyperdash = 16, DodgeCancel = 32 }

    public static string Name(Technique t) => t == Technique.None ? "stand" : string.Join("+", new[]
    {
        (Technique.Run, "run"), (Technique.Jump, "jump"), (Technique.Drop, "drop"), (Technique.Dodge, "full dodge"),
        (Technique.Hyperdash, "hyperdash"), (Technique.DodgeCancel, "dodge-cancel slide"),
    }.Where(p => (t & p.Item1) != 0).Select(p => p.Item2));

    /// <summary>A plan: one action per frame (<see cref="Input"/>), and the exact end state.</summary>
    public sealed class Plan
    {
        public byte[] Acts = Array.Empty<byte>();
        public int Frames => Acts.Length;
        public SimArcher End;
        public bool Graph;
        /// <summary>The techniques the plan uses, replayed from its start. A dodge counts as a
        /// full dodge only when it runs to its end (not cut by a cancel or a hyperdash).</summary>
        public Technique Techniques(BotWorld w, SimArcher start, bool pj, bool pd)
        {
            var used = Technique.None;
            var a = start;
            foreach (var act in Acts)
            {
                var i = Input(act, ref pj, ref pd);
                bool wasDodging = a.Dodging;
                if (a.Dodging && a.Grace > 0 && i.JumpPressed) used |= Technique.Hyperdash;
                else if (a.Dodging && i.DodgePressed) used |= Technique.DodgeCancel;
                else if (!a.Dodging && i.JumpPressed && a.Grace > 0) used |= i.MoveY == 1 && i.MoveX == 0 && a.OnGround ? Technique.Drop : Technique.Jump;
                if (!a.Dodging && i.MoveX != 0 && !i.DodgeCheck) used |= Technique.Run;
                BotSim.Step(w, ref a, i, out _);
                if (wasDodging && !a.Dodging && !i.DodgePressed && !(i.JumpPressed)) used |= Technique.Dodge;
            }
            return used;
        }
    }

    /// <summary>The buttons of an action, with the press edges made from the previous frame's.</summary>
    public static SimInput Input(byte act, ref bool prevJump, ref bool prevDodge)
    {
        var i = new SimInput();
        if (act < ActMoveJump) { i.MoveX = act % 3 - 1; i.Jump = act >= 3; }
        else if (act == ActDrop) { i.MoveY = 1; i.Jump = true; }
        else
        {
            var (dx, dy) = BotMacro.Eight[act - ActDodge];
            i.Aim = Vector2.Normalize(new Vector2(dx, dy)); i.MoveX = dx; i.MoveY = dy > 0 ? 1 : 0; i.DodgeCheck = true;
        }
        i.JumpPressed = i.Jump && !prevJump; i.DodgePressed = i.DodgeCheck && !prevDodge;
        prevJump = i.Jump; prevDodge = i.DodgeCheck;
        return i;
    }

    /// <summary>Flying arrows to keep out of: position per frame (index 0 = after the first
    /// frame), as BotSearch's.</summary>
    public readonly List<Vector2[]> Arrows = new();

    // ---------------------------------------------------------------- local search

    struct Node { public SimArcher A; public bool Pj, Pd; public int Parent; public byte Act; public short Depth; }
    readonly List<Node> nodes = new();
    readonly Dictionary<ulong, int> bestDepth = new();
    readonly PriorityQueue<int, long> open = new();
    public int Expanded, MaxDepthSeen, LastLocalExpanded, LastLocalDepth;
    /// <summary>Why the last PlanTo found nothing (tests).</summary>
    public string Failure = "";

    /// <summary>The merge grid: 1 px, 1/4 px a frame, every flag and counter (the cooldown in
    /// steps of 5 frames).</summary>
    static ulong Key(in SimArcher a, bool pj, bool pd)
    {
        const float q = 1f, v = 4f;
        ulong h = 1469598103934665603UL;
        void Mix(long x) { h = (h ^ (ulong)x) * 1099511628211UL; }
        Mix((long)Math.Round(a.Pos.X * q)); Mix((long)Math.Round(a.Pos.Y * q));
        Mix((long)Math.Round(a.Speed.X * v)); Mix((long)Math.Round(a.Speed.Y * v));
        Mix((a.OnGround ? 1 : 0) | (a.Dodging ? 2 : 0) | (a.DodgeCooldown ? 4 : 0) | (a.CanVarJump ? 8 : 0) | (a.Sliding ? 16 : 0) | (pj ? 32 : 0) | (pd ? 64 : 0));
        Mix(a.Grace | (a.DodgeEnd << 8) | (a.DodgeStall << 16));
        Mix((a.CooldownLeft + 4) / 5);
        return h;
    }

    /// <summary>The estimate: the fastest the archer can move in a frame with the allowed
    /// actions. Running and jumping: 2 px/frame across (run 1.5 + the jump's 0.5), a fast fall
    /// 3.5 down, a jump 3.2 up; with dodges, a sliding dodge's 7.7 across and a dodge's 5.5 up
    /// or down. Never above the true frames left, so the plan found is the fastest (A*).</summary>
    int Bound(Vector2 p, Point target)
    {
        var c = BotPaths.Centre(target);
        float dx = Math.Abs(BotWorld.Delta(c.X - p.X, BotWorld.Width)) - 5f, dyS = BotWorld.Delta(c.Y - p.Y, BotWorld.Height);
        float dy = Math.Abs(dyS) - 5f;
        float ex = AllowDodge ? 7.7f : 2f, ey = AllowDodge ? 5.5f : dyS > 0f ? 3.5f : 3.2f;
        return (int)Math.Max(Math.Max(dx, 0f) / ex, Math.Max(dy, 0f) / ey);
    }

    /// <summary>Standing (on the ground, not dodging) in a cell.</summary>
    public static bool StandsIn(in SimArcher a, Point cell) => a.OnGround && !a.Dodging && BotPaths.CellOf(a.Pos) == cell;

    /// <summary>One frame of the archer at frame <paramref name="t"/> of a plan: false when it
    /// dies (crushed by a moving block, hit by an arrow while not dodging).</summary>
    bool Step(ref SimArcher a, in SimInput input, int t)
    {
        world.T = t;
        if (world.HasMovers)
        {
            if (world.RiddenBy(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f, t, out var carried) >= 0) a.Pos += carried;
            if (world.MoverBox(a.Pos.X - 3f, a.Pos.Y - 5f, a.Pos.X + 3f, a.Pos.Y + 7f, t + 1)) { world.T = 0; return false; }
        }
        BotSim.Step(world, ref a, input, out _);
        world.T = 0;
        // The model can push the body into a solid in a few corners (a drop-through with a
        // solid tile beside the jump-through): such a frame is never part of a plan.
        if (world.SolidBox(a.Pos.X - 4f, a.Pos.Y - 6f, a.Pos.X + 4f, a.Pos.Y + 8f)) return false;
        foreach (var path in Arrows)
            if (t < path.Length && !a.Dodging && BotSim.ArrowHits(a.Pos, path[t], a.Ducking)) return false;
        return true;
    }

    /// <summary>A* over frames (one frame = cost 1, <see cref="Bound"/> as the estimate) from the
    /// state to stand in <paramref name="target"/>: the fastest plan up to the merge grid; null
    /// when not found within the budget.</summary>
    Plan? Local(in SimArcher start, bool pj, bool pd, Point target, int budget, int depth)
    {
        nodes.Clear(); bestDepth.Clear(); open.Clear(); Expanded = 0; MaxDepthSeen = 0;
        nodes.Add(new Node { A = start, Pj = pj, Pd = pd, Parent = -1 });
        bestDepth[Key(start, pj, pd)] = 0;
        open.Enqueue(0, Priority(0, Bound(start.Pos, target), 0));
        while (open.TryDequeue(out int ni, out _) && Expanded < budget)
        {
            var n = nodes[ni];
            if (StandsIn(n.A, target)) return Build(ni);
            if (n.Depth >= depth) continue;
            Expanded++;
            if (n.Depth > MaxDepthSeen) MaxDepthSeen = n.Depth;
            bool onThru = n.A.OnGround && world.OnThru(n.A.Pos.X - 4f, n.A.Pos.X + 4f, n.A.Pos.Y + 8f);
            bool canDodge = AllowDodge && !n.A.Dodging && !n.A.DodgeCooldown && !n.Pd;
            // Holding jump changes nothing when it can neither jump (no grace, or still held)
            // nor slow the fall (the variable jump): those actions are skipped.
            bool jumpMatters = (n.A.Grace > 0 && !n.Pj) || (!n.A.OnGround && n.A.CanVarJump && n.A.Speed.Y <= 1f && n.Pj);
            for (byte act = 0; act < ActCount; act++)
            {
                if (act == ActDrop && !onThru) continue;
                if (act >= 3 && act < ActMoveJump && !jumpMatters) continue;
                if (n.A.Dodging)
                {
                    // A dodge ignores the stick: release (1), a jump (3-5, the hyperdash with
                    // grace), DODGE held (one action: the stall, or a new press that ends it).
                    if (act == 0 || act == 2 || act == ActDrop || (act > ActDodge)) continue;
                    if (act >= 3 && act < ActMoveJump && !(n.A.Grace > 0 && !n.Pj)) continue;
                }
                else if (act >= ActDodge && !canDodge) continue;
                var a = n.A; bool cj = n.Pj, cd = n.Pd;
                var input = Input(act, ref cj, ref cd);
                if (!AllowHyper && a.Dodging && input.JumpPressed) continue;
                if (!AllowCancel && a.Dodging && input.DodgePressed) continue;
                if (!Step(ref a, input, n.Depth)) continue;
                int d = n.Depth + 1;
                ulong key = Key(a, cj, cd);
                if (bestDepth.TryGetValue(key, out int old) && old <= d) continue;
                bestDepth[key] = d;
                int child = nodes.Count;
                nodes.Add(new Node { A = a, Pj = cj, Pd = cd, Parent = ni, Act = act, Depth = (short)d });
                open.Enqueue(child, Priority(d, Bound(a.Pos, target), child));
            }
        }
        return null;
    }

    /// <summary>f = g + h first, then deeper first (closer to a goal), then the order made
    /// (deterministic ties).</summary>
    static long Priority(int g, int h, int index) => ((long)(g + h) << 40) | ((long)(1023 - Math.Min(g, 1023)) << 28) | (uint)(index & 0xFFFFFFF);

    Plan Build(int ni)
    {
        int len = nodes[ni].Depth;
        var acts = new byte[len];
        var end = nodes[ni].A;
        for (int i = ni; nodes[i].Parent >= 0; i = nodes[i].Parent) acts[nodes[i].Depth - 1] = nodes[i].Act;
        return new Plan { Acts = acts, End = end };
    }

    // ---------------------------------------------------------------- graph

    internal sealed class Edge { public Point To; public Plan Plan = null!; }
    readonly Dictionary<Point, List<Edge>> edges = new();
    public int GraphNodes => edges.Count;

    /// <summary>An archer standing still in the middle of a cell (the graph's start states).</summary>
    public static SimArcher Standing(Point c) => new()
    {
        Pos = BotPaths.Centre(c), OnGround = true, Grace = BotSim.JumpGrace, Facing = 1,
    };

    /// <summary>The edges out of a standing cell (made on first use, kept for the map): every
    /// input primitive (<see cref="Primitives"/>), simulated exactly from an archer standing
    /// still at three places in the cell until it stands in another cell (at most
    /// <see cref="EdgeDepth"/> frames); a primitive that lands in the same cell from all three is
    /// an edge (its frames: the slowest of the three); the fastest per landing cell is kept.</summary>
    internal List<Edge> EdgesOf(Point c)
    {
        if (edges.TryGetValue(c, out var list)) return list;
        var builder = new CellBuilder(this, c);
        while (!builder.Done) builder.Next();
        return edges[c] = builder.Edges();
    }

    /// <summary>A cell's edges made one primitive at a time (the mod spreads them over its plans).</summary>
    sealed class CellBuilder
    {
        readonly BotPlatform p;
        public readonly Point Cell;
        readonly IEnumerator<Func<int, SimArcher, byte>> prims;
        readonly Dictionary<Point, byte[]> best = new();
        readonly List<byte> acts = new();
        readonly SimArcher s0;
        public bool Done;

        public CellBuilder(BotPlatform p, Point c)
        {
            this.p = p; Cell = c;
            s0 = Standing(c);
            bool grounded = BotSim.Grounded(p.world, s0.Pos);
            prims = p.Primitives(grounded && p.world.OnThru(s0.Pos.X - 4f, s0.Pos.X + 4f, s0.Pos.Y + 8f)).GetEnumerator();
            Done = !grounded;
        }

        /// <summary>Simulates the next primitive; returns the frames simulated.</summary>
        public int Next()
        {
            if (Done || !prims.MoveNext()) { Done = true; return 0; }
            var prim = prims.Current;
            int steps = 0;
            Point? landed = null; int frames = 0; byte[]? keep = null;
            foreach (float off in StartOffsets)
            {
                var s = s0; s.Pos.X = BotWorld.WrapX(s.Pos.X + off);
                if (!BotSim.Grounded(p.world, s.Pos) || p.world.SolidBox(s.Pos.X - 4f, s.Pos.Y - 6f, s.Pos.X + 4f, s.Pos.Y + 8f)) continue;
                s.OnGround = true;
                acts.Clear();
                var a = s; bool pj = false, pd = false; Point? got = null;
                for (int t = 0; t < p.EdgeDepth; t++)
                {
                    byte act = prim(t, a);
                    var input = Input(act, ref pj, ref pd);
                    steps++;
                    if (!p.Step(ref a, input, t)) break;
                    acts.Add(act);
                    if (a.OnGround && !a.Dodging && BotPaths.CellOf(a.Pos) != Cell) { got = BotPaths.CellOf(a.Pos); break; }
                }
                if (got is not Point g || !p.stand.Stand(g.X, g.Y) || (landed is Point l && l != g)) { landed = null; keep = null; break; }
                landed = g;
                if (acts.Count >= frames) { frames = acts.Count; keep = acts.ToArray(); }
            }
            if (landed is Point to && keep != null && (!best.TryGetValue(to, out var old) || old.Length > keep.Length)) best[to] = keep;
            return steps;
        }

        public List<Edge> Edges()
        {
            var list = new List<Edge>();
            foreach (var kv in best) list.Add(new Edge { To = kv.Key, Plan = new Plan { Acts = kv.Value } });
            // Fixed order (the dictionary's order must not reach a decision).
            list.Sort((x, y) => x.Plan.Frames != y.Plan.Frames ? x.Plan.Frames.CompareTo(y.Plan.Frames) : (x.To.Y * W + x.To.X).CompareTo(y.To.Y * W + y.To.X));
            return list;
        }
    }

    /// <summary>Where in its cell the graph's archer starts (px from the middle).</summary>
    static readonly float[] StartOffsets = { -3f, 0f, 3f };

    static byte Act(int moveX, bool jump) => (byte)(moveX + 1 + (jump ? 3 : 0));

    /// <summary>The graph's input primitives (an action per frame from the frame and state):
    /// walk; walk off a ledge; jumps (straight or with a run-up of 0-8 frames, jump held 1-20
    /// frames, the stick held one way after a delay of 0-16 frames); drops through a jump-through
    /// (then the stick); dodges in 8 directions (full, or cancelled after 2-10 frames, or a
    /// hyperdash with a jump after 1-4 frames), the stick held one way after.</summary>
    IEnumerable<Func<int, SimArcher, byte>> Primitives(bool onThru)
    {
        int[] dirs = { -1, 0, 1 };
        foreach (int d in new[] { -1, 1 }) yield return (t, a) => Act(d, false);
        foreach (int run in new[] { 0, 4, 8 })
            foreach (int d0 in run == 0 ? new[] { 0 } : new[] { -1, 1 })
                foreach (int hold in new[] { 1, 3, 6, 9, 12, 15, 20 })
                    foreach (int air in dirs)
                        foreach (int delay in new[] { 0, 4, 8, 16 })
                        {
                            if (air == 0 && delay > 0) continue;
                            yield return (t, a) => t < run ? Act(d0, false)
                                : Act(t - run >= delay ? air : run > 0 ? d0 : 0, t - run < hold);
                        }
        if (onThru)
            foreach (int air in dirs)
                foreach (int delay in new[] { 0, 6 })
                    yield return (t, a) => t == 0 ? (byte)ActDrop : Act(t >= delay ? air : 0, false);
        if (!AllowDodge) yield break;
        for (int k = 0; k < 8; k++)
        {
            byte dodge = (byte)(ActDodge + k);
            foreach (int air in dirs)
            {
                // Full dodge, then the stick.
                yield return (t, a) => t == 0 ? dodge : Act(air, false);
                if (AllowCancel)
                    foreach (int cancel in new[] { 2, 4, 6, 10 })
                        yield return (t, a) => t == 0 || t == cancel ? dodge : Act(air, false);
                if (AllowHyper)
                    foreach (int jumpAt in new[] { 1, 2, 4 })
                        foreach (int hold in new[] { 1, 6, 14 })
                            yield return (t, a) => t == 0 ? dodge : Act(air, t >= jumpAt && t < jumpAt + hold);
            }
        }
    }

    int buildNext;
    CellBuilder? building;
    /// <summary>The graph is made for every standing cell.</summary>
    public bool Complete => buildNext >= W * H;

    /// <summary>Makes more of the graph: primitives are simulated until about
    /// <paramref name="steps"/> frames were (the mod spreads the graph's cost over its plans;
    /// a count, never a clock, so the same level has the same graph at the same frame).</summary>
    public void BuildSome(int steps)
    {
        while (buildNext < W * H && steps > 0)
        {
            if (building == null)
            {
                var c = new Point(buildNext % W, buildNext / W);
                if (!stand.Stand(c.X, c.Y) || edges.ContainsKey(c)) { buildNext++; continue; }
                building = new CellBuilder(this, c);
            }
            steps -= Math.Max(1, building.Next());
            if (building.Done) { edges[building.Cell] = building.Edges(); building = null; buildNext++; }
        }
    }

    /// <summary>Simulated frames of the graph made for each plan.</summary>
    internal const int StepsAPlan = 2000;
    readonly object making = new(); int owed, lookedAt = -1; bool ready;

    /// <summary>On the game's thread, before a plan at <paramref name="frame"/>: the graph was whole once every share owed before this frame
    /// was made. Looked at once a frame, so that how fast another thread goes changes no answer: a graph made whole by one bot's
    /// share serves every bot from the next frame.</summary>
    internal bool Ready(int frame)
    {
        if (ready || frame == lookedAt) return ready;
        lookedAt = frame; Make();
        return ready = Complete;
    }

    /// <summary>One more share, made by the next <see cref="Make"/>. Never waits for one being made.</summary>
    internal void Owe() => System.Threading.Interlocked.Increment(ref owed);

    /// <summary>Makes the shares owed, on whichever thread; which one makes them changes nothing in the graph.</summary>
    internal void Make()
    {
        lock (making)
            while (System.Threading.Volatile.Read(ref owed) > 0) { System.Threading.Interlocked.Decrement(ref owed); BuildSome(StepsAPlan); }
    }

    /// <summary>The reachable standing cell nearest to <paramref name="goal"/> (wrapped tile
    /// distance; ties: the graph's nearer one, then the lower index), null when none.</summary>
    public Point? NearestReachable(Point from, Vector2 goal)
    {
        var g = BotPaths.CellOf(goal);
        Point? best = null; int bestD = int.MaxValue;
        foreach (var c in Reachable(from))
        {
            int dx = Math.Abs(c.X - g.X), dy = Math.Abs(c.Y - g.Y);
            int d = Math.Min(dx, W - dx) + Math.Min(dy, H - dy);
            if (d < bestD || (d == bestD && best is Point b && (c.Y * W + c.X) < (b.Y * W + b.X))) { best = c; bestD = d; }
        }
        return best;
    }

    /// <summary>Builds every standing cell's edges now (Bot.Arena; the mod builds them as needed).</summary>
    public void BuildAll()
    {
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) if (stand.Stand(x, y)) EdgesOf(new Point(x, y));
        building = null; buildNext = W * H;
    }

    /// <summary>Shortest route in the graph (frames), as the list of cells after the start.</summary>
    public List<Point>? Route(Point from, Point to, out int frames)
    {
        frames = 0;
        var dist = new Dictionary<Point, int> { [from] = 0 };
        var prev = new Dictionary<Point, Point>();
        var pq = new PriorityQueue<Point, long>();
        pq.Enqueue(from, 0);
        while (pq.TryDequeue(out var c, out long pr))
        {
            int d = (int)(pr >> 20);
            if (d > dist[c]) continue;
            if (c == to) break;
            foreach (var e in EdgesOf(c))
            {
                int nd = d + e.Plan.Frames;
                if (dist.TryGetValue(e.To, out int old) && old <= nd) continue;
                dist[e.To] = nd; prev[e.To] = c;
                pq.Enqueue(e.To, ((long)nd << 20) | (uint)(e.To.Y * W + e.To.X));
            }
        }
        if (!dist.TryGetValue(to, out frames)) return null;
        var route = new List<Point>();
        for (var c = to; c != from; c = prev[c]) route.Add(c);
        route.Reverse();
        return route;
    }

    /// <summary>The cells the graph reaches from <paramref name="from"/> (model-reachable targets).</summary>
    public HashSet<Point> Reachable(Point from)
    {
        if (reachFrom == from && reach != null) return reach;
        reachFrom = from;
        var seenCells = new HashSet<Point> { from };
        var q = new Queue<Point>(); q.Enqueue(from);
        while (q.Count > 0)
            foreach (var e in EdgesOf(q.Dequeue()))
                if (seenCells.Add(e.To)) q.Enqueue(e.To);
        return reach = seenCells;
    }
    Point reachFrom = new(-1, -1);
    HashSet<Point>? reach;

    // ---------------------------------------------------------------- planning

    /// <summary>The plan from the exact state to stand in <paramref name="target"/>: the local
    /// search's when it finds one, else the graph's route replayed (and repaired) exactly. Null
    /// when the target cannot be reached.</summary>
    public Plan? PlanTo(in SimArcher start, bool pj, bool pd, Point target)
    {
        Failure = "";
        if (!stand.Stand(target.X, target.Y)) { Failure = "target is no standing cell"; return null; }
        var local = Local(start, pj, pd, target, LocalBudget, LocalDepth);
        LastLocalExpanded = Expanded; LastLocalDepth = MaxDepthSeen;
        if (local != null) return local;
        return ViaGraph(start, pj, pd, target);
    }

    Plan? ViaGraph(SimArcher a, bool pj, bool pd, Point target)
    {
        // Start from the cell the archer stands in, or the first one it lands in.
        var acts = new List<byte>();
        if (!(a.OnGround && !a.Dodging))
        {
            // Let go of the buttons until it lands.
            for (int t = 0; t < 120 && !(a.OnGround && !a.Dodging); t++)
            {
                var input = Input(1, ref pj, ref pd);
                if (!Step(ref a, input, acts.Count)) return null;
                acts.Add(1);
            }
            if (!(a.OnGround && !a.Dodging)) { Failure = "did not land"; return null; }
        }
        // A* over hops from the real state: a hop is a primitive simulated exactly from a
        // standing state until it stands in another cell; a hop node's cost is its frames so far,
        // its estimate the graph's frames from its cell to the target. Landing states are merged
        // by cell and speed (the fastest kept). A node with no hop out first lets go until it
        // stands still.
        var toTarget = DistancesTo(target);
        if (!toTarget.ContainsKey(BotPaths.CellOf(a.Pos))) { Failure = "target not reachable in the graph"; return null; }
        hops.Clear(); hopOpen.Clear(); hopSeen.Clear();
        hops.Add(new Hop { A = a, Pj = pj, Pd = pd, Parent = -1, Acts = acts.ToArray(), Frames = acts.Count });
        hopOpen.Enqueue(0, toTarget[BotPaths.CellOf(a.Pos)] + acts.Count);
        int expanded = 0;
        while (hopOpen.TryDequeue(out int hi, out _) && expanded < HopBudget)
        {
            var h = hops[hi];
            var at = BotPaths.CellOf(h.A.Pos);
            if (at == target) return new Plan { Acts = HopActs(hi), End = h.A, Graph = true };
            expanded++;
            bool any = false;
            foreach (var (end, ej, ed, hopActs) in HopsFrom(h.A, h.Pj, h.Pd, at, h.Frames, toTarget))
            {
                var cell = BotPaths.CellOf(end.Pos);
                ulong key = ((ulong)(uint)(cell.Y * W + cell.X) << 32) | (uint)((int)Math.Round(end.Speed.X * 2f) & 0xFFFF);
                int frames = h.Frames + hopActs.Length;
                if (hopSeen.TryGetValue(key, out int old) && old <= frames) continue;
                hopSeen[key] = frames;
                hops.Add(new Hop { A = end, Pj = ej, Pd = ed, Parent = hi, Acts = hopActs, Frames = frames });
                hopOpen.Enqueue(hops.Count - 1, frames + toTarget[cell]);
                any = true;
            }
            if (!any && !h.Settled)
            {
                var c = h.A; bool cj = h.Pj, cd = h.Pd; var settle = new List<byte>();
                if (Settle(ref c, ref cj, ref cd, settle, h.Frames) && toTarget.TryGetValue(BotPaths.CellOf(c.Pos), out int rest))
                {
                    hops.Add(new Hop { A = c, Pj = cj, Pd = cd, Parent = hi, Acts = settle.ToArray(), Frames = h.Frames + settle.Count, Settled = true });
                    hopOpen.Enqueue(hops.Count - 1, h.Frames + settle.Count + rest);
                }
            }
        }
        Failure = $"no hop path within {HopBudget} hops";
        return null;
    }

    struct Hop { public SimArcher A; public bool Pj, Pd, Settled; public int Parent, Frames; public byte[] Acts; }
    readonly List<Hop> hops = new();
    readonly PriorityQueue<int, int> hopOpen = new();
    readonly Dictionary<ulong, int> hopSeen = new();
    /// <summary>Hop nodes the graph search may expand.</summary>
    public int HopBudget = 400;

    byte[] HopActs(int hi)
    {
        var chain = new List<byte[]>();
        for (int i = hi; i >= 0; i = hops[i].Parent) chain.Add(hops[i].Acts);
        chain.Reverse();
        var all = new List<byte>();
        foreach (var c in chain) all.AddRange(c);
        return all.ToArray();
    }

    /// <summary>Graph frames from every cell to <paramref name="target"/> (Dijkstra on the
    /// reversed edges; the graph must be complete), kept for the last target.</summary>
    Dictionary<Point, int> DistancesTo(Point target)
    {
        if (distTarget == target && distTo != null) return distTo;
        if (reverse == null)
        {
            BuildAll();
            reverse = new Dictionary<Point, List<(Point from, int frames)>>();
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    var c = new Point(x, y);
                    if (!stand.Stand(x, y)) continue;
                    foreach (var e in EdgesOf(c))
                    {
                        if (!reverse.TryGetValue(e.To, out var l)) reverse[e.To] = l = new List<(Point, int)>();
                        l.Add((c, e.Plan.Frames));
                    }
                }
        }
        var dist = new Dictionary<Point, int> { [target] = 0 };
        var pq = new PriorityQueue<Point, long>();
        pq.Enqueue(target, 0);
        while (pq.TryDequeue(out var c, out long pr))
        {
            int d = (int)(pr >> 20);
            if (d > dist[c]) continue;
            if (!reverse.TryGetValue(c, out var ins)) continue;
            foreach (var (from, frames) in ins)
            {
                int nd = d + frames;
                if (dist.TryGetValue(from, out int old) && old <= nd) continue;
                dist[from] = nd;
                pq.Enqueue(from, ((long)nd << 20) | (uint)(from.Y * W + from.X));
            }
        }
        distTarget = target; distTo = dist;
        return dist;
    }
    Dictionary<Point, List<(Point from, int frames)>>? reverse;
    Point distTarget = new(-1, -1);
    Dictionary<Point, int>? distTo;

    readonly List<byte> hopBuffer = new();
    readonly Dictionary<Point, (SimArcher end, bool pj, bool pd, byte[] acts)> hopLand = new();

    /// <summary>The hops out of a standing state: every primitive simulated exactly from it
    /// (frame <paramref name="t0"/> of the plan) until it stands in another standing cell the
    /// graph connects to the target; the fastest per landing cell.</summary>
    List<(SimArcher end, bool pj, bool pd, byte[] acts)> HopsFrom(SimArcher a, bool pj, bool pd, Point at, int t0, Dictionary<Point, int> toTarget)
    {
        hopLand.Clear();
        bool onThru = a.OnGround && world.OnThru(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f);
        foreach (var prim in Primitives(onThru))
        {
            hopBuffer.Clear();
            var b = a; bool bj = pj, bd = pd;
            for (int t = 0; t < EdgeDepth; t++)
            {
                byte act = prim(t, b);
                var input = Input(act, ref bj, ref bd);
                if (!Step(ref b, input, t0 + t)) break;
                hopBuffer.Add(act);
                if (b.OnGround && !b.Dodging && BotPaths.CellOf(b.Pos) != at)
                {
                    var g = BotPaths.CellOf(b.Pos);
                    if (stand.Stand(g.X, g.Y) && toTarget.ContainsKey(g) && (!hopLand.TryGetValue(g, out var old) || old.acts.Length > hopBuffer.Count))
                        hopLand[g] = (b, bj, bd, hopBuffer.ToArray());
                    break;
                }
            }
        }
        var list = new List<(SimArcher, bool, bool, byte[])>(hopLand.Count);
        // Fixed order (the dictionary's order must not reach a decision).
        foreach (var kv in System.Linq.Enumerable.OrderBy(hopLand, kv => kv.Key.Y * W + kv.Key.X)) list.Add(kv.Value);
        return list;
    }

    /// <summary>Lets go of every button until the archer stands still (at most 40 frames):
    /// false, with nothing kept, if it dies or does not stand still on a standing cell.</summary>
    bool Settle(ref SimArcher a, ref bool pj, ref bool pd, List<byte> acts, int t0)
    {
        var b = a; bool bj = pj, bd = pd;
        int start = acts.Count;
        for (int t = 0; t < 40 && !(b.OnGround && !b.Dodging && b.Speed.X == 0f && !bj && !bd); t++)
        {
            var input = Input(1, ref bj, ref bd);
            if (!Step(ref b, input, t0 + t)) { acts.RemoveRange(start, acts.Count - start); return false; }
            acts.Add(1);
        }
        var cell = BotPaths.CellOf(b.Pos);
        if (!(b.OnGround && !b.Dodging && b.Speed.X == 0f) || !stand.Stand(cell.X, cell.Y)) { acts.RemoveRange(start, acts.Count - start); return false; }
        a = b; pj = bj; pd = bd;
        return true;
    }

    /// <summary>Replays a plan: the end state, and false if any frame dies or leaves the
    /// archer's body overlapping a solid (a plan never should).</summary>
    public bool Replay(SimArcher a, bool pj, bool pd, Plan plan, out SimArcher end)
    {
        for (int t = 0; t < plan.Acts.Length; t++)
        {
            var input = Input(plan.Acts[t], ref pj, ref pd);
            if (!Step(ref a, input, t)) { end = a; return false; }
            if (world.SolidBox(a.Pos.X - 4f, a.Pos.Y - 6f, a.Pos.X + 4f, a.Pos.Y + 8f)) { end = a; return false; }
        }
        end = a;
        return true;
    }

    // Navigation (the search's bonus move): the last answer, kept while the archer and the
    // target stay in the same cells.
    Point navFrom = new(-1, -1), navTo = new(-1, -1);
    BotMacro? navMacro;
    /// <summary>The navigation's local search budget (states; a plan at most every 4 frames).</summary>
    public int NavLocalBudget = 300;

    /// <summary>The navigation step toward the reachable standing cell nearest to
    /// <paramref name="goal"/>, as the macro-action the search gives its bonus to: the local
    /// search's exact plan when the target is within <see cref="NavLocalBudget"/>, else the
    /// first edge of the graph's fastest route (its primitive, simulated from the middle of the
    /// cell). Null in the air, while the graph is being made (<paramref name="buildSteps"/> more
    /// frames of it per call; the caller keeps the tile path-finder until then), or with no route.</summary>
    public BotMacro? NavMacro(in SimArcher me, Vector2 goal, int buildSteps)
    {
        if (!Complete) { BuildSome(buildSteps); if (!Complete) return null; }
        if (!me.OnGround || me.Dodging) return null;
        var from = BotPaths.CellOf(me.Pos);
        if (!stand.Stand(from.X, from.Y)) return null;
        if (NearestReachable(from, goal) is not Point to || to == from) return null;
        if (from == navFrom && to == navTo) return navMacro;
        navFrom = from; navTo = to;
        var local = Local(me, false, false, to, NavLocalBudget, LocalDepth);
        if (local != null) return navMacro = FirstMacro(local);
        var route = Route(from, to, out _);
        if (route == null || route.Count == 0) return navMacro = null;
        var edge = EdgesOf(from).Find(e => e.To == route[0]);
        return navMacro = edge != null ? FirstMacro(edge.Plan) : null;
    }

    /// <summary>The plan's start as the macro-action the search gives its navigation bonus to.</summary>
    public static BotMacro FirstMacro(Plan plan)
    {
        if (plan.Acts.Length == 0) return new BotMacro(BotMacro.Kind.Idle);
        byte first = plan.Acts[0];
        if (first >= ActDodge)
        {
            var (dx, dy) = BotMacro.Eight[first - ActDodge];
            // A ground slide followed by a jump: the hyperdash macro (down-diagonal only).
            bool jumpSoon = false;
            for (int t = 1; t < Math.Min(plan.Acts.Length, BotSim.DodgeGrace); t++) if (plan.Acts[t] >= 3 && plan.Acts[t] < ActMoveJump) { jumpSoon = true; break; }
            if (jumpSoon && dy > 0 && dx != 0) return new BotMacro(BotMacro.Kind.Hyper, dx, 1);
            return new BotMacro(BotMacro.Kind.Dodge, dx, dy);
        }
        if (first == ActDrop) return new BotMacro(BotMacro.Kind.Drop);
        int mx = first % 3 - 1;
        if (first >= 3)
        {
            int held = 0;
            while (held < plan.Acts.Length && plan.Acts[held] >= 3 && plan.Acts[held] < ActMoveJump) held++;
            return held <= 2 && mx != 0 ? new BotMacro(BotMacro.Kind.Hop, mx) : new BotMacro(BotMacro.Kind.JumpHeld, mx);
        }
        return mx == 0 ? new BotMacro(BotMacro.Kind.Idle) : new BotMacro(BotMacro.Kind.Walk, mx);
    }
}
