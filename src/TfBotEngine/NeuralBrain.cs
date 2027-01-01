using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>A flying or stuck arrow as the neural bot sees it.</summary>
internal struct NeuralArrow
{
    public Vector2 Pos, Speed;
    /// <summary>The shooting counter (BotSim.ArrowStep: straight flight while it runs).</summary>
    public float Counter;
    public bool Flying;
    /// <summary>Shot by the bot's archer.</summary>
    public bool Mine;
    /// <summary>It can kill the bot's archer (not its own fresh shot).</summary>
    public bool HurtsMe;
    /// <summary>Bit f: it can kill <see cref="NeuralScene.Foes"/>[f].</summary>
    public uint HurtsFoes;
}

/// <summary>What the neural bot decides from, engine-neutral: the mod fills it from the running
/// level (NeuralBot), Bot.Arena from its arena (the parity test checks both give the observation
/// Bot.Arena trained with).</summary>
internal sealed class NeuralScene
{
    public const int MaxFoes = 7;
    public BotWorld World = null!;
    /// <summary>The level's path graph (the navigation block, <see cref="NeuralNavigation"/>).</summary>
    public BotPaths? Paths;
    public SimArcher Me;
    /// <summary>Round time used, 0..1 (Bot.Arena: frames over the round's limit).</summary>
    public float RoundTime;
    /// <summary>The enemies alive, in seat order.</summary>
    public readonly SimArcher[] Foes = new SimArcher[MaxFoes];
    public int FoeCount;
    /// <summary>Every flying or stuck arrow, in the level's (arena's) order.</summary>
    public readonly List<NeuralArrow> Arrows = new();
    /// <summary>Ping: the buttons already sent that reach the archer from this frame on, oldest
    /// first, and the jump and dodge buttons it played last.</summary>
    public readonly List<SimInput> Pending = new();
    public bool PrevJump, PrevDodge;
    /// <summary>The observation's task one-hot index (0: a duel, all the mod plays) and the task's
    /// own block (Bot.Arena's drills).</summary>
    public int Task;
    public readonly float[] TaskBlock = new float[NeuralObservation.TaskSize];
    /// <summary>A pending blast (Bot.Arena's blast drill; the danger grid counts it).</summary>
    public bool Blast;
    public Vector2 BlastCentre;
    public float BlastRadius;
    public int BlastLeft;
    /// <summary>The level's dangers (null: none read) and the archer's seat: no input of the network, only NeuralGuard's.</summary>
    public BotHazards? Hazards;
    public int Seat = -1;
    /// <summary>The archer with its walls (slide, wall jump, ledge) for NeuralGuard: <see cref="Me"/> goes without them, as in training.
    /// Null: <see cref="Me"/>.</summary>
    public SimArcher? Body;

    public void Clear()
    {
        FoeCount = 0; Arrows.Clear(); Pending.Clear(); PrevJump = PrevDodge = false;
        Task = 0; Array.Clear(TaskBlock); Blast = false; Hazards = null; Seat = -1; Body = null;
    }

    public void AddFoe(in SimArcher foe) { if (FoeCount < MaxFoes) Foes[FoeCount++] = foe; }
}

/// <summary>The observation's navigation block (rl run5, docs/bot.md), the same code for
/// Bot.Arena's Observation.Write and the mod's NeuralObservation: BotPaths' first step from where
/// the archer stands (or lands, in the air) toward the goal BotInput's navigation picks without
/// loot (the nearest stuck or laying arrow when out of arrows, else the nearest enemy), <see cref="Size"/>
/// floats: present, the step's target cell dx/160 and dy/120 (wrapped, from the archer), its kind
/// one-hot (walk, fall, jump, drop), the path's steps/32, the goal is an arrow. BotPaths wraps both
/// ways (its cells, falls and jumps cross the borders, the floor's opening included). The answer is
/// cached until the archer's cell, the goal's cell or the graph change (a BFS of up to 800 cells).</summary>
internal sealed class NeuralNavigation
{
    public const int Size = 9;
    BotPaths? paths;
    Point from, to;
    BotPaths.Step? step;
    int length;
    /// <summary>BFS runs (cache misses), for the cost measure.</summary>
    public long Searches;

    public void Write(BotPaths? graph, in SimArcher me, Vector2? goal, bool goalIsArrow, Span<float> o)
    {
        o[..Size].Clear();
        if (graph == null || goal is not Vector2 g || graph.StandOrLand(me.Pos) is not Point start) return;
        var target = BotPaths.CellOf(g);
        if (!ReferenceEquals(graph, paths) || start != from || target != to)
        {
            paths = graph; from = start; to = target;
            step = graph.FirstStep(start, target, out length);
            Searches++;
        }
        o[8] = goalIsArrow ? 1f : 0f;
        if (step is not BotPaths.Step st) return;
        var at = BotPaths.Centre(st.To);
        o[0] = 1f;
        o[1] = BotWorld.Delta(at.X - me.Pos.X, BotWorld.Width) / 160f;
        o[2] = BotWorld.Delta(at.Y - me.Pos.Y, BotWorld.Height) / 120f;
        o[3 + (int)st.How] = 1f;
        o[7] = Math.Min(length, 64) / 32f;
    }
}

