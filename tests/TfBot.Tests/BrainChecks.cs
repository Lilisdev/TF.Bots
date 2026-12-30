using System;
using System.Collections.Generic;
using System.Linq;

namespace TfBot.Tests;

/// <summary>The records of docs/tfbot-v2.md, against bytes written by hand here, never against the writer itself.</summary>
static class BrainChecks
{
    static byte[] Hex(string s) => Convert.FromHexString(s.Replace(" ", "").Replace("\n", ""));
    static int I(byte[] b, int at) => BitConverter.ToInt32(b, at);
    static float F(byte[] b, int at) => BitConverter.ToSingle(b, at);

    // docs/tfbot-v2.md's example: from frame 300, right with JUMP; then SHOOT held, aimed up right; think until 320, calm.
    const string Example = "01000000 2c010000 02000000 40010000 00000000  01 00 01 00 ffff 0000  00 00 02 00 e000 0000";

    /// <summary>An exception is a failed check here, not the end of the checks.</summary>
    static bool Read(byte[] memory, uint at, out BrainPlan plan, out string why)
    {
        try { return BrainRecords.TryPlan(memory, at, out plan, out why); }
        catch (Exception e) { plan = default; why = "EXCEPTION " + e.GetType().Name; return true; }
    }

    internal static void Run(Action<bool, string> check)
    {
        var m = BrainRecords.Match(2, 1, 10, 60, 0xfffffffeu, new[] { 0, -1, 1, 0 });
        check(m.Length == 48 && new[] { 1, 2, 3, 1, 10, 60, -2, 0, 0, -1, 1, 0 }.Select((v, k) => I(m, 4 * k) == v).All(x => x), "v2: the match record");

        var to = new byte[BrainRecords.MaxViewBytes]; var tiles = new byte[768]; tiles[0] = 1; tiles[767] = 2;
        var archers = new[] { new BrainArcher(0, -1, 10f, 20f, 1.5f, -3f, BrainState.Dodging, -1, BrainFlags.OnGround | BrainFlags.Shield, 7, new byte[] { 3, 0 }), new BrainArcher(3, 1, float.NaN, 5f, 0f, 0f, BrainState.Dead, 1, 0, 0, null) };
        var arrows = new[] { new BrainArrow(1, 3, 50f, 60f, 5f, 0f, true, 12) };
        var boxes = new[] { new BrainBox(BrainFamily.Danger, 0, 1f, 2f, 3f, 4f, 0.5f, float.PositiveInfinity) };
        int n = BrainRecords.View(to, new BrainMoment(600, 2, BrainRound.Playing, 15f, 0f, true, 3, true), archers, arrows, boxes, tiles);
        check(n == 48 + 2 * 64 + 32 + 32 + 768, $"v2: the view's length ({n})");
        check(I(to, 0) == 1 && I(to, 4) == 600 && I(to, 8) == 2 && I(to, 12) == 1 && F(to, 16) == 15f && F(to, 20) == 0f && I(to, 24) == 3 && I(to, 28) == 2 && I(to, 32) == 1 && I(to, 36) == 1 && I(to, 40) == 768 && I(to, 44) == 3, "v2: the view's header");
        check(I(to, 48) == 0 && I(to, 52) == -1 && F(to, 56) == 10f && F(to, 60) == 20f && F(to, 64) == 1.5f && F(to, 68) == -3f && I(to, 72) == 3 && I(to, 76) == -1 && I(to, 80) == 5 && I(to, 84) == 2 && I(to, 88) == 7
            && to[92] == 3 && to[93] == 0 && to[94] == 255 && to[111] == 255, "v2: an archer, the next arrow first");
        check(I(to, 112) == 3 && F(to, 120) == 0f && to[156] == 255, "v2: a number that is not finite is written as 0");
        check(I(to, 176) == 1 && I(to, 180) == 3 && F(to, 184) == 50f && F(to, 196 - 4) == 5f && I(to, 200) == 1 && I(to, 204) == 12, "v2: an arrow");
        check(I(to, 208) == 7 && F(to, 216) == 1f && F(to, 228) == 4f && F(to, 232) == 0.5f && F(to, 236) == 0f, "v2: a box");
        check(to[240] == 1 && to[1007] == 2, "v2: the tiles, row by row");
        check(BrainRecords.View(to, default, default, default, default, default) == 48 && I(to, 40) == 0, "v2: a view without the tiles");
        int full = BrainRecords.View(to, default, new BrainArcher[20], new BrainArrow[999], new BrainBox[999], tiles);
        check(full == BrainRecords.MaxViewBytes && I(to, 28) == 8 && I(to, 32) == 128 && I(to, 36) == 256, "v2: a crowd is cut at the limits");

        var plan = Hex(Example);
        check(BrainRecords.TryPlan(plan, 0, out var p, out string why) && p.First == 300 && p.ThinkUntil == 320 && !p.Urgent && p.Inputs.Length == 2
            && p.Inputs[0] == new BrainInput(1, 0, BrainButtons.Jump, 65535) && p.Inputs[1] == new BrainInput(0, 0, BrainButtons.Shoot, 224), $"v2: the documentation's plan {why}");
        check(BrainRecords.TryPlan(new byte[100].Concat(plan).ToArray(), 100, out p, out _) && p.First == 300, "v2: a plan anywhere in the memory");
        void Refused(string what, int at, byte v, string reason)
        {
            var b = (byte[])plan.Clone(); b[at] = v;
            bool read = Read(b, 0, out _, out string r); check(!read && r.Contains(reason), $"v2: plan refused: {what} ({(read ? "it was read" : r)})");
        }
        Refused("another version", 0, 2, "version"); Refused("a frame before 0", 7, 255, "first frame"); Refused("no input", 8, 0, "0 inputs"); Refused("fewer than none", 11, 255, "inputs");
        Refused("too many", 8, 121, "121 inputs"); Refused("more than its memory holds", 8, 3, "outside"); Refused("an unknown urgency", 16, 2, "urgency");
        Refused("a move of 2", 20, 2, "input 0"); Refused("a move of -2", 21, 254, "input 0"); Refused("an unknown button", 22, 33, "input 0"); Refused("JUMP again, not held", 30, 8, "input 1");
        Refused("DODGE again, not held", 30, 16, "input 1"); Refused("an aim past the turn", 33, 1, "input 1"); Refused("a reserved byte", 27, 1, "input 0");
        check(!Read(plan, uint.MaxValue, out _, out why) && !Read(plan, 17, out _, out _) && !Read(plan, (uint)plan.Length, out _, out _) && why.Contains("outside"), "v2: a pointer outside the memory");
        // Whatever a brain leaves there, an answer and no exception.
        var rng = new Random(5); bool calm = true;
        for (int k = 0; k < 20000 && calm; k++)
        {
            var b = (byte[])plan.Clone(); for (int c = rng.Next(1, 4); c > 0; c--) b[rng.Next(b.Length)] = (byte)rng.Next(256);
            try { if (BrainRecords.TryPlan(b, (uint)rng.Next(0, 40), out var q, out _)) calm = q.Inputs.All(i => i.MoveX is >= -1 and <= 1 && (int)i.Buttons < 32); } catch (Exception e) { calm = false; Console.WriteLine(e); }
        }
        check(calm, "v2: 20,000 spoilt plans, no exception");
        Playing(check);
    }

