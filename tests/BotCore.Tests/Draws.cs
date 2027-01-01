using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>Drawn plans to compare two cores with, or two ways of the same: every kind of arrow, whatever its flight's state, dangers,
/// blocks and platforms that move, floors, miasma, brambles, blasts, one to three enemies, a teammate, each shipped search bot in turn.
/// A plan's sum covers what is decided and everything it was decided from: each score, each run, the work counted.</summary>
internal static class Draws
{
    /// <summary>draws PLANS SEED [EACH]: a line every EACH plans (default 250), then one for all.</summary>
    internal static int Go(string[] args)
    {
        int plans = int.Parse(args[1]), seed = int.Parse(args[2]), each = args.Length > 3 ? int.Parse(args[3]) : 250;
        var searches = Searches(); ulong all = Start, some = Start; int turned = 0;
        for (int n = 0; n < plans; n++)
        {
            ulong sum = Plan(searches[n % searches.Length], seed + n, out bool turns);
            if (turns) turned++;
            all = Add(all, sum); some = Add(some, sum);
            if ((n + 1) % each == 0) { Console.WriteLine($"draws {n + 1 - each}..{n}: {some:x16}"); some = Start; }
        }
        Console.WriteLine($"draws seed {seed}: {plans} plans, {turned} with arrows that home, sum {all:x16}");
        return 0;
    }

    /// <summary>Every shipped search bot, then Lili's Search with ORACLE's weights and every special arrow.</summary>
    internal static BotSearch[] Searches() => Searching().Select(b => Search(b, false)).Append(Search(Searching().First(b => b.Name == "ORACLE"), true)).ToArray();

    internal static TfBot.TfBotFile[] Searching() => Shipped().Where(b => b.Brain.Kind == TfBot.TfBotReader.SearchKind).ToArray();

    internal static List<TfBot.TfBotFile> Shipped()
    {
        var read = new List<TfBot.TfBotFile>(); var a = typeof(Draws).Assembly;
        foreach (var n in a.GetManifestResourceNames().Where(n => n.EndsWith(".tfbot")).Order(StringComparer.Ordinal)) { using var from = a.GetManifestResourceStream(n)!; using var to = new System.IO.MemoryStream(); from.CopyTo(to); read.Add(TfBot.TfBotReader.Read(to.ToArray(), n)); }
        return read;
    }

    /// <summary>The search of a shipped file, as the mod registers it; <paramref name="all"/>: with every special arrow it could be asked to predict.</summary>
    internal static BotSearch Search(TfBot.TfBotFile bot, bool all)
    {
        var s = new BotSearch { PlansFromNow = true }; var net = bot.Brain.ValueNet;
        BotSearchSetup.From(new TF.Bots.SearchBotSpec {
            Params = bot.Brain.Params, ValueNet = net != null ? bot.FileBytes[net.File] : null, ValueWeight = net?.Weight ?? 0f, ValueScale = net?.Scale ?? 1f, ValueTopK = net?.TopK ?? 0,
            ValueIncremental = net?.Incremental ?? false, Walls = bot.Brain.Models?.Walls, Blasts = bot.Brain.Models?.Blasts, Specials = bot.Brain.Models?.Specials }).Apply(s);
        if (all) foreach (var k in Enum.GetValues<ArrowKind>()) if (k != ArrowKind.Normal) s.ModelsSpecials |= BotSearch.SpecialBit(k);
        return s;
    }

    const ulong Start = 14695981039346656037UL;
    static ulong Add(ulong sum, ulong v) => (sum ^ v) * 1099511628211UL;
    static ulong Add(ulong sum, float v) => Add(sum, (uint)BitConverter.SingleToInt32Bits(v));
    static ulong Add(ulong sum, Vector2 v) => Add(Add(sum, v.X), v.Y);

    static Vector2 Inside(BotWorld w, Random rng)
    {
        var p = default(Vector2);
        for (int n = 0; n < 50; n++) { p = new Vector2(rng.Next(320) + (float)rng.NextDouble(), rng.Next(10, 230) + (float)rng.NextDouble()); if (!w.SolidBox(p.X - 4f, p.Y - 6f, p.X + 4f, p.Y + 8f)) break; }
        return p;
    }

