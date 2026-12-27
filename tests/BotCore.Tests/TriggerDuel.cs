using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>ORACLE against itself in the bots' own model, both with trigger arrows (set off by BotTriggers' rule), one of them
/// foreseeing the enemy's (ModelsSpecials with Trigger) or not. The model, not the game: a hint before a duel in the real game.
/// Also ("arrows"): with the arrows of a kind flying as the game's do (homing, aim lock, a prism's cage), one of the two knowing it or not.</summary>
static class TriggerDuel
{
    sealed class Flying { public Vector2 Pos, Speed; public float Counter; public int Owner, Bounces, Drill, TurnCd, Age; public ArrowKind Kind; public bool Stuck, Live = true; }

    sealed class Side
    {
        public SimArcher A; public readonly List<ArrowKind> Quiver = new(); public BotSearch S = null!; public BotMacro Now = new(BotMacro.Kind.Idle);
        public int Clock; public bool Jump, Dodge, Dead; public float Margin;
    }

    static int Lock(BotMacro m) => m.What switch
    {
        BotMacro.Kind.Shoot or BotMacro.Kind.ShootOn or BotMacro.Kind.Hyper => 2, BotMacro.Kind.HyperLong => BotMacro.HyperCancel + 2,
        BotMacro.Kind.Idle => 0, _ => 1,
    };

    /// <summary>The "arrows" duel: the kind in the quivers (null: the "triggers" duel, straight arrows).</summary>
    static ArrowKind? real;

    static BotSearch Oracle(TfBot.TfBotFile bot, bool foresees)
    {
        var s = new BotSearch { PlansFromNow = true }; var net = bot.Brain.ValueNet;
        BotSearchSetup.From(new TF.Bots.SearchBotSpec {
            Params = bot.Brain.Params, ValueNet = net != null ? bot.FileBytes[net.File] : null, ValueWeight = net?.Weight ?? 0f, ValueScale = net?.Scale ?? 1f, ValueTopK = net?.TopK ?? 0,
            ValueIncremental = net?.Incremental ?? false, Walls = bot.Brain.Models?.Walls, Blasts = bot.Brain.Models?.Blasts, Specials = bot.Brain.Models?.Specials }).Apply(s);
        if (real != null) s.Homing = s.PrismKills = foresees;
        else if (foresees) s.ModelsSpecials |= BotSearch.SpecialBit(ArrowKind.Trigger);
        return s;
    }

    static SimInput Think(BotWorld w, BotPaths paths, Side me, Side foe, int seat, List<Flying> arrows)
    {
        if (me.Clock >= Lock(me.Now) || me.Clock >= me.Now.Length)
        {
            var s = me.S; w.T = 0; s.Begin(w, me.A); s.Seat = seat; s.Paths = paths;
            s.AddFoe(foe.A, BlastKind.None, foe.Quiver.Count > 0 ? foe.Quiver[0] : ArrowKind.Normal, 1 - seat);
            s.SetShotKind(me.Quiver.Count > 0 ? me.Quiver[0] : ArrowKind.Normal);
            var path = new List<Vector2>();
            foreach (var a in arrows)
            {
                uint who = a.Owner != seat ? 1u : 2u; int index = -1;
                if (a.Stuck) s.AddPickup(a.Pos, false);
                else
                {
                    path.Clear(); var p = a.Pos; var v = a.Speed; float c = a.Counter; var kind = s.Modelled(a.Kind);
                    if (kind == ArrowKind.Normal) for (int t = 0; t < BotSearch.H && BotSim.ArrowStep(w, ref p, ref v, ref c); t++) path.Add(p);
                    else BotSpecials.Predict(w, kind, p, v, c, a.Bounces, a.Drill, a.Age, a.TurnCd, new[] { a.Owner != seat ? me.A.Pos : foe.A.Pos }, BotSearch.H, path);
                    index = s.AddArrow(path, who, a.Kind); if (kind == ArrowKind.Prism) s.MarkPrism(index);
                    if (real != null) s.AddSeekingArrow(index, kind, a.Pos, a.Speed, a.Counter, a.Age, a.TurnCd, who, a.Bounces, a.Drill);
                }
                if (a.Kind == ArrowKind.Trigger && a.Live && (a.Stuck || index >= 0)) s.AddTrigger(index, a.Pos, who);
            }
            s.Run(me.Jump, me.Dodge, me.Clock > 0 && me.Clock < Math.Max(12, me.Now.Length) ? me.Now : null, me.Clock, null);
            int best = -1, kept = -1;
            for (int c = 0; c < s.CandCount; c++) if (s.Searched[c]) { if (best < 0 || s.Score[c] > s.Score[best]) best = c; if (s.CandOffset[c] > 0) kept = c; }
            if (kept >= 0 && s.Score[kept] >= s.Score[best] - s.P.Margin) best = kept;
            if (best >= 0 && s.CandOffset[best] == 0) { me.Now = s.Cands[best]; me.Clock = 0; }
        }
        var i = me.Now.Input(me.Clock++);
        i.JumpPressed = i.Jump && !me.Jump; i.DodgePressed = i.DodgeCheck && !me.Dodge; me.Jump = i.Jump; me.Dodge = i.DodgeCheck;
        return i;
    }

