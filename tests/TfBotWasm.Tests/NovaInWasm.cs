using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using TF.Bots.Core;

namespace TfBot;

/// <summary>A whole bot in the host: NOVA in C (nova/nova.c) and in Rust (rust/nova, written with the kit rust/tfbot) over the same made-up matches.
/// The C one must still give the digests of the leaderboard's Nova (recorded when the mod had it), the Rust one the same as the C one.</summary>
static class NovaInWasm
{
    internal static readonly byte[] Wasm = Read("nova.wasm"), Rust = Read("nova-rust.wasm");
    internal const int Matches = 12, Frames = 1500;
    internal static readonly ulong[] Expected = {
        0x08e72cf151d2487dUL, 0xe24ab959ed963dd2UL, 0x923b1580ee9649c2UL, 0x691cf1eefc108a01UL, 0x4789e0552717a69eUL, 0x0a4652fff498882aUL,
        0xb41883153706140cUL, 0x0537f695b9af280bUL, 0x4111f81582728862UL, 0x0d09783c50817f13UL, 0x1283876380b90ed6UL, 0x6df32fd22d657ecaUL,
    };
    static byte[] Read(string name) { using var s = typeof(NovaInWasm).Assembly.GetManifestResourceStream(name)!; using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }

    /// <summary>One match: the digest of its buttons, and the milliseconds of each frame, the view's writing included.</summary>
    static (ulong Digest, string? Over) Play(byte[] wasm, int match, List<double> times, bool counts = true, List<double>? thinking = null, bool nan = true)
    {
        int me = match % 4, foes = 1 + match % 3; var scene = new NovaScenes((ulong)(match + 1) * 7919, foes);
        var teams = new int[4]; for (int s = 0; s < 4; s++) teams[s] = (s - me + 4) % 4 <= foes ? s : -1;
        using var brain = new WasmBrain(wasm, new Dictionary<string, byte[]>(), BrainRecords.Match(me, 0, 3, 60, 7, teams), new WasmLimits(CountsWork: counts, CanonicalNaN: nan));
        var tiles = new byte[BrainRecords.Tiles]; for (int x = 0; x < 32; x++) for (int y = 0; y < 24; y++) tiles[y * 32 + x] = scene.Solid[x, y] ? (byte)1 : (byte)0;
        var archers = new List<BrainArcher>(); var arrows = new List<BrainArrow>(); var boxes = new List<BrainBox>(); ulong h = 0xcbf29ce484222325UL;
        for (int f = 0; f < Frames; f++)
        {
            long from = Stopwatch.GetTimestamp();
            archers.Clear(); arrows.Clear(); boxes.Clear();
            archers.Add(new BrainArcher(me, me, scene.Pos.X, scene.Pos.Y, scene.Speed.X, scene.Speed.Y, scene.DodgeLeft > 0 ? BrainState.Dodging : BrainState.Normal, 1,
                scene.Ground ? BrainFlags.OnGround : 0, scene.DodgeLeft > 0 ? scene.DodgeLeft + 25 : scene.Cooling, new byte[scene.Quiver]));
            for (int e = 0; e < foes; e++)
                archers.Add(new BrainArcher((me + 1 + e) % 4, (me + 1 + e) % 4, scene.Foes[e].X, scene.Foes[e].Y, 0, 0, scene.FoeAlive[e] ? BrainState.Normal : BrainState.Dead, 1, 0, 0, new byte[scene.FoeArmed[e] ? 1 : 0]));
            foreach (var a in scene.Arrows)
                if (a.Flying || a.Lit) arrows.Add(new BrainArrow((int)a.Kind, -1, a.At.X, a.At.Y, a.Speed.X, a.Speed.Y, !a.Flying, a.Lit ? 10 : -1));
                // A box without size: its centre is then the arrow's place to the last bit, which the comparison needs.
                else boxes.Add(new BrainBox(BrainFamily.Arrow, (int)a.Kind, a.At.X, a.At.Y, a.At.X, a.At.Y, 0, 0));
            brain.Observe(to => BrainRecords.View(to, new BrainMoment(f, f / 700, BrainRound.Playing, scene.Miasma, scene.Miasma, scene.Miasma > 0f),
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(archers), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(arrows), System.Runtime.InteropServices.CollectionsMarshal.AsSpan(boxes), f == 0 ? tiles : default));
            long seen = Stopwatch.GetTimestamp();
            bool made = brain.Think(1, out var plan);
            thinking?.Add(Stopwatch.GetElapsedTime(seen).TotalMilliseconds);
            if (!made || plan.First != f || plan.Inputs.Length != 1) return (0, brain.Over ?? "no plan at " + f);
            times.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            var i = plan.Inputs[0]; bool jump = i.Buttons.HasFlag(BrainButtons.Jump), dodge = i.Buttons.HasFlag(BrainButtons.Dodge), shoot = i.Buttons.HasFlag(BrainButtons.Shoot);
            h = NovaScenes.Hash(h, i.MoveX, i.MoveY, jump, dodge, shoot);
            scene.Next(i.MoveX, i.MoveY, jump, dodge, shoot);
        }
        return (h, brain.Over);
    }