    static SimArcher Archer(BotWorld w, Random rng)
    {
        var a = new SimArcher
        {
            Pos = Inside(w, rng), Speed = new Vector2(rng.Next(-20, 21) * 0.1f, rng.Next(-32, 29) * 0.1f), Facing = rng.Next(2) * 2 - 1, Arrows = rng.Next(5), Grace = rng.Next(7),
            CanVarJump = rng.Next(2) == 0, Aiming = rng.Next(8) == 0, Slip = rng.Next(8) == 0 ? 0.5f : 0f, Boots = rng.Next(6) == 0, Wings = rng.Next(6) == 0, JumpBuffer = rng.Next(5) == 0 ? 3 : 0,
        };
        if (a.Wings && rng.Next(2) == 0) a.Flap = 0.7f;
        if (rng.Next(6) == 0) { a.Dodging = a.DodgeCooldown = true; a.DodgeEnd = rng.Next(20); a.DodgeStall = rng.Next(6); a.Held = rng.Next(3) == 0 ? rng.Next(10) : 0; }
        else if (rng.Next(4) == 0) { a.DodgeCooldown = true; a.CooldownLeft = 1 + rng.Next(25); }
        if (rng.Next(12) == 0) { BotSim.Cage(ref a); a.CageLeft = 1 + rng.Next(120); }
        a.OnGround = BotSim.Grounded(w, a.Pos); if (a.OnGround) a.Speed.Y = 0f;
        return a;
    }

    /// <summary>Something that stands still, goes straight, comes and goes, or crushes.</summary>
    static Vector2[] Way(Random rng)
    {
        var p = new Vector2[BotBoxes.Horizon]; var at = new Vector2(rng.Next(-10, 320), rng.Next(0, 235));
        var to = at + new Vector2(rng.Next(-60, 61), rng.Next(-60, 61));
        switch (rng.Next(5))
        {
            case 0: Array.Fill(p, at); break;
            case 1: BotMotion.Constant(at, new Vector2(rng.Next(-20, 21) * 0.1f, rng.Next(-20, 21) * 0.1f), p); break;
            case 2: BotMotion.Platform(at, rng.Next(20), to, at, p); break;
            case 3: BotMotion.Crusher(BotMotion.Shift.Moving, 0f, 0.5f, at, at, to, p); break;
            default: BotMotion.Spikeball(at, 40f, (float)rng.NextDouble(), 1f, rng.Next(2) * 2 - 1, p); break;
        }
        return p;
    }

