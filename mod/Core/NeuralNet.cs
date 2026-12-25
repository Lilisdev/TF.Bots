using System;
using System.IO;

namespace TF.Bots.Core;

/// <summary>The neural bot's policy network (inference only): a fully connected net, tanh hidden
/// layers, a linear output layer, its parameters in one flat array laid out as Bot.Arena's Mlp
/// (per layer: the weights row by row, one row per output, then the biases). The forward pass is
/// plain scalar float arithmetic in a fixed order (no SIMD): the same buttons on every run.
/// A layer can be residual (Bot.Arena's Mlp.Deepen): <c>act[l + 1] = act[l - 1] + W·act[l] + b</c>, no tanh.
/// File format (little-endian), written by `Bot.Arena rl-export`: "HFNN", format 1, action repeat,
/// layer count, layer sizes, parameters. Format 2 (Bot.Arena nnue-train, BotValueNet) adds an
/// activation byte after the format: bit 0 ReLU hidden layers (else tanh), bit 1 sigmoid outputs
/// (else linear). Format 4 (a policy with a residual layer, PBT growth) adds one byte per layer after
/// the sizes (1: residual). Format 3 (only a policy trained with `rl --mask`): format 4 plus an int of
/// flags after the repeat (bit 0: masked, <see cref="Masked"/>). Every other net keeps format 1,
/// byte for byte. (On bot-engage the residual format was 2; bot-league renumbered it 4 because
/// main's value network already used 2.)</summary>
internal sealed class NeuralNet
{
    const int Format = 1, FormatActivations = 2, FormatFlags = 3, FormatResidual = 4;
    /// <summary>The shipped network (Bot.Arena rl run4's final network, docs/bot.md), embedded in the assembly.</summary>
    internal const string ResourceName = "TF.Bots.Core.NeuralPolicy.bin";

    public readonly int[] Sizes;
    public readonly float[] P;
    /// <summary>Frames per decision the network was trained with.</summary>
    public readonly int Repeat;
    /// <summary>Per layer: residual (see the class summary); never the first or the last.</summary>
    public readonly bool[] Residual;
    /// <summary>Trained with action masking (rl --mask): NeuralBrain never picks a button NeuralMask rules out.</summary>
    public readonly bool Masked;
    readonly int[] wOff, bOff;
    /// <summary>Hidden layers ReLU instead of tanh; outputs through a sigmoid instead of linear (format 2).</summary>
    public readonly bool HiddenRelu, OutputSigmoid;

    public int WeightOffset(int layer) => wOff[layer];
    public int BiasOffset(int layer) => bOff[layer];

    public int Inputs => Sizes[0];
    public int Outputs => Sizes[^1];
    public int Layers => Sizes.Length - 1;

    public NeuralNet(int[] sizes, float[] p, int repeat, bool[]? residual = null, bool masked = false, bool hiddenRelu = false, bool outputSigmoid = false)
    {
        HiddenRelu = hiddenRelu; OutputSigmoid = outputSigmoid;
        if (sizes.Length < 2) throw new ArgumentException("a network needs an input and an output size");
        Sizes = (int[])sizes.Clone(); Repeat = repeat; Masked = masked;
        Residual = residual != null ? (bool[])residual.Clone() : new bool[sizes.Length - 1];
        if (Residual.Length != Layers) throw new ArgumentException($"{Residual.Length} residual flags for {Layers} layers");
        for (int l = 0; l < Layers; l++)
            if (Residual[l] && (l == 0 || l == Layers - 1 || Residual[l - 1] || Sizes[l + 1] != Sizes[l - 1]))
                throw new ArgumentException($"layer {l} cannot be residual");
        wOff = new int[Layers]; bOff = new int[Layers];
        int n = 0;
        for (int l = 0; l < Layers; l++)
        {
            wOff[l] = n; n += Sizes[l] * Sizes[l + 1];
            bOff[l] = n; n += Sizes[l + 1];
        }
        if (p.Length != n) throw new ArgumentException($"{p.Length} parameters for layers {string.Join("-", sizes)} ({n} expected)");
        P = p;
    }

    /// <summary>Activation buffers, one per layer (Act[0] the input, the last one the logits).</summary>
    public float[][] NewActivations()
    {
        var act = new float[Sizes.Length][];
        for (int l = 0; l < Sizes.Length; l++) act[l] = new float[Sizes[l]];
        return act;
    }

    /// <summary>The logits of input <c>act[0]</c>, written to <c>act[^1]</c>.</summary>
    public float[] Forward(float[][] act) => ForwardFrom(act, 0);

