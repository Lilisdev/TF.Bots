using System;
using System.Runtime.Intrinsics;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>An arrow as the value features see it: where it is, its last frame's motion, and
/// which of the two archers it can hurt.</summary>
internal struct ValueArrow
{
    public Vector2 Pos, Vel;
    public bool HurtsMe, HurtsFoe;
    /// <summary>Layout 2: its kind (Normal for a plain arrow) and frames to its blast (-1: none).</summary>
    public ArrowKind Kind;
    public int Fuse;
}

/// <summary>A lit bomb or a bramble patch as layout 2's pair block sees it: where, and frames until
/// it goes off (a bomb) or becomes deadly (a patch; 0: deadly now).</summary>
internal struct ValueHazard
{
    public Vector2 Pos;
    public int Frames;
}

/// <summary>The input layout of a value network, told by its input count: layout 1 (130 inputs,
/// the network shipped 11/12) or layout 2 (<see cref="ValueFeatures.Size2"/>: layout 1's blocks
/// with the special arrows, lit bombs and brambles added, NNUE2-STATUS.md).</summary>
internal sealed class ValueLayout
{
    public readonly bool V2;
    public readonly int ArcherSize, PairSize, Size;
    ValueLayout(bool v2)
    {
        V2 = v2;
        ArcherSize = v2 ? ValueFeatures.ArcherSize2 : ValueFeatures.ArcherSize;
        PairSize = v2 ? ValueFeatures.PairSize2 : ValueFeatures.PairSize;
        Size = 2 * ArcherSize + PairSize;
    }
    public static readonly ValueLayout V1Layout = new(false), V2Layout = new(true);
    public static ValueLayout? Of(int inputs) => inputs == V1Layout.Size ? V1Layout : inputs == V2Layout.Size ? V2Layout : null;
}

/// <summary>The learned leaf evaluation's inputs (docs/bot.md, "NNUE leaf evaluation"): the
/// same layout in Bot.Arena's training positions (the arena's state now) and at the end of a
/// searched line (BotSearch: the two runs' end states). Three blocks, so the first layer splits
/// as chess NNUE's accumulator does: [my archer] (<see cref="ArcherSize"/>), [the enemy]
/// (<see cref="ArcherSize"/>), [the pair] (<see cref="PairSize"/>). The search computes the
/// first layer of my block once per candidate, of the enemy's once per reply, and only the
/// small pair block per pair.
/// Archer block: x/320, y/240, speed x/3, speed y/4, on ground, dodging, ducking, aiming, dodge
/// cooldown, cooldown left/25, facing, arrows 0 / 1 / 2 / 3+ (one-hot), min(arrows, 6)/6, miasma
/// deadly now, its room now and 30 frames later (/160, clamped to [-0.25, 1]; 1 without one),
/// nearest pickup (present, dx/160, dy/120, distance/200), the 5 × 5 tiles around the archer's
/// cell (solid 1, jump-through 0.5).
/// Pair block: enemy dx/160, dy/120 (wrapped), distance/200, on a straight / vertical / diagonal
/// line, that line clear of solids, clear and the enemy armed, clear and the archer armed, the
/// height over a close enemy (|dx| &lt; 10: dy/20 clamped); the <see cref="PairArrows"/>
/// flying arrows nearest the archer: present, dx/160, dy/120, speed/5 (x, y), hurts the archer,
/// hurts the enemy, distance to the enemy/200.
/// Layout 2 (<see cref="ValueLayout"/>) adds, at the end of each archer block, the kind of its
/// next shot (one-hot: bomb, super bomb, laser, bramble, drill, bolt, other special; all 0 for a
/// normal arrow or none); to the pair block (they depend on both runs' shots), after its first
/// 10, the lit bomb nearest each archer (present, dx/160, dy/120, frames to its blast/50; the
/// archer's, then the enemy's) and the bramble patch nearest each (present, dx/160, dy/120,
/// frames until deadly/30), and to each flying arrow its kind (bomb or super bomb, laser,
/// bramble, drill, other special) and frames to its blast/50.</summary>
internal static class ValueFeatures
{
    public const int Grid = 5, ArcherSize = 23 + Grid * Grid, PairArrows = 3, PairArrowSize = 8, PairSize = 10 + PairArrows * PairArrowSize;
    public const int Size = 2 * ArcherSize + PairSize;
    public const int NextKinds = 7, ArcherSize2 = ArcherSize + NextKinds, PairHazards = 16, ArrowExtra = 6,
        PairArrowSize2 = PairArrowSize + ArrowExtra, PairSize2 = 10 + PairHazards + PairArrows * PairArrowSize2, Size2 = 2 * ArcherSize2 + PairSize2;
    /// <summary>The miasma's room is also read this many frames later.</summary>
    const int MiasmaLook = 30;

