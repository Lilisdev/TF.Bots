using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;

namespace TF.Bots.Engine;

using TF.Bots.Core;

/// <summary>What the engine offers outside (docs/adr/0017): plain numbers in and out, none of its own types. This folder is not built into the mod, whose public
/// API stays BotHost and BotRegistry. Here: the network that says how good a position is, for who trains it.</summary>
public sealed class ValueNetwork
{
    readonly NeuralNet net;
    ValueNetwork(NeuralNet net) => this.net = net;

    /// <summary>An HFNN file's network. InvalidDataException, EndOfStreamException: it is not one.</summary>
    public static ValueNetwork Read(byte[] file) => new(NeuralNet.Read(new MemoryStream(file, false)));
    public byte[] ToFile() { var to = new MemoryStream(); net.Write(to); return to.ToArray(); }

    /// <summary>A new one: ReLU between the layers, sigmoid at the end.</summary>
    public static ValueNetwork Of(int[] sizes, float[] weights) => new(new NeuralNet(sizes, weights, 1, null, false, true, true));
    /// <summary>The same shape with other weights (kept, not copied).</summary>
    public ValueNetwork With(float[] weights) => new(new NeuralNet(net.Sizes, weights, net.Repeat, null, false, net.HiddenRelu, net.OutputSigmoid));

    public IReadOnlyList<int> Sizes => net.Sizes;
    /// <summary>All of them, a layer's weights then its biases.</summary>
    public ReadOnlySpan<float> Weights => net.P;
    public int WeightsAt(int layer) => net.WeightOffset(layer);
    public int BiasesAt(int layer) => net.BiasOffset(layer);

    /// <summary>The values of each layer, to be filled by <see cref="Forward"/>; the first one is the input.</summary>
    public float[][] NewLayers() => net.NewActivations();
    /// <summary>The last layer.</summary>
    public float[] Forward(float[][] layers) => net.Forward(layers);

    /// <summary>Whether its inputs are those of <see cref="PositionInputs"/>, and its two outputs "the enemy dies" and "I die".</summary>
    public bool SeesPositions => net.Outputs == 2 && ValueLayout.Of(net.Inputs) != null;
}

/// <summary>An archer: position and speed in pixels and pixels a frame.</summary>
public readonly record struct SeenArcher(float X, float Y, float SpeedX, float SpeedY, bool OnGround, bool Dodging, bool Ducking, bool FacesRight, int Arrows, int NextArrow, bool DodgeResting, int DodgeRest);
/// <summary>An arrow in the air. Fuse: the frames left before it blows up; below 0: it does not.</summary>
public readonly record struct SeenArrow(float X, float Y, float SpeedX, float SpeedY, bool HurtsMe, bool HurtsFoe, int Kind, int Fuse);
/// <summary>A position seen by one archer. Items: what can be picked up. Miasma: how far it has come from the left and from the right.</summary>
public sealed record SeenPosition(SeenArcher Me, SeenArcher Foe, IReadOnlyList<SeenArrow> Arrows, IReadOnlyList<(float X, float Y)> Items, (float Left, float Right, bool Deadly) Miasma);

/// <summary>Positions of one level as the bots' network sees them, made by the bots' own code.</summary>
public sealed class PositionInputs
{
    /// <summary>A level is this many cells of 10 pixels.</summary>
    public const int Width = BotWorld.W, Height = BotWorld.H;
    readonly BotWorld world;
    public PositionInputs(bool[] solid, bool[] jumpThrough) => world = new BotWorld(solid, jumpThrough);

    /// <summary>How many inputs the networks of today have, and in them those of one archer (me, then the enemy, then the two together).</summary>
    public static int Size => ValueLayout.V2Layout.Size;
    public static int ArcherSize => ValueLayout.V2Layout.ArcherSize;

    /// <param name="size">The network's first layer.</param>
    public float[] Of(SeenPosition at, int size)
    {
        var layout = ValueLayout.Of(size) ?? throw new ArgumentException($"no network of {size} inputs sees positions");
        var x = new float[layout.Size];
        if (at.Miasma is { Left: 0, Right: 0 }) world.ClearMiasma(); else world.SetMiasma(at.Miasma.Left, at.Miasma.Right, at.Miasma.Deadly);
        SimArcher me = Archer(at.Me), foe = Archer(at.Foe);
        bool hm = Nearest(at.Items, me.Pos, out var am), hf = Nearest(at.Items, foe.Pos, out var af);
        ValueFeatures.Archer(x, world, me, 0, hm, am, layout.V2, (ArrowKind)at.Me.NextArrow);
        ValueFeatures.Archer(x.AsSpan(layout.ArcherSize), world, foe, 0, hf, af, layout.V2, (ArrowKind)at.Foe.NextArrow);
        var arrows = at.Arrows.Select(a => new ValueArrow { Pos = new Vector2(a.X, a.Y), Vel = new Vector2(a.SpeedX, a.SpeedY), HurtsMe = a.HurtsMe, HurtsFoe = a.HurtsFoe, Kind = (ArrowKind)a.Kind, Fuse = a.Fuse }).ToArray();
        var bombs = at.Arrows.Where(a => a.Fuse >= 0).Select(a => new ValueHazard { Pos = new Vector2(a.X, a.Y), Frames = a.Fuse }).ToArray();
        ValueFeatures.Pair(x.AsSpan(2 * layout.ArcherSize), world, me, foe, arrows, bombs, default, layout.V2);
        return x;
    }

    static SimArcher Archer(in SeenArcher a) => new()
    {
        Pos = new Vector2(a.X, a.Y), Speed = new Vector2(a.SpeedX, a.SpeedY), OnGround = a.OnGround, Dodging = a.Dodging, Ducking = a.Ducking,
        Facing = a.FacesRight ? 1 : -1, Arrows = a.Arrows, DodgeCooldown = a.DodgeResting, CooldownLeft = Math.Min(a.DodgeRest, (byte)BotSim.DodgeCooldownTime),
    };

    static bool Nearest(IReadOnlyList<(float X, float Y)> items, Vector2 from, out Vector2 at)
    {
        at = default; float best = float.MaxValue;
        foreach (var (x, y) in items) { var p = new Vector2(x, y); float d = ArrowPath.Distance(from, p); if (d < best) { best = d; at = p; } }
        return best < float.MaxValue;
    }
}