    static BrainPlan Plan(int first, params int[] moves) => new(first, moves.Select(v => new BrainInput((sbyte)v, 0, BrainButtons.Dodge | BrainButtons.DodgeAgain, 0)).ToArray(), 0, false);

    static void Playing(Action<bool, string> check)
    {
        string Moves(BrainPlayer p, int from, int to)
        {
            try { return string.Join(" ", Enumerable.Range(from, to - from).Select(f => p.At(f).MoveX)); }
            catch (Exception e) { return e.GetType().Name; }
        }
        var s = new BrainPlayer(2);
        check(s.At(0) == BrainInput.Neutral, "v2: nothing pressed before the first plan");
        s = new BrainPlayer(2); s.Take(Plan(3, 1, -1, 1)); string got = Moves(s, 3, 6); var hold = s.At(6);
        check(got == "1 -1 1" && hold.MoveX == 1 && hold.Buttons == BrainButtons.Dodge && s.At(7) == hold && s.At(8) == BrainInput.Neutral && s.Held == 2 && s.Neutral == 1, "v2: a plan that runs out is held 2 frames, without a new press, then nothing");
        s = new BrainPlayer(6); s.Take(Plan(0, 1, 1, 1, 1)); s.At(0); s.Take(Plan(2, -1, -1)); got = Moves(s, 1, 4);
        check(got == "1 -1 -1", $"v2: the running plan goes on until the new one's first frame ({got})");
        s = new BrainPlayer(6); s.Take(Plan(0, 1, 1, 1, 1, 1, 1)); Moves(s, 0, 4); s.Take(Plan(2, 0, 0, -1, 0)); got = Moves(s, 4, 6);
        check(got == "-1 0", $"v2: a late plan is taken at the frame it is for ({got})");
        s = new BrainPlayer(1); s.Take(Plan(0, 1)); s.At(0); s.At(1); s.At(2); s.Take(Plan(3, 1)); s.At(3);
        check(s.At(4).MoveX == 1 && s.At(5) == BrainInput.Neutral, "v2: each plan is held anew");
        s = new BrainPlayer(6); s.Take(Plan(0, 1, 1, 1)); s.At(5); s.Reset(); check(s.At(0) == BrainInput.Neutral, "v2: a new round keeps nothing");
        bool threw = false; try { s.At(0); } catch (ArgumentException) { threw = true; }
        check(threw, "v2: a frame is played once");
    }
}