/// <summary>Optional observation blocks after the analysis features, in this order: Nav, Miasma,
/// DodgeCd, History (rl --features nav, miasma, dodgecd, history; docs/bot.md, "Observation
/// blocks"). A network's input size says which it reads (<see cref="NeuralObservation.BlocksOf"/>:
/// the blocks' sizes 9, 7, 12 and 50 give every combination its own size); networks without them
/// (run2-run4) read the same floats as before. Nav comes first: run5/run6's 343-input networks read
/// it at 334.</summary>
[Flags]
internal enum ObservationBlocks
{
    None = 0,
    /// <summary><see cref="NeuralObservation.MiasmaSize"/> floats: a miasma is in the level, it
    /// kills now, room left to its left and right edges / 160 (from the archer's body; 2 when none),
    /// each edge's closing speed (px a frame over the next 10 frames), frames until it covers the
    /// archer standing still / 60 (1: not within the world's miasma horizon).</summary>
    Miasma = 1,
    /// <summary><see cref="NeuralObservation.DodgeSize"/> floats: the archer's own dodge cooldown
    /// (frames left / 25; 1 while dodging, the cooldown starts after), dodging, can dodge now; then
    /// for the 3 nearest enemies (as the enemy block orders them) the same three.</summary>
    DodgeCd = 2,
    /// <summary><see cref="NeuralNavigation.Size"/> floats (<see cref="NeuralNavigation"/>): rl runs 5 and 6.</summary>
    Nav = 4,
    /// <summary><see cref="NeuralHistory.Size"/> floats (<see cref="NeuralHistory"/>): the buttons the
    /// seat played on its last frames and how long it has held or released them (rl --features history).</summary>
    History = 8,
    All = Miasma | DodgeCd | Nav | History,
}

/// <summary>The observation's history block (<see cref="ObservationBlocks.History"/>, rl --features
/// history): what the seat itself played on its last frames (its buttons, not its decisions: with
/// --repeat 1 the network otherwise sees only 2 frames back and cannot tell how long it has held
/// JUMP, which sets the jump's height), and the hold plan in progress (rl --actions hold). The seat
/// pushes the buttons it returns every frame it plays (<see cref="Push"/>, before the ping delays
/// them; not while its archer is dead) and resets at the round's start. Written before the frame's
/// own buttons are pushed. <see cref="Size"/> floats:
///   the last <see cref="Frames"/> frames, newest first (8 × 5): moveX, moveY, jump, shoot, dodge
///     (frames before the round's first: zeros);
///   jump, shoot, dodge (3 × 2): frames held now / 30, frames released now / 30 (capped at 1;
///     both 0 before the first frame);
///   frames the newest frame's moveX, then moveY, has been unchanged / 30 (1/30: it changed on the
///     newest frame; capped at 1; 0 before the first frame);
///   the hold plan (<see cref="Plan"/>; zeros without the hold head): frames left of the
///     intended hold after the newest frame / 8, the intended hold (1, 2, 4 or 8 frames) / 8; the
///     plan's buttons are the newest frame's (a change of moveX, moveY or jump starts a new plan).</summary>
internal sealed class NeuralHistory
{
    public const int Frames = 8, PerFrame = 5, Cap = 30, PlanScale = 8;
    public const int Size = Frames * PerFrame + 3 * 2 + 2 + 2;
    readonly SimInput[] ring = new SimInput[Frames];
    int head, count, jumpHeld, jumpFree, shootHeld, shootFree, dodgeHeld, dodgeFree, sameX, sameY, planLeft, planHold;
    SimInput planButtons;

    public NeuralHistory() => Reset();

    /// <summary>A new round: nothing played yet, no plan.</summary>
    public void Reset()
    {
        Array.Clear(ring);
        head = count = jumpHeld = jumpFree = shootHeld = shootFree = dodgeHeld = dodgeFree = sameX = sameY = planLeft = planHold = 0;
        planButtons = default;
    }

    /// <summary>The held buttons differ: moveX, moveY or jump (shoot and dodge are taps).</summary>
    public static bool Changed(in SimInput a, in SimInput b) => a.MoveX != b.MoveX || a.MoveY != b.MoveY || a.Jump != b.Jump;

    /// <summary>The buttons played on the newest frame (default before the round's first).</summary>
    public SimInput Newest => count > 0 ? ring[(head + Frames - 1) % Frames] : default;
    /// <summary>Frames pushed this round, capped at <see cref="Frames"/>.</summary>
    public int Count => count;

    static int Run(bool on, int run) => on ? Math.Min(run + 1, Cap) : 0;

    /// <summary>The seat played <paramref name="i"/> this frame.</summary>
    public void Push(in SimInput i)
    {
        var prev = Newest;
        bool any = count > 0;
        sameX = any && i.MoveX == prev.MoveX ? Math.Min(sameX + 1, Cap) : 1;
        sameY = any && i.MoveY == prev.MoveY ? Math.Min(sameY + 1, Cap) : 1;
        jumpHeld = Run(i.Jump, jumpHeld); jumpFree = Run(!i.Jump, jumpFree);
        shootHeld = Run(i.Shoot, shootHeld); shootFree = Run(!i.Shoot, shootFree);
        dodgeHeld = Run(i.DodgeCheck, dodgeHeld); dodgeFree = Run(!i.DodgeCheck, dodgeFree);
        ring[head] = i; head = (head + 1) % Frames;
        if (count < Frames) count++;
        if (planLeft > 0) planLeft--;
    }

