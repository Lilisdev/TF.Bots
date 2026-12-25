using TF.Bots.Core;

namespace TfBots.Training;

/// <summary>Goes on training a value network (ReLU, two sigmoid outputs) from where it is: Adam on the cross-entropy, a pull back to the
/// first weights so that a few matches cannot make it forget what it knows. The same data and seed give the same network.</summary>
internal sealed class Trainer(NeuralNet start, float rate = 1e-4f, float pull = 1e-3f)
{
    readonly float[] p = (float[])start.P.Clone(), first = start.P, m1 = new float[start.P.Length], m2 = new float[start.P.Length]; int step;
    internal NeuralNet Net => new(start.Sizes, (float[])p.Clone(), start.Repeat, null, false, start.HiddenRelu, start.OutputSigmoid);

    internal static double Loss(NeuralNet net, IReadOnlyList<Example> data)
    {
        double sum = 0; var gate = new object();
        Parallel.For(0, data.Count, new ParallelOptions { MaxDegreeOfParallelism = 2 }, () => (net.NewActivations(), 0.0), (i, _, s) =>
        {
            data[i].X.CopyTo(s.Item1[0], 0); var o = net.Forward(s.Item1);
            return (s.Item1, s.Item2 + Cost(o[0], data[i].EnemyDies) + Cost(o[1], data[i].IDie));
        }, s => { lock (gate) sum += s.Item2; });
        return sum / Math.Max(1, data.Count) / 2;
    }
    static double Cost(float o, float y) => -Math.Log(Math.Clamp(y > 0.5f ? o : 1f - o, 1e-7f, 1f));

    /// <summary>The gradient of one example's cost, added into <paramref name="g"/>.</summary>
    internal void Gradient(in Example e, float[] g, float[][] act, float[][] delta)
    {
        var net = new NeuralNet(start.Sizes, p, start.Repeat, null, false, start.HiddenRelu, start.OutputSigmoid); Gradient(net, e, g, act, delta);
    }
    static void Gradient(NeuralNet net, in Example e, float[] g, float[][] act, float[][] delta)
    {
        e.X.CopyTo(act[0], 0); var o = net.Forward(act); int last = net.Layers;
        // Cross-entropy through a sigmoid: output less target.
        delta[last][0] = o[0] - e.EnemyDies; delta[last][1] = o[1] - e.IDie;
        for (int l = last - 1; l >= 0; l--)
        {
            int nin = net.Sizes[l], nout = net.Sizes[l + 1], w = net.WeightOffset(l), b = net.BiasOffset(l);
            var input = act[l]; var d = delta[l + 1]; var back = delta[l]; Array.Clear(back);
            for (int j = 0; j < nout; j++, w += nin)
            {
                float dj = d[j]; if (dj == 0f) continue;
                g[b + j] += dj;
                for (int i = 0; i < nin; i++) { g[w + i] += dj * input[i]; back[i] += dj * net.P[w + i]; }
            }
            if (l > 0) for (int i = 0; i < nin; i++) if (input[i] <= 0f) back[i] = 0f;
        }
    }

    internal void Epoch(IReadOnlyList<Example> data, Random rng, int batch = 256)
    {
        var order = Enumerable.Range(0, data.Count).ToArray(); rng.Shuffle(order);
        var net = new NeuralNet(start.Sizes, p, start.Repeat, null, false, start.HiddenRelu, start.OutputSigmoid);
        // Two halves of each batch, always added in the same order.
        var g = new[] { new float[p.Length], new float[p.Length] }; var act = new[] { net.NewActivations(), net.NewActivations() }; var delta = new[] { net.NewActivations(), net.NewActivations() };
        for (int at = 0; at < order.Length; at += batch)
        {
            int n = Math.Min(batch, order.Length - at), from = at;
            Parallel.For(0, 2, half => { Array.Clear(g[half]); for (int k = half * n / 2; k < (half + 1) * n / 2; k++) Gradient(net, data[order[from + k]], g[half], act[half], delta[half]); });
            step++; float c1 = 1f - MathF.Pow(0.9f, step), c2 = 1f - MathF.Pow(0.999f, step);
            for (int i = 0; i < p.Length; i++)
            {
                float d = (g[0][i] + g[1][i]) / n + pull * (p[i] - first[i]);
                m1[i] = 0.9f * m1[i] + 0.1f * d; m2[i] = 0.999f * m2[i] + 0.001f * d * d;
                p[i] -= rate * (m1[i] / c1) / (MathF.Sqrt(m2[i] / c2) + 1e-8f);
            }
        }
    }
}