    /// <summary>One round of 20 s at most: the seat that won, -1 for a draw; <paramref name="how"/>: "blast", "arrow", "stomp".</summary>
    static int Round(BotSearch[] brains, int seed, out string how) => Round(brains, seed, out how, out _);
    static int frames = 1200;
    static int Round(BotSearch[] brains, int seed, out string how, out int lasted)
    {
        lasted = frames;
        var r = new Random(seed); var w = Bench.Tiles(seed); var paths = new BotPaths(Enumerable.Range(0, 768).Select(i => w.SolidAt(i % 32 * 10 + 5, i / 32 * 10 + 5)).ToArray(), new bool[768]);
        var side = new Side[2]; var arrows = new List<Flying>(); how = "";
        for (int k = 0; k < 2; k++)
        {
            Vector2 p; do p = new Vector2((k == 0 ? 10 : 170) + r.Next(140), 30 + r.Next(180)); while (w.SolidBox(p.X - 4f, p.Y - 6f, p.X + 4f, p.Y + 8f));
            side[k] = new Side { S = brains[k], A = new SimArcher { Pos = p, Facing = k == 0 ? 1 : -1, Walls = true } };
            side[k].Quiver.AddRange(real is { } all ? new[] { all, all, all } : new[] { ArrowKind.Trigger, ArrowKind.Trigger, ArrowKind.Normal, ArrowKind.Normal });
        }
        for (int f = 0; f < frames; f++)
        {
            var i = new SimInput[2];
            for (int k = 0; k < 2; k++) { side[k].A.Arrows = side[k].Quiver.Count; i[k] = Think(w, paths, side[k], side[1 - k], k, arrows); }
            // The arrows first, then the archers.
            foreach (var a in arrows)
            {
                if (a.Stuck) continue;
                w.T = 0; a.Age++;
                if (real != null ? !BotSpecials.Fly(w, a.Kind, ref a.Pos, ref a.Speed, ref a.Counter, ref a.Bounces, ref a.Drill, a.Age, new[] { side[1 - a.Owner].A.Pos }, ref a.TurnCd) : !BotSim.ArrowStep(w, ref a.Pos, ref a.Speed, ref a.Counter)) a.Stuck = true;
            }
            for (int k = 0; k < 2; k++)
            {
                w.T = 0; bool shot = BotSim.Step(w, ref side[k].A, i[k], out var from); ref var me = ref side[k].A;
                me.Pos = new Vector2(BotWorld.WrapX(me.Pos.X), BotWorld.WrapY(me.Pos.Y));
                if (!shot || side[k].Quiver.Count == 0) continue;
                var dir = i[k].Aim == Vector2.Zero ? new Vector2(me.Facing, 0f) : BotSim.EightWay(i[k].Aim);
                if (real != null) dir = Lock(w, dir, from + new Vector2(0f, -1f), side[1 - k].A.Pos);
                arrows.Add(new Flying { Pos = from + new Vector2(0f, -1f), Speed = BotSpecials.ShotSpeed(real ?? ArrowKind.Normal, dir), Counter = 25f, TurnCd = real == ArrowKind.Bolt ? BotSpecials.BoltFirstTurn : 0, Owner = k, Kind = side[k].Quiver[0] }); side[k].Quiver.RemoveAt(0);
            }
            for (int n = arrows.Count - 1; n >= 0; n--)
            {
                var a = arrows[n];
                for (int k = 0; k < 2; k++)
                {
                    ref var me = ref side[k].A; float dx = Math.Abs(BotWorld.Delta(me.Pos.X - a.Pos.X, BotWorld.Width)), dy = BotWorld.Delta(a.Pos.Y - me.Pos.Y, BotWorld.Height);
                    bool take = a.Stuck ? !me.Dodging && dx <= 12f && dy >= -15f && dy <= 17f : a.Owner != k && me.Dodging && BotSim.ArrowHits(me.Pos, a.Pos);
                    if (take) { if (real == ArrowKind.Prism && !a.Stuck) BotSim.Cage(ref me); else side[k].Quiver.Add(a.Kind); arrows.RemoveAt(n); break; }
                    if (!a.Stuck && a.Owner != k && BotSim.ArrowHits(me.Pos, a.Pos)) { side[k].Dead = true; how = "arrow"; }
                }
            }
            for (int k = 0; k < 2; k++)
            {
                if (BotSim.Stomps(side[k].A.Pos.X, side[k].A.Pos.Y, side[k].A.Speed.Y, side[1 - k].A.Pos.X, side[1 - k].A.Pos.Y, side[1 - k].A.Speed.Y)) { side[1 - k].Dead = true; how = "stomp"; break; }
            }
            for (int k = 0; k < 2; k++)
            {
                var mine = arrows.Where(a => a.Owner == k && a.Kind == ArrowKind.Trigger).ToList(); if (mine.Count == 0 || side[k].Dead || side[k].A.Dodging) continue;
                var at = mine.Select(a => BotBlast.Centre(w, a.Pos, a.Speed, BotBlast.GameBackPx)).ToArray();
                if (!BotTriggers.Worth(w, at, new[] { side[k].A }, new[] { side[1 - k].A })) continue;
                foreach (var a in mine) arrows.Remove(a);
                side[1 - k].Dead = true; how = "blast";
            }
            if (side[0].Dead || side[1].Dead) lasted = f + 1;
            if (side[0].Dead || side[1].Dead) return side[0].Dead && side[1].Dead ? -1 : side[0].Dead ? 1 : 0;
        }
        return -1;
    }