    /// <summary>The hold head's decision on this frame (rl --actions hold), before <see cref="Push"/>:
    /// when no plan runs (its frames are over) or <paramref name="buttons"/> change the plan's held
    /// buttons (<see cref="Changed"/>: the network revised it), a new plan starts: these buttons for
    /// <paramref name="hold"/> frames, this one included. Otherwise the running plan goes on and
    /// <paramref name="hold"/> is ignored. Returns whether a new plan started (the hold head acted).</summary>
    public bool Plan(int hold, in SimInput buttons)
    {
        if (planLeft > 0 && !Changed(planButtons, buttons)) return false;
        planHold = planLeft = hold; planButtons = buttons;
        return true;
    }

    public void Write(Span<float> o)
    {
        o[..Size].Clear();
        int k = 0;
        for (int f = 0; f < count; f++)
        {
            var i = ring[(head + Frames - 1 - f) % Frames];
            int at = f * PerFrame;
            o[at] = i.MoveX; o[at + 1] = i.MoveY; o[at + 2] = i.Jump ? 1f : 0f; o[at + 3] = i.Shoot ? 1f : 0f; o[at + 4] = i.DodgeCheck ? 1f : 0f;
        }
        k = Frames * PerFrame;
        o[k++] = jumpHeld / (float)Cap; o[k++] = jumpFree / (float)Cap;
        o[k++] = shootHeld / (float)Cap; o[k++] = shootFree / (float)Cap;
        o[k++] = dodgeHeld / (float)Cap; o[k++] = dodgeFree / (float)Cap;
        o[k++] = sameX / (float)Cap; o[k++] = sameY / (float)Cap;
        o[k++] = planLeft / (float)PlanScale; o[k++] = planHold / (float)PlanScale;
        if (k != Size) throw new InvalidOperationException($"history wrote {k} of {Size}");
    }
}

/// <summary>The neural bot's observation, the same <see cref="Size"/> floats as Bot.Arena's
/// Observation.Write with the analysis features (Policy.cs documents the layout); the task
/// one-hot and block come from the scene (the mod: a duel).</summary>
internal sealed class NeuralObservation
{
    public const int Heads = 5, LastDecisions = 2, Foes = 3, FoeSize = 9, Flying = 6, FlyingSize = 6, Stuck = 3, StuckSize = 3;
    public const int GridW = 9, GridH = 7, Tasks = 5, TaskSize = 4;
    public const int PlainSize = 14 + LastDecisions * Heads + Foes * FoeSize + Flying * FlyingSize + Stuck * StuckSize + 2 * GridW * GridH + Tasks + TaskSize;
    public const int ArrowSize = 8, Grid = 5, MoveCount = 10;
    public const int AnalysisSize = Flying * ArrowSize + Grid * Grid + MoveCount * 3;
    public const int Size = PlainSize + AnalysisSize;
    public const int MiasmaSize = 7, DodgeSize = 3 + Foes * 3;
    const int H = BotSearch.H;
    readonly NeuralNavigation navigation = new();
    public long NavigationSearches => navigation.Searches;

    /// <summary>The blocks in their order in the observation.</summary>
    public static readonly ObservationBlocks[] BlockOrder = { ObservationBlocks.Nav, ObservationBlocks.Miasma, ObservationBlocks.DodgeCd, ObservationBlocks.History };

    /// <summary>The floats of one block.</summary>
    public static int BlockSize(ObservationBlocks block) => block switch
    {
        ObservationBlocks.Nav => NeuralNavigation.Size,
        ObservationBlocks.Miasma => MiasmaSize,
        ObservationBlocks.DodgeCd => DodgeSize,
        ObservationBlocks.History => NeuralHistory.Size,
        _ => throw new ArgumentException($"not one block: {block}"),
    };

    /// <summary>The input size of an analysis observation with <paramref name="blocks"/>.</summary>
    public static int SizeOf(ObservationBlocks blocks)
    {
        int n = Size;
        foreach (var b in BlockOrder) if ((blocks & b) != 0) n += BlockSize(b);
        return n;
    }
    /// <summary>The blocks an input size holds, null if none matches.</summary>
    public static ObservationBlocks? BlocksOf(int inputs)
    {
        // Every combination has its own size (9, 7, 12 and 50 floats; Tests.HistoryChecks checks it).
        for (int b = 0; b <= (int)ObservationBlocks.All; b++)
            if (SizeOf((ObservationBlocks)b) == inputs) return (ObservationBlocks)b;
        return null;
    }
    /// <summary>Where <paramref name="block"/> starts in an observation with <paramref name="blocks"/>.</summary>
    public static int OffsetOf(ObservationBlocks blocks, ObservationBlocks block)
    {
        int n = Size;
        foreach (var b in BlockOrder)
        {
            if (b == block) return n;
            if ((blocks & b) != 0) n += BlockSize(b);
        }
        throw new ArgumentException($"not one block: {block}");
    }

