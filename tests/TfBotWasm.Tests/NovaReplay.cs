using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace TfBot;

/// <summary>NOVA in C over the views the mod wrote during real matches (TFBOTS_VIEWS): it must press what the mod's NOVA pressed there, frame for frame.
/// A match is followed until the mod's NOVA sees one of the level's dangers: it knows where they go, which a view does not say, so the two part there.
/// Usage: TfBotWasm.Tests replay DIR. Exit 0: every frame compared is the same, and there are some.</summary>
static class NovaReplay
{
    internal static int Run(string folder)
    {
        int files = 0, frames = 0, left = 0, wrong = 0, shots = 0, blocked = 0; var seen = new SortedDictionary<int, int>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.views").Order(StringComparer.Ordinal))
        {
            var b = File.ReadAllBytes(path); int at = 8 + BrainRecords.MatchBytes;
            if (b.Length < at || !b.AsSpan(0, 8).SequenceEqual("TFBVIEW1"u8)) { Console.WriteLine($"{Path.GetFileName(path)}: not views"); wrong++; continue; }
            files++; bool on = true;
            using var brain = new WasmBrain(NovaInWasm.Wasm, new Dictionary<string, byte[]>(), b[8..at]);
            // The game may have been closed in the middle of the last frame's writing.
            for (int f = 0; at + 4 <= b.Length; f++)
            {
                int n = BinaryPrimitives.ReadInt32LittleEndian(b.AsSpan(at)); if (n < BrainRecords.ViewHeader || at + 4 + n + 6 > b.Length) break;
                int from = at + 4; at = from + n + 6; int end = from + n;
                bool moving = Boxes(b.AsSpan(from, n), seen);
                if (!on || b[end + 5] != 0) { on = false; left++; continue; }
                brain.Observe(to => { b.AsSpan(from, n).CopyTo(to); return n; });
                string got = brain.Think(1, out var plan) && plan.First == f && plan.Inputs.Length == 1 ? Told(plan.Inputs[0]) : $"no plan ({brain.Over})";
                string want = $"{(sbyte)b[end]},{(sbyte)b[end + 1]} {b[end + 2]}{b[end + 3]}{b[end + 4]}";
                frames++; if (b[end + 4] != 0) shots++; if (moving) blocked++;
                if (got == want) continue;
                Console.WriteLine($"{Path.GetFileName(path)}: frame {f}, {got} instead of {want}"); wrong++; break;
            }
        }
        Console.WriteLine($"{files} matches, {frames} frames compared ({blocked} with a block besides the tiles, {shots} shots), {left} left out after a danger, {wrong} matches apart");
        Console.WriteLine("boxes seen: " + string.Join(", ", seen.Select(s => $"{(BrainFamily)s.Key} {s.Value}")));
        return wrong == 0 && frames > 0 ? 0 : 1;
    }

    static string Told(BrainInput i) => $"{i.MoveX},{i.MoveY} {(i.Buttons.HasFlag(BrainButtons.Jump) ? 1 : 0)}{(i.Buttons.HasFlag(BrainButtons.Dodge) ? 1 : 0)}{(i.Buttons.HasFlag(BrainButtons.Shoot) ? 1 : 0)}";

    /// <summary>Counts a view's boxes by family; true with a block or a jump pad.</summary>
    static bool Boxes(ReadOnlySpan<byte> view, SortedDictionary<int, int> seen)
    {
        static int I(ReadOnlySpan<byte> v, int k) => BinaryPrimitives.ReadInt32LittleEndian(v[k..]);
        int at = BrainRecords.ViewHeader + I(view, 28) * BrainRecords.ArcherBytes + I(view, 32) * BrainRecords.ArrowBytes; bool block = false;
        for (int k = 0; k < I(view, 36); k++, at += BrainRecords.BoxBytes) { int family = I(view, at); seen[family] = seen.GetValueOrDefault(family) + 1; block |= family is 1 or 3; }
        return block;
    }
}
