using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using TF.Bots.Core;
using TfBot.Tests;

namespace TfBot;

/// <summary>A whole bot in the host: NOVA in C (nova/nova.c) over the made-up matches of tests/TfBot.Tests, whose digests are the leaderboard's Nova's.</summary>
static class NovaInWasm
{
    internal static readonly byte[] Wasm = Read("nova.wasm");
    static byte[] Read(string name) { using var s = typeof(NovaInWasm).Assembly.GetManifestResourceStream(name)!; using var m = new MemoryStream(); s.CopyTo(m); return m.ToArray(); }

    /// <summary>One match: the digest of its buttons, and the milliseconds of each frame, the view's writing included.</summary>
    static (ulong Digest, string? Over) Play(int match, List<double> times)
    {
        int me = match % 4, foes = 1 + match % 3; var scene = new NovaScenes((ulong)(match + 1) * 7919, foes);
        var teams = new int[4]; for (int s = 0; s < 4; s++) teams[s] = (s - me + 4) % 4 <= foes ? s : -1;
        using var brain = new WasmBrain(Wasm, new Dictionary<string, byte[]>(), BrainRecords.Match(me, 0, 3, 60, 7, teams));
        var tiles = new byte[BrainRecords.Tiles]; for (int x = 0; x < 32; x++) for (int y = 0; y < 24; y++) tiles[y * 32 + x] = scene.Solid[x, y] ? (byte)1 : (byte)0;
        var archers = new List<BrainArcher>(); var arrows = new List<BrainArrow>(); var boxes = new List<BrainBox>(); ulong h = 0xcbf29ce484222325UL;
        for (int f = 0; f < NovaChecks.Frames; f++)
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
            if (!brain.Think(1, out var plan) || plan.First != f || plan.Inputs.Length != 1) return (0, brain.Over ?? "no plan at " + f);
            times.Add(Stopwatch.GetElapsedTime(from).TotalMilliseconds);
            var i = plan.Inputs[0]; bool jump = i.Buttons.HasFlag(BrainButtons.Jump), dodge = i.Buttons.HasFlag(BrainButtons.Dodge), shoot = i.Buttons.HasFlag(BrainButtons.Shoot);
            h = NovaScenes.Hash(h, i.MoveX, i.MoveY, jump, dodge, shoot);
            scene.Next(i.MoveX, i.MoveY, jump, dodge, shoot);
        }
        return (h, brain.Over);
    }

    internal static void Run(Action<bool, string> check)
    {
        int same = 0; string? over = null; var wasm = new List<double>(); var net = new List<double>();
        for (int m = 0; m < NovaChecks.Matches; m++)
        {
            var (h, o) = Play(m, wasm); over ??= o; if (h == NovaChecks.Expected[m]) same++;
            // The same frames by the mod's code, in turn: a loaded machine slows both.
            var t = Stopwatch.StartNew(); NovaChecks.Play(m); net.Add(t.Elapsed.TotalMilliseconds / NovaChecks.Frames);
        }
        check(same == NovaChecks.Matches && over == null, $"a whole bot: NOVA in WebAssembly decides {same} of {NovaChecks.Matches} matches as the leaderboard's Nova ({over ?? "never stopped"})");
        double sum = 0; foreach (double t in wasm) sum += t; double each = 0; foreach (double t in net) each += t;
        wasm.Sort();
        Console.WriteLine(FormattableString.Invariant($"NOVA a frame: {sum / wasm.Count:0.000} ms in the host (99 % under {wasm[wasm.Count * 99 / 100]:0.000}, worst {wasm[^1]:0.0}), {each / net.Count:0.000} ms in .NET; {Wasm.Length} bytes. This machine, not a phone"));
    }
}