    /// <summary>The miasma block (<see cref="ObservationBlocks.Miasma"/>) of an archer at <paramref name="me"/>.</summary>
    public static void WriteMiasma(BotWorld w, in SimArcher me, Span<float> o)
    {
        o[..MiasmaSize].Clear();
        if (!w.HasMiasma) { o[2] = 2f; o[3] = 2f; o[6] = 1f; return; }
        float x = BotWorld.WrapX(me.Pos.X);
        o[0] = 1f;
        o[1] = w.MiasmaDeadly(0) ? 1f : 0f;
        o[2] = Math.Clamp((x - 4f - w.MiasmaLeft(0)) / 160f, -2f, 2f);
        o[3] = Math.Clamp((BotWorld.Width - w.MiasmaRight(0) - (x + 4f)) / 160f, -2f, 2f);
        o[4] = Math.Clamp((w.MiasmaLeft(10) - w.MiasmaLeft(0)) / 10f, -2f, 2f);
        o[5] = Math.Clamp((w.MiasmaRight(10) - w.MiasmaRight(0)) / 10f, -2f, 2f);
        int cover = -1;
        for (int t = 0; t < BotWorld.MiasmaHorizon && cover < 0; t++) if (w.InMiasma(x, t)) cover = t;
        o[6] = cover < 0 ? 1f : cover / 60f;
    }

    static void Dodge(in SimArcher a, Span<float> o)
    {
        o[0] = a.Dodging ? 1f : a.CooldownLeft > 0 ? Math.Min(1f, a.CooldownLeft / (float)BotSim.DodgeCooldownTime) : a.DodgeCooldown ? 1f : 0f;
        o[1] = a.Dodging ? 1f : 0f;
        o[2] = !a.Dodging && !a.DodgeCooldown ? 1f : 0f;
    }

    /// <summary>The dodge block (<see cref="ObservationBlocks.DodgeCd"/>): the archer, then
    /// <paramref name="foes"/> (nearest first, up to 3).</summary>
    public static void WriteDodge(in SimArcher me, ReadOnlySpan<SimArcher> foes, Span<float> o)
    {
        o[..DodgeSize].Clear();
        Dodge(me, o);
        for (int f = 0; f < Foes && f < foes.Length; f++) Dodge(foes[f], o.Slice(3 + 3 * f, 3));
    }

    // Nor do its shots go straight at an enemy near by: they did not when the network learnt (BotWorld.AsLearnt).
    readonly BotSearch search = new() { Homing = false };
    readonly BotMacro[] moves = new BotMacro[MoveCount];
    readonly bool[] killsSome = new bool[MoveCount], killsAll = new bool[MoveCount];
    readonly int[] worstDeath = new int[MoveCount];
    readonly Vector2[] path = new Vector2[H];
    readonly List<Vector2> pathBuffer = new(H);
    readonly int[] foeOrder = new int[NeuralScene.MaxFoes];
    readonly int[] fly = new int[Flying], stuck = new int[Stuck];
    readonly float[] flyD = new float[Flying], stuckD = new float[Stuck];

    static float Dx(float d) => BotWorld.Delta(d, BotWorld.Width) / 160f;
    static float Dy(float d) => BotWorld.Delta(d, BotWorld.Height) / 120f;
    static float B(bool v) => v ? 1f : 0f;