    /// <summary>The ways it is timed: the mod's C#, then Rust in the host with what the host does for it (the view written, the work counted or not,
    /// the NaNs made the same or not).</summary>
    static readonly (string Name, bool Counts, bool NaN)[] Hosts = { ("Rust, work counted, NaNs made the same", true, true), ("Rust, work counted", true, false), ("Rust, by time only", false, false) };

    internal static void Run(Action<bool, string> check)
    {
        const int Rounds = 3;
        int c = 0, net = 0; var rustSame = new int[Hosts.Length]; string? over = null;
        // A frame's milliseconds of each match, for C# (index 0) and each host after it; every round plays them all, in an order turned each round,
        // so that a machine loaded for a while slows each alike. The median of each match's rounds, then the mean of the matches.
        var ms = new List<double>[1 + Hosts.Length, Matches];
        for (int k = 0; k < ms.GetLength(0); k++) for (int m = 0; m < Matches; m++) ms[k, m] = new();
        for (int round = 0; round < Rounds; round++)
            for (int m = 0; m < Matches; m++)
            {
                var (hc, oc) = Play(Wasm, m, new List<double>()); over ??= oc;
                if (round == 0 && hc == Expected[m]) c++;
                for (int n = 0; n < ms.GetLength(0); n++)
                {
                    int k = (n + round + m) % ms.GetLength(0);
                    if (k == 0)
                    {
                        var t = Stopwatch.StartNew(); var (hn, _, _, _) = NovaChecks.Play(m); ms[0, m].Add(t.Elapsed.TotalMilliseconds / Frames);
                        if (round == 0 && hn == Expected[m]) net++;
                        continue;
                    }
                    var times = new List<double>(); var (hr, or) = Play(Rust, m, times, Hosts[k - 1].Counts, null, Hosts[k - 1].NaN); over ??= or;
                    ms[k, m].Add(Mean(times));
                    if (round == 0 && hr == hc) rustSame[k - 1]++;
                }
            }
        check(net == Matches, $"NOVA in C# (src/TfBotEngine/Nova.cs, the one the mod plays) decides {net} of {Matches} matches as the leaderboard's Nova");
        check(c == Matches, $"NOVA in C decides {c} of {Matches} matches as the leaderboard's Nova");
        for (int k = 0; k < Hosts.Length; k++) check(rustSame[k] == Matches && over == null, $"NOVA in Rust ({Hosts[k].Name}) decides {rustSame[k]} of {Matches} matches as NOVA in C ({over ?? "never stopped"})");
        double Frame(int k) { double sum = 0; for (int m = 0; m < Matches; m++) { var l = ms[k, m]; l.Sort(); sum += l[l.Count / 2]; } return sum / Matches; }
        double cs = Frame(0);
        Console.WriteLine(FormattableString.Invariant($"NOVA a frame, {Rounds} rounds in turn, medians: C# in .NET {cs:0.000} ms") + string.Concat(Hosts.Select((h, k) => FormattableString.Invariant($"; {h.Name} {Frame(k + 1):0.000} ms, {cs / Frame(k + 1):0.00} times as fast"))) + $". Module {Rust.Length} bytes. This machine, not a phone");
    }

    static double Mean(List<double> t) { double sum = 0; foreach (double v in t) sum += v; return t.Count == 0 ? 0 : sum / t.Count; }
    static double Worst(List<double> t) { double w = 0; foreach (double v in t) w = Math.Max(w, v); return w; }
}