    /// <summary>The forward pass from layer <paramref name="from"/>'s activations <c>act[from]</c>
    /// (BotValueNet computes the first layer itself, by input block).</summary>
    public float[] ForwardFrom(float[][] act, int from)
    {
        // Invariants in locals and the activation chosen once per layer (the browser interprets
        // every field load and branch); the sums in the same order as ever.
        var p = P;
        int layers = Layers;
        for (int l = from; l < layers; l++)
        {
            int nin = Sizes[l], nout = Sizes[l + 1], w = wOff[l], b = bOff[l];
            var input = act[l]; var output = act[l + 1];
            int kind = l < layers - 1 && !Residual[l] ? (HiddenRelu ? 0 : 1) : OutputSigmoid && l == layers - 1 ? 2 : 3;
            var skip = Residual[l] ? act[l - 1] : null;
            for (int j = 0; j < nout; j++, w += nin)
            {
                float z = 0f;
                for (int i = 0; i < nin; i++) z += p[w + i] * input[i];
                z += p[b + j];
                output[j] = kind == 0 ? (z > 0f ? z : 0f) : kind == 1 ? MathF.Tanh(z) : kind == 2 ? 1f / (1f + MathF.Exp(-z)) : skip != null ? skip[j] + z : z;
            }
        }
        return act[^1];
    }

    public static NeuralNet Read(Stream s)
    {
        using var r = new BinaryReader(s);
        if (r.ReadByte() != 'H' || r.ReadByte() != 'F' || r.ReadByte() != 'N' || r.ReadByte() != 'N') throw new InvalidDataException("not a Hyperfold neural network");
        int format = r.ReadInt32();
        if (format != Format && format != FormatActivations && format != FormatResidual && format != FormatFlags) throw new InvalidDataException("unknown network format");
        int activations = format == FormatActivations ? r.ReadByte() : 0;
        int repeat = r.ReadInt32();
        int flags = format == FormatFlags ? r.ReadInt32() : 0;
        var sizes = new int[r.ReadInt32()];
        for (int i = 0; i < sizes.Length; i++) sizes[i] = r.ReadInt32();
        var residual = new bool[sizes.Length - 1];
        if (format == FormatResidual || format == FormatFlags) for (int l = 0; l < residual.Length; l++) residual[l] = r.ReadByte() != 0;
        int n = 0;
        for (int l = 0; l + 1 < sizes.Length; l++) n += sizes[l] * sizes[l + 1] + sizes[l + 1];
        var p = new float[n];
        // All at once: one interpreted call a number took most of the first plan's time in the browser.
        if (BitConverter.IsLittleEndian) s.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(p.AsSpan()));
        else for (int i = 0; i < n; i++) p[i] = r.ReadSingle();
        return new NeuralNet(sizes, p, repeat, residual, (flags & 1) != 0, (activations & 1) != 0, (activations & 2) != 0);
    }

    public void Write(Stream s)
    {
        using var w = new BinaryWriter(s);
        w.Write((byte)'H'); w.Write((byte)'F'); w.Write((byte)'N'); w.Write((byte)'N');
        bool residual = Array.IndexOf(Residual, true) >= 0;
        if ((HiddenRelu || OutputSigmoid) && (residual || Masked)) throw new InvalidOperationException("no file format for activations with residual layers or a mask");
        // Format 1 when the activations are the policy's and nothing is residual or masked (the shipped files stay byte for byte).
        if (HiddenRelu || OutputSigmoid) { w.Write(FormatActivations); w.Write((byte)((HiddenRelu ? 1 : 0) | (OutputSigmoid ? 2 : 0))); }
        else w.Write(Masked ? FormatFlags : residual ? FormatResidual : Format);
        w.Write(Repeat);
        if (Masked) w.Write(1);
        w.Write(Sizes.Length);
        foreach (int size in Sizes) w.Write(size);
        if (residual || Masked) foreach (bool b in Residual) w.Write((byte)(b ? 1 : 0));
        foreach (float p in P) w.Write(p);
    }

    static NeuralNet? shipped;

    /// <summary>The embedded network, read once (no file on the player's disk).</summary>
    public static NeuralNet Shipped
    {
        get
        {
            if (shipped != null) return shipped;
            using var s = typeof(NeuralNet).Assembly.GetManifestResourceStream(ResourceName)
                ?? throw new InvalidOperationException($"resource {ResourceName} missing");
            return shipped = Read(s);
        }
    }
}