    /// <summary>Writes the observation of <paramref name="s"/> into <paramref name="o"/>, with the
    /// blocks its length says (<see cref="BlocksOf"/>); <paramref name="last"/> holds the last two
    /// decisions (2 × <see cref="Heads"/> head indices, the newest first), <paramref name="history"/>
    /// the seat's played buttons (needed with the history block).</summary>
    public void Write(NeuralScene s, ReadOnlySpan<int> last, Span<float> o, NeuralHistory? history = null)
    {
        var blocks = BlocksOf(o.Length) ?? throw new ArgumentException($"an observation of {o.Length} floats");
        o.Clear();
        var me = s.Me;
        int k = 0;
        o[k++] = me.Pos.X / BotWorld.Width; o[k++] = me.Pos.Y / BotWorld.Height;
        o[k++] = me.Speed.X / 4f; o[k++] = me.Speed.Y / 4f;
        o[k++] = B(me.OnGround); o[k++] = B(me.Dodging); o[k++] = Math.Min(me.Arrows, 10) / 5f;
        o[k++] = me.CooldownLeft > 0 ? me.CooldownLeft / (float)BotSim.DodgeCooldownTime : B(me.DodgeCooldown);
        o[k++] = B(me.Aiming); o[k++] = me.Facing; o[k++] = B(me.Ducking);
        o[k++] = me.Grace / (float)BotSim.DodgeGrace; o[k++] = B(me.CanVarJump);
        o[k++] = s.RoundTime;

        for (int d = 0; d < LastDecisions; d++)
        {
            var a = last.Slice(d * Heads, Heads);
            o[k++] = a[0] - 1; o[k++] = a[1] - 1; o[k++] = a[2]; o[k++] = a[3]; o[k++] = a[4];
        }

        // Enemies, nearest first (ties: seat order).
        int n = 0;
        Span<float> foeD = stackalloc float[NeuralScene.MaxFoes];
        for (int j = 0; j < s.FoeCount; j++)
        {
            float d = ArrowPath.Distance(me.Pos, s.Foes[j].Pos);
            int at = n;
            while (at > 0 && d < foeD[at - 1]) { foeOrder[at] = foeOrder[at - 1]; foeD[at] = foeD[at - 1]; at--; }
            foeOrder[at] = j; foeD[at] = d; n++;
        }
        for (int f = 0; f < Foes; f++, k += FoeSize)
        {
            if (f >= n) continue;
            var e = s.Foes[foeOrder[f]];
            o[k] = 1f; o[k + 1] = Dx(e.Pos.X - me.Pos.X); o[k + 2] = Dy(e.Pos.Y - me.Pos.Y);
            o[k + 3] = e.Speed.X / 4f; o[k + 4] = e.Speed.Y / 4f; o[k + 5] = Math.Min(e.Arrows, 10) / 5f;
            o[k + 6] = B(e.Dodging); o[k + 7] = B(e.OnGround); o[k + 8] = B(e.Aiming);
        }

        // Arrows: the nearest flying and stuck ones (ties: level order).
        int nf = 0, ns = 0;
        var arrows = s.Arrows;
        for (int i = 0; i < arrows.Count; i++)
        {
            float d = ArrowPath.Distance(me.Pos, arrows[i].Pos);
            if (arrows[i].Flying) Insert(fly, flyD, ref nf, i, d);
            else Insert(stuck, stuckD, ref ns, i, d);
        }
        for (int f = 0; f < Flying; f++, k += FlyingSize)
        {
            if (f >= nf) continue;
            var a = arrows[fly[f]];
            o[k] = 1f; o[k + 1] = Dx(a.Pos.X - me.Pos.X); o[k + 2] = Dy(a.Pos.Y - me.Pos.Y);
            o[k + 3] = a.Speed.X / 5f; o[k + 4] = a.Speed.Y / 5f; o[k + 5] = B(a.Mine);
        }
        for (int f = 0; f < Stuck; f++, k += StuckSize)
        {
            if (f >= ns) continue;
            var a = arrows[stuck[f]];
            o[k] = 1f; o[k + 1] = Dx(a.Pos.X - me.Pos.X); o[k + 2] = Dy(a.Pos.Y - me.Pos.Y);
        }

        var w = s.World;
        int cx = (int)Math.Floor(me.Pos.X / BotWorld.Cell), cy = (int)Math.Floor(me.Pos.Y / BotWorld.Cell);
        for (int y = 0; y < GridH; y++)
            for (int x = 0; x < GridW; x++)
            {
                int tx = cx + x - GridW / 2, ty = cy + y - GridH / 2;
                o[k] = B(w.SolidTile(tx, ty)); o[k + GridW * GridH] = B(w.ThruTile(tx, ty));
                k++;
            }
        k += GridW * GridH;
        o[k + s.Task] = 1f;
        k += Tasks;
        for (int q = 0; q < TaskSize; q++) o[k + q] = s.TaskBlock[q];
        k += TaskSize;
        if (k != PlainSize) throw new InvalidOperationException($"observation wrote {k} of {PlainSize}");
        s.World.AsLearnt = true;
        try { WriteAnalysis(s, n, nf, o.Slice(PlainSize, AnalysisSize)); } finally { s.World.AsLearnt = false; }
        if ((blocks & ObservationBlocks.Nav) != 0)
        {
            bool toArrow = me.Arrows == 0 && ns > 0;
            Vector2? goal = toArrow ? arrows[stuck[0]].Pos : n > 0 ? s.Foes[foeOrder[0]].Pos : null;
            navigation.Write(s.Paths, me, goal, toArrow, o.Slice(OffsetOf(blocks, ObservationBlocks.Nav), NeuralNavigation.Size));
        }
        if ((blocks & ObservationBlocks.Miasma) != 0) WriteMiasma(s.World, me, o.Slice(OffsetOf(blocks, ObservationBlocks.Miasma), MiasmaSize));
        if ((blocks & ObservationBlocks.DodgeCd) != 0)
        {
            Span<SimArcher> near = stackalloc SimArcher[Foes];
            int m = Math.Min(n, Foes);
            for (int f = 0; f < m; f++) near[f] = s.Foes[foeOrder[f]];
            WriteDodge(me, near[..m], o.Slice(OffsetOf(blocks, ObservationBlocks.DodgeCd), DodgeSize));
        }
        if ((blocks & ObservationBlocks.History) != 0)
            (history ?? throw new ArgumentException("NeuralObservation.Write: the history block needs the seat's NeuralHistory"))
                .Write(o.Slice(OffsetOf(blocks, ObservationBlocks.History), NeuralHistory.Size));
    }

    static void Insert(int[] idx, float[] dist, ref int n, int i, float d)
    {
        int cap = idx.Length;
        if (n == cap && d >= dist[cap - 1]) return;
        int at = Math.Min(n, cap - 1);
        while (at > 0 && d < dist[at - 1]) { idx[at] = idx[at - 1]; dist[at] = dist[at - 1]; at--; }
        idx[at] = i; dist[at] = d;
        if (n < cap) n++;
    }

