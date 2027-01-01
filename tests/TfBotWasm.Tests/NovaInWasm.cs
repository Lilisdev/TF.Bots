using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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
    static (ulong Digest, string? Over) Play(byte[] wasm, int match, List<double> times)
    {
        int me = match % 4, foes = 1 + match % 3; var scene = new NovaScenes((ulong)(match + 1) * 7919, foes);
        var teams = new int[4]; for (int s = 0; s < 4; s++) teams[s] = (s - me + 4) % 4 <= foes ? s : -1;
        using var brain = new WasmBrain(wasm, new Dictionary<string, byte[]>(), BrainRecords.Match(me, 0, 3, 60, 7, teams));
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
        int c = 0, same = 0; string? over = null; var inC = new List<double>(); var inRust = new List<double>();
        for (int m = 0; m < Matches; m++)
        {
            var (hc, oc) = Play(Wasm, m, inC); var (hr, or) = Play(Rust, m, inRust); over ??= oc ?? or;
            if (hc == Expected[m]) c++;
            if (hr == hc) same++;
        }
        check(c == Matches, $"NOVA in C decides {c} of {Matches} matches as the leaderboard's Nova");
        check(same == Matches && over == null, $"NOVA in Rust decides {same} of {Matches} matches as NOVA in C ({over ?? "never stopped"})");
        Console.WriteLine(FormattableString.Invariant($"NOVA a frame in the host: C {Mean(inC):0.000} ms ({Wasm.Length} bytes), Rust {Mean(inRust):0.000} ms ({Rust.Length} bytes), worst {Worst(inC):0.0} and {Worst(inRust):0.0}. This machine, not a phone"));
    }

    static double Mean(List<double> t) { double sum = 0; foreach (double v in t) sum += v; return t.Count == 0 ? 0 : sum / t.Count; }
    static double Worst(List<double> t) { double w = 0; foreach (double v in t) w = Math.Max(w, v); return w; }
}