    /// <summary>One archer's block: <paramref name="t"/> is the frame of BotWorld's miasma
    /// timeline it stands at (0: now; the search's leaf: BotSearch.H - 1).</summary>
    public static void Archer(Span<float> o, BotWorld w, in SimArcher a, int t, bool hasPickup, Vector2 pickup) =>
        Archer(o, w, a, t, hasPickup, pickup, false, ArrowKind.Normal);

    /// <summary>Layout 1's archer block, and with <paramref name="v2"/> layout 2's: the one-hot of
    /// <paramref name="next"/>, the kind of its next shot (none without arrows).</summary>
    public static void Archer(Span<float> o, BotWorld w, in SimArcher a, int t, bool hasPickup, Vector2 pickup, bool v2, ArrowKind next)
    {
        if (v2)
        {
            for (int i = 0; i < NextKinds; i++) o[ArcherSize + i] = 0f;
            int slot = a.Arrows > 0 ? NextKindSlot(next) : -1;
            if (slot >= 0) o[ArcherSize + slot] = 1f;
        }
        float x = BotWorld.WrapX(a.Pos.X), y = BotWorld.WrapY(a.Pos.Y);
        o[0] = x / BotWorld.Width; o[1] = y / BotWorld.Height;
        o[2] = a.Speed.X / 3f; o[3] = a.Speed.Y / 4f;
        o[4] = a.OnGround ? 1f : 0f; o[5] = a.Dodging ? 1f : 0f; o[6] = a.Ducking ? 1f : 0f; o[7] = a.Aiming ? 1f : 0f;
        o[8] = a.DodgeCooldown ? 1f : 0f; o[9] = a.CooldownLeft / (float)BotSim.DodgeCooldownTime; o[10] = a.Facing;
        int n = a.Arrows;
        o[11] = n == 0 ? 1f : 0f; o[12] = n == 1 ? 1f : 0f; o[13] = n == 2 ? 1f : 0f; o[14] = n >= 3 ? 1f : 0f; o[15] = Math.Min(n, 6) / 6f;
        o[16] = w.MiasmaDeadly(t) ? 1f : 0f;
        o[17] = Room(w, x, t); o[18] = Room(w, x, t + MiasmaLook);
        if (hasPickup)
        {
            float dx = BotWorld.Delta(pickup.X - x, BotWorld.Width), dy = BotWorld.Delta(pickup.Y - y, BotWorld.Height);
            o[19] = 1f; o[20] = dx / 160f; o[21] = dy / 120f; o[22] = (float)Math.Sqrt(dx * dx + dy * dy) / 200f;
        }
        else { o[19] = 0f; o[20] = 0f; o[21] = 0f; o[22] = 0f; }
        int cx = (int)Math.Floor(x / BotWorld.Cell), cy = (int)Math.Floor(y / BotWorld.Cell);
        w.Tiles(cx - Grid / 2, cy - Grid / 2, Grid, o.Slice(23, Grid * Grid));
    }

    /// <summary>The next shot's one-hot slot: bomb 0, super bomb 1, laser 2, bramble 3, drill 4, bolt 5, any other special 6; -1 for a normal arrow.</summary>
    static int NextKindSlot(ArrowKind k) => k switch
    {
        ArrowKind.Normal => -1, ArrowKind.Bomb => 0, ArrowKind.SuperBomb => 1, ArrowKind.Laser => 2, ArrowKind.Bramble => 3,
        ArrowKind.Drill => 4, ArrowKind.Bolt => 5, _ => 6,
    };

    /// <summary>A flying arrow's kind slot in layout 2: bomb or super bomb 0, laser 1, bramble 2, drill 3, any other special 4; -1 normal.</summary>
    static int ArrowKindSlot(ArrowKind k) => k switch
    {
        ArrowKind.Normal => -1, ArrowKind.Bomb or ArrowKind.SuperBomb => 0, ArrowKind.Laser => 1, ArrowKind.Bramble => 2, ArrowKind.Drill => 3, _ => 4,
    };

    static float Room(BotWorld w, float x, int t) =>
        w.MiasmaDeadly(t) ? Math.Clamp(w.MiasmaMargin(x, t) / 160f, -0.25f, 1f) : 1f;

    /// <summary>The pair block of <paramref name="me"/> and <paramref name="foe"/> with the flying
    /// <paramref name="arrows"/> (any order; the nearest to me are kept).</summary>
    public static void Pair(Span<float> o, BotWorld w, in SimArcher me, in SimArcher foe, ReadOnlySpan<ValueArrow> arrows) =>
        Pair(o, w, me, foe, arrows, default, default, false);

