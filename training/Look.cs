using TF.Bots.Core;
using TfBot;
using TfMatch;

namespace TfBots.Training;

/// <summary>Tells how well networks foresee the judging matches, folder by folder and for several horizons. It trains and writes nothing.
/// usage: Training look A.tfbot B.tfbot ... --matches DIR DIR ...</summary>
internal static class Look
{
    static readonly int[] Horizons = [60, 120, 240];

    internal static int Run(string[] args)
    {
        int cut = Array.IndexOf(args, "--matches");
        if (cut < 1 || cut == args.Length - 1) { Console.Error.WriteLine("usage: Training look A.tfbot B.tfbot ... --matches DIR DIR ..."); return 3; }
        var nets = new List<(string Name, NeuralNet Net, ValueLayout Layout)>();
        foreach (var path in args[..cut])
        {
            var bot = TfBotReader.Read(path);
            if (bot.Brain.ValueNet is not { } v) { Console.Error.WriteLine($"{path} has no value network"); return 3; }
            var net = NeuralNet.Read(new MemoryStream(bot.FileBytes[v.File]));
            if (net.Outputs != 2 || ValueLayout.Of(net.Inputs) is not { } layout) { Console.Error.WriteLine($"{path}: a network of another kind"); return 3; }
            nets.Add((Path.GetFileNameWithoutExtension(path), net, layout));
        }
        if (nets.Any(n => n.Layout != nets[0].Layout)) { Console.Error.WriteLine("these networks do not see the same things"); return 3; }
        foreach (var folder in args[(cut + 1)..])
        {
            var matches = new List<TfMatchFile>();
            foreach (var f in Directory.EnumerateFiles(folder, "*.tfmatch", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                try { var m = TfMatchFile.Read(TfMatchFile.Open(File.ReadAllBytes(f))); if (Program.Judges(m)) matches.Add(m); } catch (TfMatchException) { }
            foreach (int h in Horizons)
            {
                var data = matches.SelectMany(m => Examples.Of(m, nets[0].Layout, h)).ToList();
                if (data.Count == 0) { Console.WriteLine($"{folder}, {h} updates: nothing to judge with"); continue; }
                Console.WriteLine($"{folder}, {h} updates: {matches.Count} matches, {data.Count} examples, a death in {data.Average(e => Math.Max(e.EnemyDies, e.IDie)):0.0 %}");
                foreach (var (name, net, _) in nets) Console.WriteLine($"  {name}: error {Trainer.Loss(net, data):0.00000}, tells who dies {Order(net, data):0.0000}, values spread {Spread(Values(net, data)):0.0000}");
            }
        }
        return 0;
    }

    /// <summary>The chance that a moment before the enemy's death gets a higher value (first output less the second, as the search uses it) than one before
    /// the archer's own: 0.5 is a guess, 1 is always right. Unlike the error, it does not depend on how often somebody dies.</summary>
    internal static double Order(NeuralNet net, IReadOnlyList<Example> data) => Order(data.Where(e => e.EnemyDies != e.IDie).Select(e =>
    {
        var act = net.NewActivations(); e.X.CopyTo(act[0], 0); var o = net.Forward(act); return (o[0] - o[1], e.EnemyDies > 0.5f);
    }));

    static IEnumerable<float> Values(NeuralNet net, IEnumerable<Example> data) => data.Select(e => { var act = net.NewActivations(); e.X.CopyTo(act[0], 0); var o = net.Forward(act); return o[0] - o[1]; });

    /// <summary>The standard deviation of the values. The search multiplies them by a fixed scale: a network whose values lie closer together weighs less in its choices.</summary>
    internal static double Spread(IEnumerable<float> values)
    {
        var all = values.Select(v => (double)v).ToArray(); double mean = all.Average(); return Math.Sqrt(all.Average(v => (v - mean) * (v - mean)));
    }

    internal static double Order(IEnumerable<(float Value, bool Wins)> told)
    {
        var all = told.OrderBy(t => t.Value).ToArray(); double wins = all.Count(t => t.Wins), losses = all.Length - wins, ranks = 0;
        if (wins == 0 || losses == 0) return double.NaN;
        for (int i = 0; i < all.Length;)
        {
            int j = i; while (j < all.Length && all[j].Value == all[i].Value) j++;
            // Equal values share their ranks: a tie counts for half.
            for (int k = i; k < j; k++) if (all[k].Wins) ranks += (i + 1 + j) / 2.0;
            i = j;
        }
        return (ranks - wins * (wins + 1) / 2) / (wins * losses);
    }
}