    /// <summary>Bot.Arena's Analysis block: the flying arrows' predicted paths, the danger grid,
    /// the kill chances (BotSearch.KillChances from where the sent buttons take the archer).</summary>
    void WriteAnalysis(NeuralScene s, int foes, int nf, Span<float> o)
    {
        var me = s.Me;
        var w = s.World;
        w.T = 0;
        var arrows = s.Arrows;
        Span<float> danger = stackalloc float[Grid * Grid];
        danger.Clear();
        int k = 0;
        for (int f = 0; f < Flying; f++, k += ArrowSize)
        {
            if (f >= nf) continue;
            var a = arrows[fly[f]];
            Vector2 p = a.Pos, sp = a.Speed; float c = a.Counter;
            int len = 0;
            while (len < H && BotSim.ArrowStep(w, ref p, ref sp, ref c)) path[len++] = p;
            for (int q = 0; q < 3; q++)
            {
                int t = q == 0 ? 5 : q == 1 ? 10 : 20;
                var at = len == 0 ? a.Pos : path[Math.Min(t, len) - 1];
                o[k + 2 * q] = BotWorld.Delta(at.X - me.Pos.X, BotWorld.Width) / 160f;
                o[k + 2 * q + 1] = BotWorld.Delta(at.Y - me.Pos.Y, BotWorld.Height) / 120f;
            }
            bool hurts = a.HurtsMe;
            float closest = ArrowPath.Distance(me.Pos, a.Pos);
            int hit = -1;
            for (int t = 0; t < len; t++)
            {
                closest = Math.Min(closest, ArrowPath.Distance(me.Pos, path[t]));
                if (hurts && hit < 0 && BotSim.ArrowHits(me.Pos, path[t], me.Ducking)) hit = t;
                if (!hurts) continue;
                for (int gy = 0; gy < Grid; gy++)
                    for (int gx = 0; gx < Grid; gx++)
                    {
                        int g = gy * Grid + gx;
                        float d = 1f - t / (float)H;
                        if (danger[g] >= d) continue;
                        var cell = new Vector2(BotWorld.WrapX(me.Pos.X + (gx - Grid / 2) * 10f), BotWorld.WrapY(me.Pos.Y + (gy - Grid / 2) * 10f));
                        if (BotSim.ArrowHits(cell, path[t])) danger[g] = d;
                    }
            }
            o[k + 6] = hit < 0 ? 0f : 1f - hit / (float)H;
            o[k + 7] = Math.Min(closest, 320f) / 160f;
        }
        if (s.Blast)
            for (int gy = 0; gy < Grid; gy++)
                for (int gx = 0; gx < Grid; gx++)
                {
                    var cell = new Vector2(BotWorld.WrapX(me.Pos.X + (gx - Grid / 2) * 10f), BotWorld.WrapY(me.Pos.Y + (gy - Grid / 2) * 10f));
                    if (ArrowPath.Distance(cell, s.BlastCentre) < s.BlastRadius) danger[gy * Grid + gx] = Math.Max(danger[gy * Grid + gx], 1f - Math.Min(s.BlastLeft, H) / (float)H);
                }
        for (int g = 0; g < Grid * Grid; g++) o[k++] = danger[g];

        var from = LoadSearch(s, foes, out bool pj, out bool pd);
        int sx, sy = 0;
        if (foes > 0)
        {
            // The nearest enemy sets the shots' aim.
            var foe = s.Foes[foeOrder[0]].Pos;
            var dir = BotSim.EightWay(new Vector2(BotWorld.Delta(foe.X - from.Pos.X, BotWorld.Width), BotWorld.Delta(foe.Y - from.Pos.Y, BotWorld.Height)));
            sx = Math.Sign((int)Math.Round(dir.X)); sy = Math.Sign((int)Math.Round(dir.Y));
            if (sx == 0 && sy == 0) sx = me.Facing;
        }
        else sx = me.Facing;
        moves[0] = new(BotMacro.Kind.Idle); moves[1] = new(BotMacro.Kind.Walk, -1); moves[2] = new(BotMacro.Kind.Walk, 1);
        moves[3] = new(BotMacro.Kind.JumpHeld, 0); moves[4] = new(BotMacro.Kind.JumpHeld, -1); moves[5] = new(BotMacro.Kind.JumpHeld, 1);
        moves[6] = new(BotMacro.Kind.Dodge, -1, 0); moves[7] = new(BotMacro.Kind.Dodge, 1, 0);
        moves[8] = new(BotMacro.Kind.Shoot, sx, sy); moves[9] = new(BotMacro.Kind.Shoot, sx != 0 ? sx : me.Facing, 0);
        search.KillChances(moves, pj, pd, killsSome, killsAll, worstDeath);
        w.T = 0;
        for (int m = 0; m < MoveCount; m++, k += 3)
        {
            o[k] = killsSome[m] ? 1f : 0f; o[k + 1] = killsAll[m] ? 1f : 0f;
            o[k + 2] = worstDeath[m] >= H ? 0f : 1f - worstDeath[m] / (float)H;
        }
        if (k != AnalysisSize) throw new InvalidOperationException($"analysis wrote {k} of {AnalysisSize}");
    }

    /// <summary>An archer as the network's inputs knew them (BotWorld.AsLearnt).</summary>
    static SimArcher Learnt(SimArcher a) { a.Boots = a.Wings = false; a.Flap = 0f; a.Held = a.CageLeft = 0; return a; }