    /// <summary>Layout 1's pair block, or with <paramref name="v2"/> layout 2's: the lit
    /// <paramref name="bombs"/> and bramble <paramref name="brambles"/> nearest each archer, and
    /// the arrows' kinds and fuses.</summary>
    public static void Pair(Span<float> o, BotWorld w, in SimArcher me, in SimArcher foe, ReadOnlySpan<ValueArrow> arrows, ReadOnlySpan<ValueHazard> bombs, ReadOnlySpan<ValueHazard> brambles, bool v2)
    {
        Vector2 p = me.Pos, q = foe.Pos;
        float dx = BotWorld.Delta(q.X - p.X, BotWorld.Width), dy = BotWorld.Delta(q.Y - p.Y, BotWorld.Height);
        float adx = Math.Abs(dx), ady = Math.Abs(dy);
        bool straight = ady < 7f, vertical = adx < 7f, diagonal = Math.Abs(adx - ady) < 7f;
        bool clear = (straight || vertical || diagonal) && Clear(w, p, dx, dy);
        o[0] = dx / 160f; o[1] = dy / 120f; o[2] = (float)Math.Sqrt(dx * dx + dy * dy) / 200f;
        o[3] = straight ? 1f : 0f; o[4] = vertical ? 1f : 0f; o[5] = diagonal ? 1f : 0f; o[6] = clear ? 1f : 0f;
        o[7] = clear && foe.Arrows > 0 ? 1f : 0f; o[8] = clear && me.Arrows > 0 ? 1f : 0f;
        o[9] = adx < 10f ? Math.Clamp(dy, -20f, 20f) / 20f : 0f;
        // The nearest arrows to me, nearest first (selection over a handful).
        Span<int> pick = stackalloc int[PairArrows];
        Span<float> best = stackalloc float[PairArrows];
        int count = 0;
        for (int i = 0; i < arrows.Length; i++)
        {
            float d = ArrowPath.Distance(p, arrows[i].Pos);
            int at = count < PairArrows ? count : PairArrows;
            while (at > 0 && d < best[at - 1]) at--;
            if (at >= PairArrows) continue;
            for (int j = Math.Min(count, PairArrows - 1); j > at; j--) { best[j] = best[j - 1]; pick[j] = pick[j - 1]; }
            best[at] = d; pick[at] = i;
            if (count < PairArrows) count++;
        }
        int arrowsAt = 10, stride = PairArrowSize;
        if (v2)
        {
            Nearest(o.Slice(10), p, bombs, 50f); Nearest(o.Slice(14), q, bombs, 50f);
            Nearest(o.Slice(18), p, brambles, 30f); Nearest(o.Slice(22), q, brambles, 30f);
            arrowsAt = 10 + PairHazards; stride = PairArrowSize2;
        }
        for (int s = 0; s < PairArrows; s++)
        {
            int k = arrowsAt + s * stride;
            if (s >= count) { o.Slice(k, stride).Clear(); continue; }
            ref readonly var ar = ref arrows[pick[s]];
            o[k] = 1f;
            o[k + 1] = BotWorld.Delta(ar.Pos.X - p.X, BotWorld.Width) / 160f; o[k + 2] = BotWorld.Delta(ar.Pos.Y - p.Y, BotWorld.Height) / 120f;
            o[k + 3] = ar.Vel.X / 5f; o[k + 4] = ar.Vel.Y / 5f;
            o[k + 5] = ar.HurtsMe ? 1f : 0f; o[k + 6] = ar.HurtsFoe ? 1f : 0f;
            o[k + 7] = ArrowPath.Distance(q, ar.Pos) / 200f;
            if (!v2) continue;
            for (int e = 0; e < ArrowExtra; e++) o[k + PairArrowSize + e] = 0f;
            int slot = ArrowKindSlot(ar.Kind);
            if (slot >= 0) o[k + PairArrowSize + slot] = 1f;
            o[k + PairArrowSize + 5] = ar.Fuse >= 0 ? ar.Fuse / 50f : 0f;
        }
    }

    /// <summary>The hazard nearest <paramref name="from"/>: present, dx/160, dy/120 (wrapped), frames/<paramref name="frameScale"/>.</summary>
    static void Nearest(Span<float> o, Vector2 from, ReadOnlySpan<ValueHazard> hazards, float frameScale)
    {
        int best = -1; float bd = float.MaxValue;
        for (int i = 0; i < hazards.Length; i++)
        {
            float d = ArrowPath.Distance(from, hazards[i].Pos);
            if (d < bd) { bd = d; best = i; }
        }
        if (best < 0) { o[0] = 0f; o[1] = 0f; o[2] = 0f; o[3] = 0f; return; }
        var h = hazards[best];
        o[0] = 1f; o[1] = BotWorld.Delta(h.Pos.X - from.X, BotWorld.Width) / 160f; o[2] = BotWorld.Delta(h.Pos.Y - from.Y, BotWorld.Height) / 120f;
        o[3] = Math.Max(0, h.Frames) / frameScale;
    }

