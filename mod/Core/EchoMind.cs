using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>ECHO without the game: from what <see cref="EchoBot"/> read of the level to the buttons (its inputs, its network, its
/// draws, <see cref="NeuralGuard"/> and <see cref="EchoHands"/>).</summary>
internal sealed class EchoMind
{
    internal const int Held = 6, Inputs = ValueFeatures.Size2 + Held, Outputs = 21, Repeat = 2;
    static readonly int[] Heads = { 3, 3, 2, 2, 2, 9 };

    /// <summary>Trials only (TFBOTS_PREVIEW=echoblind): without <see cref="NeuralGuard"/>, to tell what it is worth.</summary>
    static readonly bool Blind = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("echoblind");

    /// <summary>Trials only (TFBOTS_PREVIEW=echolearned): a network trained again on corrected labels lets go by itself.</summary>
    static readonly bool Learned = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("echolearned");

    readonly NeuralNet net;
    readonly float[][] act;
    /// <summary>What flies, burns and pricks, for <see cref="See"/>.</summary>
    internal readonly List<ValueArrow> Arrows = new();
    internal readonly List<ValueHazard> Bombs = new(), Brambles = new();
    /// <summary>One run of draws for the seat, never started again: a round's begins where the last one's ended. Started anew at each
    /// round's frame 0 it gave the same draws every round, the few that shoot mostly while the archers were still frozen (25/12).</summary>
    Random? draw;
    EchoHands hands;
    SimInput current;

    internal EchoMind(NeuralNet net)
    {
        if (!Fits(net)) throw new ArgumentException($"an Echo network has {Inputs} inputs and {Outputs} outputs");
        this.net = net; act = net.NewActivations();
    }

    internal static bool Fits(NeuralNet net) => net.Inputs == Inputs && net.Outputs == Outputs && net.Repeat == Repeat && !net.OutputSigmoid;

    /// <summary>The network's last inputs.</summary>
    internal float[] Seen => act[0];
    /// <summary>The network's last answers.</summary>
    internal float[] Said => act[^1];

    internal void Reset() { hands = default; current = default; }
    /// <summary>The seat's first decision; later ones change nothing.</summary>
    internal void Begin(int seed) => draw ??= new Random(seed);

    /// <summary>The network's inputs. <paramref name="pickup"/> and <paramref name="foePickup"/>: the arrow on the ground nearest each.</summary>
    internal void See(BotWorld world, in SimArcher me, ArrowKind next, Vector2? pickup, in SimArcher foe, ArrowKind foeNext, Vector2? foePickup)
    {
        var x = act[0].AsSpan();
        const int A = ValueFeatures.ArcherSize2, F = ValueFeatures.Size2;
        ValueFeatures.Archer(x[..A], world, me, 0, pickup != null, pickup ?? default, true, next);
        ValueFeatures.Archer(x.Slice(A, A), world, foe, 0, foePickup != null, foePickup ?? default, true, foeNext);
        ValueFeatures.Pair(x[(2 * A)..F], world, me, foe, Arrows.ToArray(), Bombs.ToArray(), Brambles.ToArray(), true);
        for (int i = 0; i < F; i++) x[i] = Math.Clamp(x[i], -8f, 8f);   // as in training
        x[F] = current.MoveX; x[F + 1] = current.MoveY; x[F + 2] = current.Jump ? 1f : 0f; x[F + 3] = current.Shoot ? 1f : 0f; x[F + 4] = current.DodgeCheck ? 1f : 0f; x[F + 5] = 0f;
    }

    /// <summary>The buttons for the next <see cref="Repeat"/> frames. <paramref name="dodgeAgain"/>: the dodge is pressed anew, though held.</summary>
    internal SimInput Decide(NeuralScene scene, bool aiming, out bool dodgeAgain)
    {
        var b = Pick(net.Forward(act), scene);
        b.DodgeCheck = hands.Dodge(b.DodgeCheck, Repeat, out dodgeAgain);
        b.Shoot = hands.Shoot(b.Shoot, current.Shoot, aiming, Learned ? 1.0 : draw!.NextDouble());
        return current = b;
    }

    SimInput Pick(float[] z, NeuralScene scene)
    {
        Span<int> c = stackalloc int[Heads.Length];
        for (int h = 0, o = 0; h < Heads.Length; o += Heads[h++]) c[h] = Draw(z.AsSpan(o, Heads[h]), draw!.NextDouble());
        var aim = Vector2.Zero;   // drawn above, whatever the guard says: its draws stay the same
        if (c[5] > 0) { double turn = (c[5] - 1) * Math.PI / 4; aim = new Vector2((float)Math.Cos(turn), (float)Math.Sin(turn)); }
        if (!Blind && NeuralGuard.Apply(scene, c, z, 0, Repeat, aim, EchoHands.DodgeHold, hands.DodgeLeft) && c[4] == 1) aim = new Vector2(c[0] - 1, c[1] - 1);
        return new SimInput { MoveX = c[0] - 1, MoveY = c[1] - 1, Jump = c[2] == 1, Shoot = c[3] == 1, DodgeCheck = c[4] == 1, Aim = aim };
    }

    /// <summary>One choice with the softmax's chances, <paramref name="u"/> in [0, 1).</summary>
    internal static int Draw(ReadOnlySpan<float> z, double u)
    {
        float max = float.MinValue;
        foreach (float v in z) max = Math.Max(max, v);
        double sum = 0;
        foreach (float v in z) sum += Math.Exp(v - max);
        u *= sum;
        for (int i = 0; i < z.Length - 1; i++) if ((u -= Math.Exp(z[i] - max)) < 0) return i;
        return z.Length - 1;
    }
}