    /// <summary>The search's state as Bot.Arena's Arena.LoadSearch sets it: the archer where the
    /// pending buttons take it, the enemies nearest first (<see cref="foeOrder"/>, from Write),
    /// the flying arrows' paths, the pickups. Returns the archer's predicted state.</summary>
    SimArcher LoadSearch(NeuralScene s, int foes, out bool pj, out bool pd)
    {
        var w = s.World;
        var me = Learnt(s.Me); pj = s.PrevJump; pd = s.PrevDodge;
        w.T = 0;
        foreach (var pending in s.Pending)
        {
            var input = pending;
            input.JumpPressed = input.Jump && !pj; input.DodgePressed = input.DodgeCheck && !pd;
            pj = input.Jump; pd = input.DodgeCheck;
            BotSim.Step(w, ref me, input, out _);
        }
        search.Begin(w, me);
        int searched = Math.Min(foes, BotSearch.MaxFoes);
        for (int f = 0; f < searched; f++) search.AddFoe(Learnt(s.Foes[foeOrder[f]]));
        foreach (var a in s.Arrows)
        {
            if (!a.Flying) { search.AddPickup(a.Pos, false); continue; }
            pathBuffer.Clear();
            Vector2 p = a.Pos, sp = a.Speed; float c = a.Counter;
            for (int t = 0; t < H && BotSim.ArrowStep(w, ref p, ref sp, ref c); t++) pathBuffer.Add(p);
            uint hurts = a.HurtsMe ? 1u : 0u;
            for (int f = 0; f < searched; f++)
                if ((a.HurtsFoes & (1u << foeOrder[f])) != 0) hurts |= 2u << f;
            search.AddArrow(pathBuffer, hurts);
        }
        return me;
    }
}

/// <summary>The action mask of a network trained with <c>rl --mask</c> (NeuralNet.Masked): buttons
/// the archer cannot use are never chosen, by the same rule in Bot.Arena's NetSeat (sampling,
/// log-probability, PPO update) and in <see cref="NeuralBrain"/> (argmax). Read from the archer
/// as the pending buttons (the ping, <see cref="NeuralScene.Pending"/>) will leave it, i.e. the state
/// this decision's buttons reach (BotSim, as the analysis block's LoadSearch predicts it). JUMP
/// (head 2 = 1) is masked unless the archer stands, has jump grace (ledge or dodge grace) or can
/// still slow its rise with a held jump (CanVarJump, speed ≤ 1); SHOOT (head 3 = 1) with no arrow;
/// DODGE (head 4 = 1) during the cooldown after a dodge (not during the dodge: DODGE then cancels or
/// stalls it). Bit h - 2 set: value 1 of head h is masked; value 0 (no press) is always legal.</summary>
internal static class NeuralMask
{
    public const int Jump = 1, Shoot = 2, Dodge = 4;

    /// <summary>The mask of a decision from <paramref name="s"/>.</summary>
    public static int Of(NeuralScene s)
    {
        var w = s.World;
        var me = s.Me; bool pj = s.PrevJump, pd = s.PrevDodge;
        w.T = 0;
        foreach (var pending in s.Pending)
        {
            var input = pending;
            input.JumpPressed = input.Jump && !pj; input.DodgePressed = input.DodgeCheck && !pd;
            pj = input.Jump; pd = input.DodgeCheck;
            BotSim.Step(w, ref me, input, out _);
        }
        w.T = 0;
        return Of(me);
    }

    /// <summary>The mask of an archer in state <paramref name="me"/>.</summary>
    public static int Of(in SimArcher me)
    {
        int mask = 0;
        if (!(me.OnGround || me.Grace > 0 || (me.CanVarJump && me.Speed.Y <= 1f))) mask |= Jump;
        if (me.Arrows <= 0) mask |= Shoot;
        if (!me.Dodging && me.DodgeCooldown) mask |= Dodge;
        return mask;
    }

    /// <summary>Value <paramref name="value"/> of head <paramref name="head"/> is masked.</summary>
    public static bool Masked(int mask, int head, int value) => mask != 0 && value == 1 && head >= 2 && head <= 4 && (mask & (1 << (head - 2))) != 0;
}

/// <summary>The neural bot's brain (docs/bot.md, "Neural bot in the mod"): Bot.Arena's trained policy
/// network, inference only. One decision every <see cref="Repeat"/> frames from the
/// <see cref="NeuralObservation"/>, the most likely value of each head (argmax: no random, every
/// run of the same state presses the same buttons); the buttons are held between decisions as
/// Bot.Arena's Actions.Input holds them (SHOOT and DODGE on the decision's first frame only).</summary>
internal sealed class NeuralBrain
{
    public const int Heads = NeuralObservation.Heads;
    static readonly int[] HeadSizes = { 3, 3, 2, 2, 2 };
    const int Logits = 12;
    /// <summary>The hold head (rl --actions hold): 4 more logits after the buttons', the frames the
    /// network means to keep its buttons (<see cref="NeuralHistory.Plan"/>; argmax here as for every head).
    /// It only shapes the plan the history block shows: the network still decides every
    /// <see cref="Repeat"/> frames.</summary>
    public static readonly int[] HoldFrames = { 1, 2, 4, 8 };
    public const int HoldLogits = Logits + 4;

