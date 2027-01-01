using System;
using System.IO;
using System.Linq;
using TfBot;

namespace TfBot.Tests;

/// <summary>A network that mutates from match to match (docs/tfbot.md, "Mutating a network"), seen by what it gives to play and what its file holds.</summary>
static class MutateChecks
{
    public static void Run(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "tfbot-mutate-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var placed = TfBotReader.Read(Shipped()); byte[] first = placed.FileBytes[placed.Brain.PolicyNet!];
            byte[] Net(TfBotFile f) => f.FileBytes[f.Brain.PolicyNet!];
            TfBotMutate Open(string name) => TfBotMutate.Open(TfBotLive.Open(placed, Path.Combine(root, name)));

            var good = Open("good"); byte[] with = good.NetForNextGame();
            check(good.NextIsTrial && !with.AsSpan().SequenceEqual(first) && with.Length == first.Length && ReferenceEquals(with, good.NetForNextGame()), "mutate: the first match plays a changed network, the same until the match is told");
            check(TfBotReader.ReadNetHeader(with).Sizes.SequenceEqual(TfBotReader.ReadNetHeader(first).Sizes), "mutate: of the same shape");
            good.Report(0.5);
            check(!good.NextIsTrial && good.NetForNextGame().AsSpan().SequenceEqual(first) && Net(good.Live.Current).AsSpan().SequenceEqual(first), "mutate: the next one plays the network as it was, which the file still holds");
            // The game closed and opened between two matches: the same try goes on.
            good = Open("good"); check(good.How == "restored" && !good.NextIsTrial, "mutate: a restart loses nothing");
            good.Report(0.45); good = Open("good");
            check(good.NetForNextGame().AsSpan().SequenceEqual(with), "mutate: the same try after a restart, to the byte");
            for (int i = 0; i < 4; i++) good.Report(good.NextIsTrial ? 0.5 : 0.45);
            check(good.Step == 1 && good.Carried is [{ Gain: > 0.04 and < 0.06, Great: false }] && Net(good.Live.Current).AsSpan().SequenceEqual(with), "mutate: better in three matches a side, it is the network from now on");
            check(good.Live.Current.Lineage is { Generation: 6, Games: 6 } && Open("good").Carried.SequenceEqual(good.Carried), "mutate: six matches, six generations, and its mutation is remembered");

            var bad = Open("bad"); for (int i = 0; i < 6; i++) bad.Report(bad.NextIsTrial ? 0.1 : 0.5);
            check(bad.Carried.Count == 0 && bad.Forgotten is [{ Gain: < -0.3 }] && Net(bad.Live.Current).AsSpan().SequenceEqual(first), "mutate: worse, the network is as before, and what it tried is remembered");

            var great = Open("great"); for (int i = 0; i < 6; i++) great.Report(great.NextIsTrial ? 0.8 : 0.4);
            check(great.Step == 0 && great.Carried.Count == 0, "mutate: a great gain is not believed at once");
            for (int i = 0; i < 6; i++) great.Report(great.NextIsTrial ? 0.8 : 0.4);
            check(great.Carried is [{ Great: true }], "mutate: seen twice, it is great");
            for (int i = 0; i < 600; i++) great.Report(great.NextIsTrial ? 0.5 : 0.5);
            check(great.Carried[0].Great && great.Step > 90 && great.Forgotten.Count > 20 && Open("great").How == "restored", "mutate: a hundred tries later the great one is still there, others were forgotten, and the file reads back");

            // Its points against the others' (1/1): a team mate's are its own.
            check(TfBotMutate.Points([(true, 0, 5), (false, 0, 5), (false, 1, 0), (false, 1, 0)]) == (5, 0) && TfBotMutate.Points([(true, 0, 3), (false, 1, 5), (false, 2, 1)]) == (3, 5), "mutate: in teams, a side's points count once");
            // The same bot in a new file: with the same network it goes on, with another it starts again; the former line is kept in both.
            string went = Path.Combine(root, "good"); var learned = good.Live.Current;
            TfBotFile Another(Action<System.Text.Json.Nodes.JsonObject> change, byte[]? net = null)
            {
                var m = TfBotWriter.ManifestOf(placed); change(m); var files = placed.FileBytes.ToDictionary(f => f.Key, f => f.Value); if (net != null) files[placed.Brain.PolicyNet!] = net;
                return TfBotReader.Read(TfBotWriter.Pack(m, files));
            }
            var redrawn = Another(m => m["version"] = "p99"); var next = TfBotMutate.Open(TfBotLive.Open(redrawn, went));
            check(next.How == "restored" && next.Live.Current.Version == "p99" && next.Carried.SequenceEqual(good.Carried) && Net(next.Live.Current).AsSpan().SequenceEqual(Net(learned)) && Directory.GetDirectories(Path.Combine(went, placed.Id), "retired-*").Length == 1, "mutate: a new file of the same network keeps what was learned");
            check(TfBotMutate.Open(TfBotLive.Open(redrawn, went)).How == "restored" && TfBotLive.Open(redrawn, went).How == "live", "mutate: and goes on the next time");
            byte[] other = (byte[])first.Clone(); TfBotMutate.Apply(other, 5);
            check(TfBotMutate.Open(TfBotLive.Open(Another(m => m["version"] = "p98", other), went)) is { How: "new", Step: 0 }, "mutate: a file of another network starts again");
            // What it learned is there but its list is not: set aside, never built upon.
            var lost = Open("lost"); for (int i = 0; i < 6; i++) lost.Report(lost.NextIsTrial ? 0.55 : 0.5);
            lost.Live.Save(new System.Collections.Generic.Dictionary<string, byte[]> { [TfBotLearn.StateEntry] = "{}"u8.ToArray() }, 0);
            var again = Open("lost");
            check(again.Carried.Count == 0 && Net(again.Live.Current).AsSpan().SequenceEqual(first) && Directory.GetDirectories(Path.Combine(root, "lost", placed.Id), "unusable-*").Length == 1, "mutate: a network nobody can make again is set aside");
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    static byte[] Shipped()
    {
        string at = AppContext.BaseDirectory; while (!File.Exists(Path.Combine(at, "hyperfold-bots", "bots", "protean.tfbot"))) at = Path.GetDirectoryName(at) ?? throw new FileNotFoundException("protean.tfbot");
        return File.ReadAllBytes(Path.Combine(at, "hyperfold-bots", "bots", "protean.tfbot"));
    }
}