    /// <summary>A round that drags: nothing before the miasma is long gone, then bolder and bolder; the referee's own numbers.</summary>
    internal static void Dragging(Action<bool, string> check)
    {
        check(BotSearch.Dragging(0f) == 0f && BotSearch.Dragging(1500f + 1620f) == 0f && BotSearch.Dragging(3900f) is > 0.4f and < 0.6f && BotSearch.Dragging(60000f) == 1f, "a round drags only once the miasma is gone, then more and more");
        var w = Bench.Tiles(4); var bot = AnyMap.Shipped().Single(x => x.Name == "ORACLE"); var s = Oracle(bot, true); s.ValueTopK = 0; // every move keeps its score
        // An enemy in line, both armed; every plan's own score compared: a missed shot costs less, and the kill is worth more.
        float Best(float drags, bool shots)
        {
            float best = float.NegativeInfinity;
            {
                w.T = 0; s.Drags = drags;
                s.Begin(w, new SimArcher { Pos = new Vector2(60f, 222f), OnGround = true, Facing = 1, Arrows = 3, Grace = 6 }); s.AddFoe(new SimArcher { Pos = new Vector2(200f, 222f), OnGround = true, Facing = -1, Arrows = 3, Grace = 6 });
                s.Run(false, false, null, 0, null);
                for (int c = 0; c < s.CandCount; c++) if (s.Searched[c] && (s.Cands[c].What == BotMacro.Kind.Shoot) == shots && s.Score[c] > best) best = s.Score[c];
            }
            return best;
        }
        float calm = Best(0f, true) - Best(0f, false), late = Best(1f, true) - Best(1f, false);
        check(calm > -5000f && late > calm + 50f, $"in a round that drags a shot gains on the other moves ({calm:0} to {late:0})");
        // The price of a shot that kills nobody, alone: none left at the end of a round that drags, all of it before.
        float[] Shots(float drags, float price)
        {
            float kept = s.P.WastedShot; s.P.WastedShot = price; Best(drags, true); s.P.WastedShot = kept;
            return Enumerable.Range(0, s.CandCount).Where(c => s.Searched[c] && s.Cands[c].What == BotMacro.Kind.Shoot).Select(c => s.Score[c]).ToArray();
        }
        check(!Shots(0f, 0f).SequenceEqual(Shots(0f, 200f)) && Shots(1f, 0f).SequenceEqual(Shots(1f, 200f)), "a lost shot costs nothing once a round drags to the end, and all its price before: that is what it gains on the other moves");
    }