    readonly NeuralNet net;
    readonly float[][] act;
    readonly NeuralObservation observation = new();
    readonly int[] choice = new int[Heads];
    readonly bool hold;
    /// <summary>The last decision's hold head index (-1: none, or it did not start a plan).</summary>
    public int LastHold { get; private set; } = -1;
    /// <summary>The last decision's action mask (<see cref="NeuralMask"/>; 0 for an unmasked network).</summary>
    public int LastMask { get; private set; }
    /// <summary>The last two decisions (head indices, the newest first), as the observation reads them.</summary>
    public readonly int[] Last = new int[NeuralObservation.LastDecisions * Heads];
    /// <summary>The buttons played (<see cref="Played"/>), as the history block reads them.</summary>
    public readonly NeuralHistory History = new();

    /// <summary>Decisions changed because they ran into a danger of the level (<see cref="NeuralGuard"/>).</summary>
    public int Guarded { get; private set; }
    public string? Trace;
    public int Repeat => net.Repeat;
    /// <summary>The last decision's logits and observation.</summary>
    public ReadOnlySpan<float> LastLogits => act[^1];
    public ReadOnlySpan<float> LastObservation => act[0];
    /// <summary>Path searches of the navigation block (its cache's misses).</summary>
    public long NavigationSearches => observation.NavigationSearches;

    public NeuralBrain(NeuralNet net)
    {
        if (NeuralObservation.BlocksOf(net.Inputs) == null || (net.Outputs != Logits && net.Outputs != HoldLogits))
            throw new ArgumentException($"a network of {net.Inputs} inputs and {net.Outputs} outputs ({NeuralObservation.Size}, or more with the observation blocks, and {Logits}, or {HoldLogits} with the hold head, expected)");
        this.net = net; act = net.NewActivations(); hold = net.Outputs == HoldLogits;
        Reset();
    }

    /// <summary>A new round: no decision yet (move 0, 0, no buttons).</summary>
    public void Reset()
    {
        for (int d = 0; d < NeuralObservation.LastDecisions; d++)
        {
            Last[d * Heads] = 1; Last[d * Heads + 1] = 1;
            for (int k = 2; k < Heads; k++) Last[d * Heads + k] = 0;
        }
        Array.Clear(choice); choice[0] = 1; choice[1] = 1;
        History.Reset(); LastHold = -1;
    }

    /// <summary>The buttons the bot played this frame (<see cref="Decide"/>'s or <see cref="Held"/>'s,
    /// once a frame, before the ping delays them): the history block's input.</summary>
    public void Played(in SimInput input) => History.Push(input);

    /// <summary>A decision from <paramref name="scene"/>; returns its first frame's buttons.</summary>
    public SimInput Decide(NeuralScene scene)
    {
        observation.Write(scene, Last, act[0], History);
        var logits = net.Forward(act);
        // A masked network (rl --mask) never picks a button its archer cannot use (NeuralMask).
        int mask = net.Masked ? NeuralMask.Of(scene) : 0;
        LastMask = mask;
        for (int h = 0, o = 0; h < Heads; o += HeadSizes[h], h++)
        {
            int pick = 0;
            for (int j = 1; j < HeadSizes[h]; j++) if (!NeuralMask.Masked(mask, h, j) && logits[o + j] > logits[o + pick]) pick = j;
            choice[h] = pick;
        }
        Span<int> was = stackalloc int[Heads]; choice.AsSpan().CopyTo(was);
        bool did = NeuralGuard.Apply(scene, choice, logits, mask, Repeat); if (did) Guarded++;
        if (Trace != null)
        {
            int own = NeuralGuard.OwnLives, best = NeuralGuard.BestLives, used = own >= BotBoxes.Horizon && !did ? 0 : NeuralGuard.Steps, cap = NeuralGuard.MaxSteps;
            int free = best;
            if (best < BotBoxes.Horizon) { NeuralGuard.MaxSteps = 1000000; NeuralGuard.Apply(scene, was, logits, mask, Repeat); free = NeuralGuard.BestLives; NeuralGuard.MaxSteps = cap; }
            Trace = $"own {own} best {best} free {free} steps {used} changed {(did ? 1 : 0)}";
        }
        Array.Copy(Last, 0, Last, Heads, Last.Length - Heads);
        Array.Copy(choice, Last, Heads);
        var input = Input(choice, 0);
        LastHold = -1;
        if (hold)
        {
            int pick = 0;
            for (int j = 1; j < HoldFrames.Length; j++) if (logits[Logits + j] > logits[Logits + pick]) pick = j;
            if (History.Plan(HoldFrames[pick], input)) LastHold = pick;
        }
        return input;
    }

    /// <summary>The last decision's buttons at its frame <paramref name="t"/> (0-based).</summary>
    public SimInput Held(int t) => Input(choice, t);

    /// <summary>Bot.Arena's Actions.Input: move and aim from the two move heads, JUMP held through
    /// the decision, SHOOT (released on the next frame: the arrow leaves then) and DODGE on its
    /// first frame only.</summary>
    public static SimInput Input(ReadOnlySpan<int> a, int t)
    {
        var i = new SimInput { MoveX = a[0] - 1, MoveY = a[1] - 1, Jump = a[2] == 1 };
        i.Aim = new Vector2(i.MoveX, i.MoveY);
        if (t == 0) { i.Shoot = a[3] == 1; i.DodgeCheck = a[4] == 1; }
        return i;
    }
}