    /// <summary>No solid tile on the segment (sampled every 5 px), as BotEval's lines of fire.</summary>
    static bool Clear(BotWorld w, Vector2 from, float dx, float dy)
    {
        float len = Math.Max(Math.Abs(dx), Math.Abs(dy));
        int n = (int)(len / 5f);
        for (int i = 1; i < n; i++)
        {
            float x = from.X + dx * i / n, y = from.Y + dy * i / n;
            if (x >= BotWorld.Width) x -= BotWorld.Width; else if (x < 0f) x += BotWorld.Width;
            if (y >= BotWorld.Height) y -= BotWorld.Height; else if (y < 0f) y += BotWorld.Height;
            if (w.SolidAt(x, y)) return false;
        }
        return true;
    }
}

/// <summary>How <see cref="BotValueNet"/> runs its first two layers: scalar loops, or 4 / 8 hidden
/// units (second layer: outputs) a step. Every kernel computes the same floats (each unit's sum in
/// the same order, no fused multiply-add); the vector ones only run when the lanes are accelerated
/// (the browser: the interpreter's wasm SIMD) and the layers' sizes are multiples of the lanes.</summary>
internal enum ValueKernel { Scalar, Vector128, Vector256 }

/// <summary>The learned leaf evaluation's network (Bot.Arena nnue-train; NeuralNet format 2,
/// ReLU hidden layers, sigmoid outputs) with its first layer split by input block
/// (<see cref="ValueFeatures"/>): <see cref="Block"/> adds a block's share of the first layer
/// into an accumulator, <see cref="Finish"/> runs the rest from the summed accumulator. One
/// output: the probability that the archer wins the round, the value is 2p - 1. Two outputs: the
/// probabilities that the enemy dies and that the archer dies within the training's horizon,
/// the value is the first minus the second. Values lie in [-1, 1]. Weights only, shared by every
/// search; each search owns its accumulators.</summary>
internal sealed class BotValueNet
{
    public readonly NeuralNet Net;
    /// <summary>The shipped network (Bot/BotValue.bin), embedded in the assembly: u6-h256x32 of the
    /// TF.EX-rules family (17/12; layout 2, 178-256-32-2; tfex loop v2 round 6: trained on the 5 newest
    /// rounds of 300 games played under --tfex by the best net of the time). Duel (duel --nnue-a, B = the
    /// default search) under --tfex, drill/bramble/laser: 58.8 % / 65.2 % (seeds 7/11) and 62.3 % / 60.8 %
    /// on fresh seeds 13/17, where the previous net t0-h256x32 made 51.2 % / 55.7 %. Same size as t0, so the
    /// same cost (Vector128 kernel in the browser, SIMD-STATUS.md).</summary>
    internal const string ResourceName = "TF.Bots.Core.BotValue.bin";
    /// <summary>The shipped blend: leaf = ShippedWeight × ShippedScale × value + (1 - ShippedWeight) × BotEval
    /// (duel --nnue-w 0.5 --nnue-scale 5000: 61.5 % / 59.5 % against the default, seeds 7 and 11).</summary>
    internal const float ShippedWeight = 0.5f, ShippedScale = 5000f;
    static BotValueNet? shipped;