    /// <summary>standoff ROUNDS SEED: ORACLE against itself, no miasma, 60 s a round at most, with and without BotSearch.Drags from the
    /// start: how many rounds nobody ends. The same drawn places for both.</summary>
    internal static void Standoff(int rounds, int seed)
    {
        real = ArrowKind.Normal; frames = 3600; var bot = AnyMap.Shipped().Single(x => x.Name == "ORACLE");
        var none = new int[2]; var both = new int[2, 2];
        var open = new bool[2][];
        for (int d = 0; d < 2; d++)
        {
            BotSearch a = Oracle(bot, true), b = Oracle(bot, true); a.Drags = b.Drags = d; var last = new List<int>(); open[d] = new bool[rounds]; int draws = 0;
            for (int n = 0; n < rounds; n++)
            {
                int who = Round(new[] { a, b }, seed + n, out _, out int lasted); last.Add(lasted);
                if (lasted >= frames) { none[d]++; open[d][n] = true; } else if (who < 0) draws++;
            }
            last.Sort();
            Console.WriteLine($"standoff, drags {d}: {none[d]} of {rounds} rounds nobody ended in {frames / 60} s, {draws} both dead; median {last[rounds / 2] / 60f:0.0} s");
        }
        for (int n = 0; n < rounds; n++) both[open[0][n] ? 1 : 0, open[1][n] ? 1 : 0]++;
        Console.WriteLine($"standoff, the same places: ended only with it {both[1, 0]}, only without it {both[0, 1]}");
    }

    /// <summary>Player.FindAutoLockAngle, the referee's own.</summary>
    static Vector2 Lock(BotWorld w, Vector2 dir, Vector2 from, Vector2 foe)
    {
        var d = new Vector2(BotWorld.Delta(foe.X - from.X, BotWorld.Width), BotWorld.Delta(foe.Y - from.Y, BotWorld.Height)); float l = d.Length();
        if (l <= 0f || l > 36f || (d.X * dir.X + d.Y * dir.Y) / l < Math.Cos(Math.PI * 13 / 36)) return dir;
        for (float s = 4f; s < l; s += 4f) if (w.SolidAt(BotWorld.WrapX(from.X + d.X * s / l), BotWorld.WrapY(from.Y + d.Y * s / l))) return dir;
        return d / l;
    }

    /// <summary>Pairs of rounds on the same level, seats exchanged.</summary>
    internal static void Run(int pairs, int seed, bool a, bool b, ArrowKind? kind = null)
    {
        real = kind;
        var bot = AnyMap.Shipped().Single(x => x.Name == "ORACLE"); BotSearch sa = Oracle(bot, a), sb = Oracle(bot, b);
        int won = 0, lost = 0, drawn = 0; var by = new SortedDictionary<string, int>();
        for (int n = 0; n < pairs; n++)
            for (int swap = 0; swap < 2; swap++)
            {
                int who = Round(swap == 0 ? new[] { sa, sb } : new[] { sb, sa }, seed + n, out var how);
                if (who < 0) { drawn++; continue; }
                bool mine = who == swap; if (mine) won++; else lost++;
                string key = (mine ? "A by " : "B by ") + how; by[key] = by.GetValueOrDefault(key) + 1;
            }
        double p = won / (double)Math.Max(1, won + lost), e = 1.96 * Math.Sqrt(p * (1 - p) / Math.Max(1, won + lost));
        Console.WriteLine($"{(kind is { } k ? k + " arrows" : "triggers")} A {(a ? "foresees" : "blind")} B {(b ? "foresees" : "blind")}: A wins {won}, B {lost}, drawn {drawn}: {100 * p:0.0} % +- {100 * e:0.0} ({string.Join(", ", by.Select(x => $"{x.Key} {x.Value}"))})");
    }
}
