using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using TF.Bots.Core;
using TfBot;
using TfMatch;

namespace TfBots.Training;

internal static class Program
{
    /// <summary>One match in five only judges. Drawn from its id and nothing else: it stays on its side in every later training.</summary>
    internal static bool Judges(TfMatchFile m) => SHA256.HashData(Encoding.ASCII.GetBytes(m.Id.ToString("N")))[0] % 5 == 0;

    static int Main(string[] args)
    {
        string? Value(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (args.Length > 0 && args[0] == "look") return Look.Run(args[1..]);
        if (Value("--bot") is not { } botPath || Value("--matches") is not { } folder || Value("--out") is not { } to)
        {
            Console.Error.WriteLine("usage: Training --bot PUBLISHED.tfbot --matches DIR --out CANDIDATE.tfbot [--version 2a] [--epochs 20] [--least 50] [--rate 0.0001] [--horizon 60]\n  exit 0: a candidate to try in duels; 1: nothing better was found; 2: not enough matches");
            return 3;
        }
        var bot = TfBotReader.Read(botPath);
        if (bot.Brain.Kind != TfBotReader.SearchKind || bot.Brain.ValueNet is not { } value) { Console.Error.WriteLine("this bot has no value network to train"); return 3; }
        int least = int.Parse(Value("--least") ?? "50"), epochs = int.Parse(Value("--epochs") ?? "20");
        float rate = float.Parse(Value("--rate") ?? "0.0001", System.Globalization.CultureInfo.InvariantCulture);
        int horizon = int.Parse(Value("--horizon") ?? $"{Examples.Horizon}");
        if (horizon < TfMatchFile.Every) { Console.Error.WriteLine($"--horizon: {TfMatchFile.Every} updates at least"); return 3; }
        var net = NeuralNet.Read(new MemoryStream(bot.FileBytes[value.File]));
        if (net.Outputs != 2 || ValueLayout.Of(net.Inputs) is not { } layout) { Console.Error.WriteLine("this bot's network is of another kind"); return 3; }

        var learn = new List<Example>(); var judge = new List<Example>(); int matches = 0, judges = 0, broken = 0;
        foreach (var f in Directory.EnumerateFiles(folder, "*.tfmatch", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            TfMatchFile m; try { m = TfMatchFile.Read(TfMatchFile.Open(File.ReadAllBytes(f))); } catch (TfMatchException) { broken++; continue; }
            int before = learn.Count + judge.Count; bool side = Judges(m); (side ? judge : learn).AddRange(Examples.Of(m, layout, horizon));
            if (learn.Count + judge.Count > before) { matches++; if (side) judges++; }
        }
        Console.WriteLine($"{matches} matches of two archers ({judges} only judge, {broken} unreadable): {learn.Count} examples to learn from, {judge.Count} to judge with, {horizon} updates ahead");
        if (matches < least || judges < 5) { Console.WriteLine($"not enough: {least} matches are needed, 5 of them to judge"); return 2; }

        double start = Trainer.Loss(net, judge), best = start; NeuralNet? found = null; int stale = 0;
        Console.WriteLine($"published network: {start:0.00000} on the judging matches");
        var trainer = new Trainer(net, rate); var rng = new Random(1);
        for (int e = 1; e <= epochs && stale < 4; e++)
        {
            trainer.Epoch(learn, rng); var now = trainer.Net; double loss = Trainer.Loss(now, judge);
            Console.WriteLine($"pass {e}: {loss:0.00000}");
            if (loss < best) { best = loss; found = now; stale = 0; } else stale++;
        }
        if (found == null || best > start * 0.995) { Console.WriteLine("nothing better: no candidate"); return 1; }

        var bytes = new MemoryStream(); found.Write(bytes);
        var files = new Dictionary<string, byte[]>(bot.FileBytes) { [value.File] = bytes.ToArray() };
        var manifest = TfBotWriter.ManifestOf(bot); manifest["version"] = Value("--version") ?? Convert.ToHexStringLower(SHA256.HashData(files[value.File]))[..6];
        TfBotWriter.WriteAtomic(to, TfBotWriter.Pack(manifest, files));
        Console.WriteLine($"candidate written: {start:0.00000} to {best:0.00000}. It is published only if it wins its duel (training/improve.py)");
        return 0;
    }
}