    /// <summary>The embedded network, read once.</summary>
    public static BotValueNet Shipped
    {
        get
        {
            if (shipped != null) return shipped;
            using var s = typeof(BotValueNet).Assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"resource {ResourceName} missing");
            return shipped = new BotValueNet(NeuralNet.Read(s));
        }
    }
    /// <summary>The first layer transposed (one row of Hidden weights per input), then its biases.</summary>
    readonly float[] w1T, b1;
    /// <summary>The second layer transposed (one row of its outputs per hidden unit), for Finish's
    /// vector paths; null with the scalar kernel.</summary>
    readonly float[]? w2T;
    /// <summary>How the first layer's accumulators and the second layer are computed (all give the same floats).</summary>
    public readonly ValueKernel Kernel;
    public readonly int Hidden;

    /// <summary>The network's input layout (by its input count).</summary>
    public readonly ValueLayout Layout;

    public BotValueNet(NeuralNet net) : this(net, BestKernel(net)) { }

    /// <summary>With a chosen <paramref name="kernel"/> (Bot.Arena's identity checks compare them);
    /// one the machine or the network's sizes cannot run falls back to the scalar loops.</summary>
    public BotValueNet(NeuralNet net, ValueKernel kernel)
    {
        var layout = ValueLayout.Of(net.Inputs);
        if (layout == null || !net.HiddenRelu || !net.OutputSigmoid || net.Outputs > 2 || net.Layers < 2)
            throw new ArgumentException($"a value network takes {ValueFeatures.Size} or {ValueFeatures.Size2} inputs, ReLU hidden layers and 1-2 sigmoid outputs (got {string.Join("-", net.Sizes)})");
        Net = net; Hidden = net.Sizes[1]; Layout = layout;
        int nin = net.Inputs;
        w1T = new float[nin * Hidden]; b1 = new float[Hidden];
        Transpose(net.P, net.WeightOffset(0), Hidden, nin, w1T);
        Array.Copy(net.P, net.BiasOffset(0), b1, 0, Hidden);
        Kernel = Runs(kernel, net) ? kernel : ValueKernel.Scalar;
        if (Kernel == ValueKernel.Scalar) return;
        int nout = net.Sizes[2];
        w2T = new float[Hidden * nout];
        Transpose(net.P, net.WeightOffset(1), nout, Hidden, w2T);
    }

    /// <summary>The <paramref name="rows"/> × <paramref name="columns"/> matrix at <paramref name="at"/>, column by column into
    /// <paramref name="into"/>; four by four where the browser's interpreter has vectors.</summary>
    static void Transpose(float[] from, int at, int rows, int columns, float[] into)
    {
        int r4 = 0, c4 = 0;
        if (Vector128.IsHardwareAccelerated && rows >= 4 && columns >= 4)
        {
            r4 = rows & ~3; c4 = columns & ~3;
            ref float src = ref from[at], dst = ref into[0];
            for (int r = 0; r < r4; r += 4)
                for (int c = 0; c < c4; c += 4)
                {
                    int k = r * columns + c, o = c * rows + r;
                    var a = Vector128.LoadUnsafe(ref src, (nuint)k); var b = Vector128.LoadUnsafe(ref src, (nuint)(k + columns));
                    var d = Vector128.LoadUnsafe(ref src, (nuint)(k + 2 * columns)); var e = Vector128.LoadUnsafe(ref src, (nuint)(k + 3 * columns));
                    Vector128.Create(a[0], b[0], d[0], e[0]).StoreUnsafe(ref dst, (nuint)o);
                    Vector128.Create(a[1], b[1], d[1], e[1]).StoreUnsafe(ref dst, (nuint)(o + rows));
                    Vector128.Create(a[2], b[2], d[2], e[2]).StoreUnsafe(ref dst, (nuint)(o + 2 * rows));
                    Vector128.Create(a[3], b[3], d[3], e[3]).StoreUnsafe(ref dst, (nuint)(o + 3 * rows));
                }
        }
        for (int r = 0; r < rows; r++)
            for (int c = r < r4 ? c4 : 0; c < columns; c++) into[c * rows + r] = from[at + r * columns + c];
    }

    /// <summary>The fastest kernel here: Bot.Arena (native) 8 lanes, the mod (the browser's
    /// interpreter with wasm SIMD, or a desktop JIT) 4 lanes, else scalar.</summary>
    static ValueKernel BestKernel(NeuralNet net)
    {
#if HF_ARENA
        if (Runs(ValueKernel.Vector256, net)) return ValueKernel.Vector256;
#endif
        return Runs(ValueKernel.Vector128, net) ? ValueKernel.Vector128 : ValueKernel.Scalar;
    }

    /// <summary>Lanes accelerated here, and the hidden units and the second layer's outputs a multiple of the lanes.</summary>
    static bool Runs(ValueKernel kernel, NeuralNet net)
    {
        int hidden = net.Sizes[1], nout = net.Sizes[2];
        return kernel switch
        {
            ValueKernel.Vector128 => Vector128.IsHardwareAccelerated && hidden % 4 == 0 && nout % 4 == 0,
            ValueKernel.Vector256 => Vector256.IsHardwareAccelerated && hidden % 8 == 0 && nout % 8 == 0,
            _ => true,
        };
    }

    /// <summary>The first layer's biases into <paramref name="acc"/>.</summary>
    public void Bias(Span<float> acc) => b1.CopyTo(acc);

    /// <summary>Adds inputs <paramref name="x"/> (at input index <paramref name="at"/>) through the
    /// first layer into <paramref name="acc"/> (zero inputs skipped: tiles, flags).</summary>
    public void Block(ReadOnlySpan<float> x, int at, Span<float> acc)
    {
        for (int i = 0; i < x.Length; i++)
        {
            float v = x[i];
            if (v == 0f) continue;
            int row = (at + i) * Hidden;
            for (int j = 0; j < Hidden; j++) acc[j] += w1T[row + j] * v;
        }
    }

    /// <summary><see cref="Block(ReadOnlySpan{float}, int, Span{float})"/> on arrays (the search's
    /// leaf: no span indexer or field load per weight in the browser's interpreter): the first
    /// <paramref name="count"/> inputs of <paramref name="x"/> into <paramref name="acc"/> from <paramref name="accAt"/>.</summary>
    public void Block(float[] x, int count, int at, float[] acc, int accAt)
    {
        var w = w1T;
        int hidden = Hidden, end4 = hidden & ~3;
        // The vector kernels: 4 or 8 hidden units a step. Each unit keeps its own sum in the same
        // input order and the product is rounded before the add (no fused multiply-add): the same floats.
        if (Kernel == ValueKernel.Vector128)
        {
            ref float accRef = ref acc[accAt];
            int i = 0;
            while (i < count)
            {
                // The next four inputs that are not zero, in one pass: each sum still takes them one after the other.
                int n = 0, i0 = 0, i1 = 0, i2 = 0, i3 = 0;
                for (; i < count && n < 4; i++) if (x[i] != 0f) { if (n == 0) i0 = i; else if (n == 1) i1 = i; else if (n == 2) i2 = i; else i3 = i; n++; }
                if (n == 4)
                {
                    ref float w0 = ref w[(at + i0) * hidden], w1 = ref w[(at + i1) * hidden], w2 = ref w[(at + i2) * hidden], w3 = ref w[(at + i3) * hidden];
                    Vector128<float> v0 = Vector128.Create(x[i0]), v1 = Vector128.Create(x[i1]), v2 = Vector128.Create(x[i2]), v3 = Vector128.Create(x[i3]);
                    for (int j = 0; j < hidden; j += 4)
                    {
                        var sum = Vector128.Add(Vector128.LoadUnsafe(ref accRef, (nuint)j), Vector128.Multiply(Vector128.LoadUnsafe(ref w0, (nuint)j), v0));
                        sum = Vector128.Add(sum, Vector128.Multiply(Vector128.LoadUnsafe(ref w1, (nuint)j), v1));
                        sum = Vector128.Add(sum, Vector128.Multiply(Vector128.LoadUnsafe(ref w2, (nuint)j), v2));
                        Vector128.Add(sum, Vector128.Multiply(Vector128.LoadUnsafe(ref w3, (nuint)j), v3)).StoreUnsafe(ref accRef, (nuint)j);
                    }
                    continue;
                }
                if (n > 0) AddRow(w, (at + i0) * hidden, x[i0], acc, accAt, hidden);
                if (n > 1) AddRow(w, (at + i1) * hidden, x[i1], acc, accAt, hidden);
                if (n > 2) AddRow(w, (at + i2) * hidden, x[i2], acc, accAt, hidden);
            }
            return;
        }
#if HF_ARENA
        if (Kernel == ValueKernel.Vector256)
        {
            ref float accRef = ref acc[accAt];
            for (int i = 0; i < count; i++)
            {
                float v = x[i];
                if (v == 0f) continue;
                var vv = Vector256.Create(v);
                ref float wRef = ref w[(at + i) * hidden];
                for (int j = 0; j < hidden; j += 8)
                {
                    var a = Vector256.LoadUnsafe(ref accRef, (nuint)j);
                    var p = Vector256.Multiply(Vector256.LoadUnsafe(ref wRef, (nuint)j), vv);
                    Vector256.Add(a, p).StoreUnsafe(ref accRef, (nuint)j);
                }
            }
            return;
        }
#endif
        for (int i = 0; i < count; i++)
        {
            float v = x[i];
            if (v == 0f) continue;
            int row = (at + i) * hidden - accAt;
            // Four accumulators a pass (each its own sum: the same floats), fewer loop steps to interpret.
            int j = accAt, stop = accAt + end4;
            if (v == 1f)
            {
                // A flag or a solid tile: w × 1 is w (the same floats, no multiply to interpret).
                for (; j < stop; j += 4)
                {
                    acc[j] += w[row + j]; acc[j + 1] += w[row + j + 1];
                    acc[j + 2] += w[row + j + 2]; acc[j + 3] += w[row + j + 3];
                }
                for (; j < accAt + hidden; j++) acc[j] += w[row + j];
                continue;
            }
            for (; j < stop; j += 4)
            {
                acc[j] += w[row + j] * v; acc[j + 1] += w[row + j + 1] * v;
                acc[j + 2] += w[row + j + 2] * v; acc[j + 3] += w[row + j + 3] * v;
            }
            for (; j < accAt + hidden; j++) acc[j] += w[row + j] * v;
        }
    }

    /// <summary>One input's row of weights × <paramref name="v"/> into <paramref name="acc"/>, four units a step.</summary>
    static void AddRow(float[] w, int row, float v, float[] acc, int accAt, int hidden)
    {
        ref float accRef = ref acc[accAt], wRef = ref w[row];
        var vv = Vector128.Create(v);
        for (int j = 0; j < hidden; j += 4)
            Vector128.Add(Vector128.LoadUnsafe(ref accRef, (nuint)j), Vector128.Multiply(Vector128.LoadUnsafe(ref wRef, (nuint)j), vv)).StoreUnsafe(ref accRef, (nuint)j);
    }

    /// <summary>Both archers' accumulators added into <paramref name="acc"/> (the enemy's from <paramref name="foeAt"/>).</summary>
    public void Sum(float[] me, float[] foe, int foeAt, float[] acc)
    {
        int hidden = Hidden;
        if (Kernel == ValueKernel.Scalar) { for (int j = 0; j < hidden; j++) acc[j] = me[j] + foe[foeAt + j]; return; }
        ref float m = ref me[0], f = ref foe[foeAt], a = ref acc[0];
        for (int j = 0; j < hidden; j += 4) Vector128.Add(Vector128.LoadUnsafe(ref m, (nuint)j), Vector128.LoadUnsafe(ref f, (nuint)j)).StoreUnsafe(ref a, (nuint)j);
    }

    /// <summary>The incremental update (chess NNUE's): <paramref name="acc"/> (from
    /// <paramref name="accAt"/>) holds the first layer of <paramref name="prev"/>'s inputs at input
    /// index <paramref name="at"/>; it becomes that of <paramref name="x"/>'s by adding only the
    /// inputs that changed (an archer's tiles, flags and arrows mostly stay from one run's end to
    /// the next). Copies x into prev. Returns the inputs changed.</summary>
    public int Update(float[] x, float[] prev, int count, int at, float[] acc, int accAt)
    {
        var w = w1T;
        int hidden = Hidden, end4 = hidden & ~3, changed = 0;
        if (Kernel != ValueKernel.Scalar)
        {
            // 4 hidden units a step (Block's vector kernel: the same floats as the loop below).
            ref float accRef = ref acc[accAt];
            for (int i = 0; i < count; i++)
            {
                float v = x[i] - prev[i];
                if (v == 0f) continue;
                prev[i] = x[i]; changed++;
                var vv = Vector128.Create(v);
                ref float wRef = ref w[(at + i) * hidden];
                for (int j = 0; j < hidden; j += 4)
                {
                    var p = Vector128.Multiply(Vector128.LoadUnsafe(ref wRef, (nuint)j), vv);
                    Vector128.Add(Vector128.LoadUnsafe(ref accRef, (nuint)j), p).StoreUnsafe(ref accRef, (nuint)j);
                }
            }
            return changed;
        }
        for (int i = 0; i < count; i++)
        {
            float v = x[i] - prev[i];
            if (v == 0f) continue;
            prev[i] = x[i]; changed++;
            int row = (at + i) * hidden - accAt;
            int j = accAt, stop = accAt + end4;
            for (; j < stop; j += 4)
            {
                acc[j] += w[row + j] * v; acc[j + 1] += w[row + j + 1] * v;
                acc[j + 2] += w[row + j + 2] * v; acc[j + 3] += w[row + j + 3] * v;
            }
            for (; j < accAt + hidden; j++) acc[j] += w[row + j] * v;
        }
        return changed;
    }

    /// <summary>The value in [-1, 1] from a first-layer accumulator (pre-activation); <paramref
    /// name="act"/> is the caller's NeuralNet.NewActivations buffer.</summary>
    public float Finish(ReadOnlySpan<float> acc, float[][] act)
    {
        var h = act[1];
        for (int j = 0; j < Hidden; j++) h[j] = acc[j] > 0f ? acc[j] : 0f;
        var o = Net.ForwardFrom(act, 1);
        return o.Length == 1 ? 2f * o[0] - 1f : o[0] - o[1];
    }

    /// <summary><see cref="Finish(ReadOnlySpan{float}, float[][])"/> from an array accumulator, the
    /// second layer over the active (non-zero) ReLU units only: a skipped term is w × 0 = ±0, and
    /// a sum that starts at +0 never becomes -0, so adding it changes nothing (same floats).
    /// <paramref name="on"/>: the caller's scratch of Hidden ints (the network is shared between threads).</summary>
    public float Finish(float[] acc, float[][] act, int[] on)
    {
        var h = act[1];
        int hidden = Hidden, nz = 0;
        if (Kernel != ValueKernel.Scalar)
        {
            // Four units a step, none on in many: the units on one by one, as the loop below. Finish's vector paths read only those.
            ref float accRef = ref acc[0];
            for (int j = 0; j < hidden; j += 4)
            {
                uint m = Vector128.GreaterThan(Vector128.LoadUnsafe(ref accRef, (nuint)j), Vector128<float>.Zero).ExtractMostSignificantBits();
                for (int i = j; m != 0; i++, m >>= 1) if ((m & 1) != 0) { h[i] = acc[i]; on[nz++] = i; }
            }
        }
        else for (int j = 0; j < hidden; j++) { float a = acc[j]; if (a > 0f) { h[j] = a; on[nz++] = j; } else h[j] = 0f; }
        var p = Net.P;
        var output = act[2];
        int nout = Net.Sizes[2], w = Net.WeightOffset(1), b = Net.BiasOffset(1);
        bool last = Net.Layers == 2;
        // The vector kernels: 4 or 8 outputs a step over the second layer transposed; each output's
        // sum runs over the same active units in the same order, products rounded before the add.
        if (w2T != null)
        {
            ref float zRef = ref output[0];
            ref float wRef = ref w2T[0];
#if HF_ARENA
            if (Kernel == ValueKernel.Vector256)
            {
                for (int k = 0; k < nout; k += 8) Vector256<float>.Zero.StoreUnsafe(ref zRef, (nuint)k);
                for (int n = 0; n < nz; n++)
                {
                    int i = on[n];
                    var hv = Vector256.Create(h[i]);
                    for (int k = 0; k < nout; k += 8)
                    {
                        var z = Vector256.LoadUnsafe(ref zRef, (nuint)k);
                        var prod = Vector256.Multiply(Vector256.LoadUnsafe(ref wRef, (nuint)(i * nout + k)), hv);
                        Vector256.Add(z, prod).StoreUnsafe(ref zRef, (nuint)k);
                    }
                }
            }
            else
#endif
            {
                for (int k = 0; k < nout; k += 4) Vector128<float>.Zero.StoreUnsafe(ref zRef, (nuint)k);
                // Four active units a pass, each sum still taking them one after the other.
                int four = nz & ~3;
                for (int n = 0; n < four; n += 4)
                {
                    int a = on[n], b2 = on[n + 1], c = on[n + 2], d = on[n + 3];
                    Vector128<float> ha = Vector128.Create(h[a]), hb = Vector128.Create(h[b2]), hc = Vector128.Create(h[c]), hd = Vector128.Create(h[d]);
                    a *= nout; b2 *= nout; c *= nout; d *= nout;
                    for (int k = 0; k < nout; k += 4)
                    {
                        var z = Vector128.Add(Vector128.LoadUnsafe(ref zRef, (nuint)k), Vector128.Multiply(Vector128.LoadUnsafe(ref wRef, (nuint)(a + k)), ha));
                        z = Vector128.Add(z, Vector128.Multiply(Vector128.LoadUnsafe(ref wRef, (nuint)(b2 + k)), hb));
                        z = Vector128.Add(z, Vector128.Multiply(Vector128.LoadUnsafe(ref wRef, (nuint)(c + k)), hc));
                        Vector128.Add(z, Vector128.Multiply(Vector128.LoadUnsafe(ref wRef, (nuint)(d + k)), hd)).StoreUnsafe(ref zRef, (nuint)k);
                    }
                }
                for (int n = four; n < nz; n++)
                {
                    int i = on[n];
                    var hv = Vector128.Create(h[i]);
                    int row = i * nout;
                    for (int k = 0; k < nout; k += 4)
                    {
                        var prod = Vector128.Multiply(Vector128.LoadUnsafe(ref wRef, (nuint)(row + k)), hv);
                        Vector128.Add(Vector128.LoadUnsafe(ref zRef, (nuint)k), prod).StoreUnsafe(ref zRef, (nuint)k);
                    }
                }
            }
            for (int k = 0; k < nout; k++)
            {
                float z = output[k] + p[b + k];
                output[k] = !last ? (z > 0f ? z : 0f) : 1f / (1f + MathF.Exp(-z));
            }
            var ov = last ? output : Net.ForwardFrom(act, 2);
            return ov.Length == 1 ? 2f * ov[0] - 1f : ov[0] - ov[1];
        }
        for (int k = 0; k < nout; k++, w += hidden)
        {
            float z = 0f;
            for (int n = 0; n < nz; n++) { int i = on[n]; z += p[w + i] * h[i]; }
            z += p[b + k];
            output[k] = !last ? (z > 0f ? z : 0f) : 1f / (1f + MathF.Exp(-z));
        }
        var o = last ? output : Net.ForwardFrom(act, 2);
        return o.Length == 1 ? 2f * o[0] - 1f : o[0] - o[1];
    }

    /// <summary>The value of a whole input vector (the first layer from scratch: the unsplit cost).</summary>
    public float Full(ReadOnlySpan<float> x, float[][] act)
    {
        Span<float> acc = stackalloc float[Hidden];
        Bias(acc); Block(x, 0, acc);
        return Finish(acc, act);
    }
}