    /// <summary>One drawn plan by <paramref name="s"/>, its sum. <paramref name="homing"/>: an arrow in flight may turn to an archer.</summary>
    internal static ulong Plan(BotSearch s, int draw, out bool homing)
    {
        var rng = new Random(draw); var w = Bench.Tiles(1 + rng.Next(40)); var kinds = Enum.GetValues<ArrowKind>();
        bool open = rng.Next(4) == 0;
        // One in four without blocks, one in ten with more than a word has bits.
        int blocks = rng.Next(4) == 0 ? 0 : rng.Next(10) == 0 ? 70 : rng.Next(1, 25);
        if (!open)
        {
            for (int k = 0; k < blocks; k++) w.AddMover(Way(rng), 0f, 0f, 10 + rng.Next(30), 10 + rng.Next(20), rng.Next(8) == 0);
            for (int k = rng.Next(4); k > 0; k--) w.AddRaft(Way(rng), 0f, 0f, 40f, 5f);
            if (rng.Next(3) == 0) for (int k = 0; k < 4; k++) w.AddFloor((BotWorld.Floor)(1 << rng.Next(3)), rng.Next(300), rng.Next(300, 360), rng.Next(4, 24) * 10);
            if (rng.Next(6) == 0) w.SetMiasma(rng.Next(1400));
        }
        var me = Archer(w, rng); int foes = 1 + (rng.Next(3) == 0 ? rng.Next(1, 3) : 0), arrows = rng.Next(5) == 0 ? 0 : rng.Next(3) == 0 ? 12 + rng.Next(12) : rng.Next(1, 8);
        s.Begin(w, me); s.Seat = 0;
        if (rng.Next(3) == 0) { Span<SimInput> sent = stackalloc SimInput[rng.Next(1, 7)]; sent.Fill(new SimInput { MoveX = rng.Next(-1, 2), Jump = rng.Next(2) == 0 }); s.SetPending(sent); }
        if (!open)
        {
            var dangers = Enum.GetValues<HazardKind>();
            for (int k = rng.Next(8) == 0 ? 70 : rng.Next(10); k > 0; k--) s.Hazards.Add(dangers[rng.Next(dangers.Length)], Way(rng), -7f, -7f, 7f, 7f, rng.Next(5) == 0 ? (uint)rng.Next(16) : 0u, rng.Next(3) == 0 ? rng.Next(30) : 0, Inside(w, rng));
            if (rng.Next(8) == 0) { s.Hazards.GhostTarget = rng.Next(2); s.Hazards.GhostAt = Inside(w, rng); s.Hazards.GhostPush = 0.1f; s.Hazards.GhostMax = 1.2f; }
        }
        s.SetShotBlast((BlastKind)(rng.Next(3) == 0 ? rng.Next(3) : 0)); s.SetShotKind(rng.Next(2) == 0 ? kinds[rng.Next(kinds.Length)] : ArrowKind.Normal);
        var theirs = new SimArcher[foes];
        for (int f = 0; f < foes; f++) s.AddFoe(theirs[f] = Archer(w, rng), (BlastKind)(rng.Next(4) == 0 ? rng.Next(3) : 0), rng.Next(2) == 0 ? kinds[rng.Next(kinds.Length)] : ArrowKind.Normal, f + 1);
        if (rng.Next(12) == 0) s.SetFrozen(rng.Next(-1, foes), 1 + rng.Next(40));
        if (rng.Next(6) == 0) s.AddAlly(Archer(w, rng));
        homing = false; var path = new List<Vector2>();
        for (int k = 0; k < arrows; k++)
        {
            var kind = rng.Next(2) == 0 ? ArrowKind.Normal : kinds[rng.Next(kinds.Length)]; var flies = s.Modelled(kind);
            int target = rng.Next(foes + 1), owner = rng.Next(foes + 2);
            var from = Inside(w, rng); var d = (target == 0 ? me.Pos : theirs[target - 1].Pos) - from + new Vector2(rng.Next(-50, 51), rng.Next(-50, 51)); float l = d.Length();
            var speed = BotSpecials.ShotSpeed(flies, l > 0f ? d * (1f / l) : new Vector2(1f, 0f));
            float counter = rng.Next(26); int bounces = rng.Next(8), drill = flies == ArrowKind.Drill ? rng.Next(3) : 0, turnCd = rng.Next(7);
            uint who = owner <= foes ? ~(1u << owner) & 15u : 15u; if (rng.Next(6) == 0) who = 0u;
            BotSpecials.Predict(w, flies, from, speed, counter, bounces, drill, 0, turnCd, BotSearch.Seeks(flies) ? new[] { target == 0 ? me.Pos : theirs[target - 1].Pos } : default, BotSearch.H, path);
            int index = s.AddArrow(path, rng.Next(5) == 0 ? (uint)rng.Next(16) : 15u, kind);
            if (flies == ArrowKind.Prism) s.MarkPrism(index);
            if (flies == ArrowKind.Trigger) s.AddTrigger(rng.Next(3) == 0 ? -1 : index, from, who);
            if (flies is ArrowKind.Bomb or ArrowKind.SuperBomb || rng.Next(10) == 0) s.AddBlast(Inside(w, rng), rng.Next(60), (BlastKind)rng.Next(3), index);
            s.AddSeekingArrow(index, kind, from, speed, counter, rng.Next(20), turnCd, who, bounces, drill);
            homing |= who != 0u;
        }
        for (int k = rng.Next(4) == 0 ? rng.Next(5) : 0; k > 0; k--) s.AddBramble(Inside(w, rng), rng.Next(BotSearch.H), rng.Next(2) * BotSpecials.BrambleRadius, new Vector2(5, 5));
        for (int k = rng.Next(5); k > 0; k--) s.AddPickup(Inside(w, rng), rng.Next(3) == 0);
        BotMacro? running = rng.Next(2) == 0 ? BotMacro.All[rng.Next(BotMacro.All.Length)] : null;
        s.Run(rng.Next(2) == 0, rng.Next(2) == 0, running, rng.Next(6), rng.Next(2) == 0 ? new BotMacro(BotMacro.Kind.Walk, 1) : null);
        ulong sum = Add(Add(Start, (ulong)s.CandCount), (ulong)s.Nodes);
        for (int c = 0; c < s.CandCount; c++)
        {
            sum = Add(sum, s.Searched[c] ? 1ul : 0ul);
            if (s.Searched[c]) sum = Add(Add(sum, s.Score[c]), (ulong)s.DeathReplies[c]);
            sum = Add(sum, s.RunOf(c));
        }
        for (int k = 0; k < 9; k++) sum = Add(sum, s.ReplyOf(k));
        return sum;
    }

    static ulong Add(ulong sum, BotRun r)
    {
        for (int t = 0; t < BotSearch.H; t++) { sum = Add(Add(sum, r.Pos[t]), r.Vy[t]); if (r.ShotAt >= 0 && t >= r.ShotAt) sum = Add(Add(sum, r.Shot[t]), r.ShotAlive[t] ? 1ul : 0ul); }
        return Add(Add(Add(Add(Add(sum, (ulong)(uint)r.ShotAt), (ulong)r.DeathAt), (ulong)r.Arrows), r.End.Pos), r.End.Speed);
    }
}
