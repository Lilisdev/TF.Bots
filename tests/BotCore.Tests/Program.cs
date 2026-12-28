using System;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>What the search knows of a level's blocks, dangers and floors, checked without the game: the motions against figures
/// worked out from the game's rules, then a danger met by the archer's model, then the search's own choice.</summary>
static partial class Program
{
    static int failures, checks;
    const int H = BotBoxes.Horizon;

    static void Check(bool ok, string what)
    {
        checks++; if (!ok) failures++;
        Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
    }
    static bool Is(float a, float b, float slack = 0.01f) => Math.Abs(a - b) <= slack;

    static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] is "bench" or "versus" or "sees") return Bench.Go(args);
        if (args.Length > 1 && args[0] == "cost") return CostChecks.Time(int.Parse(args[1]));
        if (args.Length > 2 && args[0] == "nav") { AnyMap.NavCost(int.Parse(args[1]), int.Parse(args[2])); return 0; }
        if (args.Length > 2 && args[0] == "standoff") { TriggerDuel.Standoff(int.Parse(args[1]), int.Parse(args[2])); return 0; }
        if (args.Length > 3 && args[0] == "measure") { Measure.Go(args); return 0; }
        if (args.Length > 2 && args[0] == "triggers")
        {
            foreach (bool b in new[] { true, false }) TriggerDuel.Run(int.Parse(args[1]), int.Parse(args[2]), true, b);
            return 0;
        }
        // arrows KIND PAIRS SEED: that kind flying as in the game, ORACLE knowing it against ORACLE as it was.
        if (args.Length > 3 && args[0] == "arrows")
        {
            foreach (var k in args[1].Split(',')) TriggerDuel.Run(int.Parse(args[2]), int.Parse(args[3]), true, false, Enum.Parse<ArrowKind>(k));
            return 0;
        }
        if (args.Length > 2 && args[0] == "guard")
        {
            foreach (int cap in args.Length > 3 ? new[] { int.Parse(args[3]) } : new[] { 2000, 4000, 8000, 1000000 })
                foreach (int ping in new[] { 0, 6 })
                {
                    NeuralGuard.MaxSteps = cap; int n = int.Parse(args[1]), seed = int.Parse(args[2]);
                    var g = Guard.Play(n, seed, true, false, ping);
                    Console.WriteLine($"guard cap {cap} ping {ping}: {g.Deaths} deaths in {n} (without: {Guard.Play(n, seed, false, false, ping).Deaths}), {g.Guarded} of {g.Frames / 4} decisions changed, at most {g.WorstSteps} steps, {g.WorstMs:0.0} ms");
                }
            return 0;
        }
        if (args.Length > 1 && args[0] == "anymap")
        {
            var wrong = AnyMap.Run(int.Parse(args[1]), 100000); wrong.AddRange(AnyMap.Neural(int.Parse(args[1]), 100000)); wrong.AddRange(AnyMap.Echo(int.Parse(args[1]), 100000, args.Length > 2 ? NeuralNet.Read(System.IO.File.OpenRead(args[2])) : null)); wrong.AddRange(AnyMap.Nova(int.Parse(args[1]) / 10, 100000)); foreach (var l in wrong) Console.WriteLine(l);
            Console.WriteLine($"{wrong.Count} failures"); return wrong.Count == 0 ? 0 : 1;
        }
        // "groups": their names; "only NAME...": those alone (mutate.py: a mutant needs the group of its own check).
        var groups = new (string Name, Action Run)[]
        {
            ("Blocks", Blocks), ("Motions", Motions), ("Dangers", Dangers), ("Floors", Floors), ("Rafts", Rafts), ("Choices", Choices), ("Things", Things), ("BlastPoint", BlastPoint), ("Unknown", Unknown), ("Balls", Balls), ("GuardRules", GuardRules), ("Triggers", Triggers),
            ("DangerChecks", () => DangerChecks.Run(Check)), ("RouteChecks", () => RouteChecks.Run(Check)), ("TourChecks", () => TourChecks.Run(Check)), ("EchoChecks", () => EchoChecks.Run(Check)),
            ("Flights", () => CheapChecks.Flights(Check)), ("Fours", () => CheapChecks.Fours(Check)), ("Scores", () => CheapChecks.Scores(Check)), ("Boxes", () => CheapChecks.Boxes(Check)),
            ("Sight", () => CheapChecks.Sight(Check)), ("Allocations", () => CheapChecks.Allocations(Check)), ("CostChecks", () => CostChecks.Run(Check)), ("Learnt", Learnt), ("NavChecks", () => AnyMap.NavChecks(Check)), ("Dragging", () => TriggerDuel.Dragging(Check)),
        };
        if (args.Length > 0 && args[0] == "groups") { Console.WriteLine("groups " + string.Join(' ', groups.Select(g => g.Name))); return 0; }
        var only = args.Length > 1 && args[0] == "only" ? args[1..] : null;
        if (only != null && only.FirstOrDefault(n => !groups.Any(g => g.Name == n)) is { } unknown) { Console.WriteLine("no group " + unknown); return 2; }
        foreach (var g in groups) if (only == null || only.Contains(g.Name)) g.Run();
        Console.WriteLine($"{checks - failures}/{checks} checks passed");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>What a network is told must not change with what the search learns of the game: it was trained on it.</summary>
    static void Learnt()
    {
        ulong told = Bench.Sees(2000, 1);
        Check(told == Told, $"SYNAPSE is told of 2000 positions as when it learnt, bit for bit ({told:x16})");
        Check(Bench.Sees(400, 2) == Bench.Sees(400, 2, s => { s.Me.Boots = s.Me.Wings = true; s.Me.Flap = 0.7f; s.Me.Held = 5; for (int f = 0; f < s.FoeCount; f++) s.Foes[f].Boots = s.Foes[f].Wings = true; }), "nor is it told otherwise of boots, wings or a caught arrow");
    }
    /// <summary>Bench.Sees(2000, 1) of the core before the arrows homed (1a59c24), from "sees 2000 1".</summary>
    const ulong Told = 0x14ec1ef33cde7543;

    /// <summary>A room: floor at y 230, ceiling, open sides.</summary>
    static BotWorld Room(int floorFrom = 0, int floorTo = 32)
    {
        var solid = new bool[BotWorld.W * BotWorld.H];
        for (int x = 0; x < BotWorld.W; x++) { solid[x] = true; if (x >= floorFrom && x < floorTo) solid[23 * BotWorld.W + x] = true; }
        return new BotWorld(solid, new bool[solid.Length]);
    }
    static Vector2[] Still(float x, float y) { var p = new Vector2[H]; Array.Fill(p, new Vector2(x, y)); return p; }
    static SimArcher Standing(float x, float floor = 230f) => new() { Pos = new Vector2(x, floor - 8f), OnGround = true, Facing = 1, Arrows = 3, Grace = 6 };

    static void Blocks()
    {
        var w = Room();
        for (int k = 0; k < 40; k++) w.AddMover(Still(8 * k, 100 + k), 0f, 0f, 6f, 1f);
        int seen = 0;
        for (int k = 0; k < 40; k++) if (w.MoverBox(8 * k + 2, 100 + k, 8 * k + 4, 101 + k, 5)) seen++;
        Check(seen == 40, $"40 blocks, each one seen ({seen}; 16 before)");
        w = Room(); w.AddMover(Still(300, 100), 0f, 0f, 40f, 20f);
        Check(w.SolidBox(2f, 105f, 10f, 119f) && !w.SolidBox(22f, 105f, 30f, 119f) && w.SolidBox(300f, 105f, 308f, 119f), "a block across the right border is there on the left too");
        w = Room(); var move = new Vector2[H]; BotMotion.Constant(new Vector2(100, 100), new Vector2(2f, 0f), move); w.AddMover(move, 0f, 0f, 20f, 20f);
        w.T = 0; bool now = w.SolidAt(150f, 110f); w.T = 20; bool later = w.SolidAt(150f, 110f);
        Check(!now && later, "a moving block is asked where it is at that frame");
        w = Room(); w.AddMover(Still(100, 90), 0f, 0f, 10f, 40f); w.T = 0;
        var at = new Vector2(60, 100); var speed = new Vector2(4f, 0f); float counter = 25f; int flew = 0;
        while (flew < 30 && BotSim.ArrowStep(w, ref at, ref speed, ref counter)) flew++;
        Check(flew == 9 && at.X < 100f, $"an arrow stops on a block ({flew} frames, x {at.X})");
    }

    static void Motions()
    {
        var p = new Vector2[H];
        // The crusher: 1 frame of shaking left, then (k/40)^3 of the way.
        BotMotion.Crusher(BotMotion.Shift.Shaking, 1f, 0f, new Vector2(10, 10), default, new Vector2(90, 10), p);
        Check(Is(p[1].X, 10f) && Is(p[2].X, 10f + 80f / 64000f) && Is(p[21].X, 20f) && Is(p[31].X, 10f + 80f * 27f / 64f), $"crusher: slow, then fast (frame 21 at {p[21].X}, 31 at {p[31].X})");
        BotMotion.Crusher(BotMotion.Shift.Moving, 0f, 0.9f, new Vector2(70, 10), new Vector2(10, 10), new Vector2(90, 10), p);
        Check(Is(p[4].X, 90f) && Is(p[31].X, 90f), "crusher: stops at its place");
        // The sensor block: shaken for 5 more frames, falls 40 px in 20, stays 20.
        BotMotion.Sensor(new Vector2(50, 60), new Vector2(50, 60), new Vector2(50, 100), false, 5f, false, p);
        Check(Is(p[5].Y, 60f) && Is(p[15].Y, 65f) && Is(p[25].Y, 100f) && Is(p[31].Y, 100f), $"sensor block: falls faster and faster (frame 15 at {p[15].Y}, 25 at {p[25].Y})");
        BotMotion.Sensor(new Vector2(50, 65), new Vector2(50, 60), new Vector2(50, 100), false, 0f, false, p);
        Check(Is(p[10].Y, 100f, 0.05f), $"sensor block: its time read from where it is (frame 10 at {p[10].Y})");
        BotMotion.Sensor(new Vector2(50, 80), new Vector2(50, 60), new Vector2(50, 100), false, 0f, true, p);
        Check(Is(p[30].Y, 60f, 0.05f) && p[1].Y < 80f, $"sensor block: going back up (frame 30 at {p[30].Y})");
        BotMotion.Sensor(new Vector2(50, 60), new Vector2(50, 60), new Vector2(50, 100), true, 0f, false, p);
        Check(Is(p[31].Y, 60f), "sensor block: still while nothing moved under it");
        BotMotion.Spikeball(new Vector2(160, 120), 40f, 0f, 1f, 1, p);
        Check(Is(p[0].X, 160f) && Is(p[0].Y, 80f) && p[10].X > 160f, $"spikeball: from the top, to the right ({p[10]})");
        BotMotion.Spikeball(new Vector2(160, 120), 40f, 0.5f - 10 * 0.005555555f, 1f, -1, p);
        Check(Is(p[10].X, 160f, 0.05f) && Is(p[10].Y, 160f, 0.05f) && p[0].X < 160f, $"spikeball: at the bottom after half a turn, the other way round ({p[10]})");
        // vSpeed 0.2, 0.4, 0.6: 1.2 px in 3 frames; the floor at 230 stops its box of 4 px below.
        int n = BotMotion.Fall(Room(), new Vector2(50, 200), 0f, 0.2f, 4f, -6f, -4f, 6f, 4f, true, 80, p, out var broke);
        Check(Is(p[2].Y, 201.2f) && n is > 14 and < 18 && broke.Y <= 226f && broke.Y > 221f, $"a falling orb: {p[2].Y} after 3 frames, broken after {n} at {broke.Y}");
        BotMotion.Drift(Room(), new Vector2(100, 215), new Vector2(6f, 1f), p);
        Check(p[0].X > 105f && Is(p[20].X - p[19].X, 2.8f, 0.4f) && p[31].Y is > 222f and <= 226f, $"a ghost: a dash slows, the floor stops it ({p[20]}, {p[31]})");
        // Between the archer and the ghost a wall up to y 60, open above: up first. Then with nothing in between: straight at it, and a dash.
        var solid = new bool[768]; for (int y = 6; y < 24; y++) solid[y * 32 + 15] = true; for (int x = 0; x < 32; x++) solid[x] = true; for (int y = 0; y < 24; y++) solid[y * 32] = solid[y * 32 + 31] = true;
        var hall = new BotWorld(solid, new bool[768]); var at = new Vector2(145, 200); bool dashed = false, stuck = false; int took = 0;
        for (; took < 600 && Math.Abs(at.X - 200f) + Math.Abs(at.Y - 200f) > 12f; took++)
        {
            var go = BotGhost.Toward(hall, at, new Vector2(200, 200), out bool dash); dashed |= dash; var one = new Vector2[1];
            BotMotion.Drift(hall, at, go * 1.6f, one); stuck = one[0] == at; at = one[0];
        }
        Check(took is > 150 and < 400 && dashed && !stuck, $"a ghost flies round a wall to the archer ({took} frames)");
        BotGhost.Toward(hall, new Vector2(145, 200), new Vector2(165, 200), out bool through);
        Check(!through, "a ghost: no dash into a wall");
        var body = BotMotion.Body(Room(), new Vector2(100, 222), new Vector2(3f, 0f), 60);
        Check(body.X is > 118f and < 126f && Is(body.Y, 222f), $"a body on the ground slides and stops ({body})");
        body = BotMotion.Body(Room(), new Vector2(100, 100), new Vector2(2f, -2f), 10);
        Check(body.X is > 118f and < 120f && body.Y < 98f, $"a body thrown up flies on ({body})");
        body = BotMotion.Body(Room(), new Vector2(100, 100), Vector2.Zero, 120);
        Check(Is(body.X, 100f) && body.Y is > 221f and <= 222f, $"a body falls to the floor and stays there ({body})");
        var walled = Room(); walled.AddMover(Still(120, 200), 0f, 0f, 20f, 30f);
        Check(BotMotion.Body(walled, new Vector2(100, 222), new Vector2(5f, 0f), 60).X is > 104f and <= 116f, "a body stops against a wall");
    }

    /// <summary>When a bot sets off its trigger arrows.</summary>
    static void Triggers()
    {
        var w = Room(); var at = new[] { new Vector2(140, 215) };
        static SimArcher Goes(float x, float speed) { var a = Standing(x); a.Speed = new Vector2(speed, 0f); return a; }
        bool Worth(SimArcher me, params SimArcher[] foes) => BotTriggers.Worth(w, at, new[] { me }, foes);
        Check(Worth(Standing(60), Standing(150)), "trigger arrows: set off beside an enemy");
        Check(!Worth(Standing(60), Standing(200)), "trigger arrows: not with nobody near");
        Check(!Worth(Standing(100), Standing(150)), "trigger arrows: not with the bot beside them");
        Check(!Worth(Goes(92, 5.5f), Standing(150)), "trigger arrows: not with the bot rushing into the blast");
        Check(!Worth(Standing(60), Goes(177, 5.5f)) && Worth(Standing(60), Goes(177, 0f)), "trigger arrows: not on an enemy already leaving");
        var two = new[] { new Vector2(140, 215), new Vector2(60, 215) };
        Check(!BotTriggers.Worth(w, two, new[] { Standing(60) }, new[] { Standing(150) }), "trigger arrows: all go off, the one beside the bot too");
        var wall = new bool[768]; for (int y = 0; y < 24; y++) wall[y * 32 + 14] = true;
        Check(!BotTriggers.Worth(new BotWorld(wall, new bool[768]), at, new[] { Standing(60) }, new[] { Standing(157) }), "trigger arrows: not through a wall");
    }

    /// <summary>What the guard may and may not change, on one decision each.</summary>
    static void GuardRules()
    {
        var w = Room(); var p = new Vector2[H]; var logits = new float[12];
        (bool changed, int[] c) Ask(HazardKind kind, uint spared, int mask, int from = 120)
        {
            var h = new BotHazards(); var s = new NeuralScene { World = w, Me = Standing(140), Hazards = h, Seat = 0 };
            BotMotion.Constant(new Vector2(from, 222), new Vector2(4f, 0f), p); h.Add(kind, p, -7f, -7f, 7f, 7f, spared);
            int[] c = { 1, 1, 0, 1, 0 }; return (NeuralGuard.Apply(s, c, logits, mask, 4), c);
        }
        for (int j = 0; j < 12; j++) logits[j] = j is 1 or 4 or 6 or 9 or 10 ? 1f : 0f;
        var ball = Ask(HazardKind.Deadly, 0, 0);
        Check(ball.changed && ball.c[3] == 1, "the guard: a ball about to arrive changes the move, never the shot");
        Check(!Ask(HazardKind.Deadly, 0, 0, 112).changed, "the guard: silent while the next decision can still save the archer");
        Check(!Ask(HazardKind.Deadly, 1, 0).changed, "the guard: a danger that spares this seat changes nothing");
        // The archer with its walls is the one that is played forward (the network's own stays as in training).
        (bool changed, int[] c) Walls(SimArcher me, SimArcher? body)
        {
            var h = new BotHazards(); BotMotion.Constant(new Vector2(120, 222), new Vector2(4f, 0f), p); h.Add(HazardKind.Deadly, p, -7f, -7f, 7f, 7f, 0);
            int[] c = { 1, 1, 0, 1, 0 }; return (NeuralGuard.Apply(new NeuralScene { World = w, Me = me, Body = body, Hazards = h, Seat = 0 }, c, logits, 0, 4), c);
        }
        Check(!Walls(Standing(140), Standing(40)).changed && Walls(Standing(40), Standing(140)).changed, "the guard: plays the archer with its walls when it is given");
        // ECHO's hands: an aim of its own, a dodge held ten frames, an earlier dodge still held.
        (bool changed, int[] c) Echo(Vector2 aim, int dodge, int held)
        {
            var h = new BotHazards(); var s = new NeuralScene { World = w, Me = Standing(140), Hazards = h, Seat = 0, PrevDodge = held > 0 };
            BotMotion.Constant(new Vector2(128, 222), Vector2.Zero, p); h.Add(HazardKind.Explosive, p, -7f, -7f, 7f, 7f);
            int[] c = { 1, 1, 0, 0, dodge }; return (NeuralGuard.Apply(s, c, logits, 0, 2, aim, 10, held), c);
        }
        Check(Echo(new Vector2(-1, 0), 1, 0).changed && !Echo(new Vector2(1, 0), 1, 0).changed, "the guard: ECHO's dodge goes where it aims, into the danger or away from it");
        var busy = new BotHazards();
        int[] Press(int held, int mask = NeuralMask.Dodge) { int[] c = { 1, 1, 0, 0, 0 }; var only = new float[12]; only[11] = 9f; NeuralGuard.Apply(new NeuralScene { World = w, Me = Standing(140), Hazards = busy, Seat = 0, PrevDodge = held > 0 }, c, only, mask, 2, Vector2.Zero, 10, held); return c; }
        BotMotion.Constant(new Vector2(118, 222), new Vector2(4f, 0f), p); busy.Add(HazardKind.Deadly, p, -7f, -7f, 7f, 7f);
        Check(Press(0)[0] == 1 && Press(10)[0] == 2, "the guard: a dodge button still held is not a new dodge: it runs at once, instead of waiting to dodge");
        Check(Press(10, 0)[4] == 1 && Echo(new Vector2(-1, 0), 1, 10).changed && !Echo(new Vector2(1, 0), 1, 10).changed, "the guard: chosen again while held, the dodge is pressed anew (EchoHands)");
        // No way out: a slab as wide as the room comes down, every try runs until it lands (elsewhere the runs are shared and cost less than the cap).
        int Work(int most)
        {
            int cap = NeuralGuard.MaxSteps; var h = new BotHazards(); int[] c = { 1, 1, 0, 0, 0 };
            BotMotion.Constant(new Vector2(160, 100), new Vector2(0f, 4f), p); h.Add(HazardKind.Deadly, p, -160f, -7f, 160f, 7f);
            try { NeuralGuard.MaxSteps = most; NeuralGuard.Apply(new NeuralScene { World = w, Me = Standing(140), Hazards = h, Seat = 0 }, c, logits, 0, 4); return NeuralGuard.Steps; } finally { NeuralGuard.MaxSteps = cap; }
        }
        int free = Work(int.MaxValue), held = Work(100);
        Check(free > 2 * (100 + H) && held is >= 100 and <= 100 + H, $"the guard: its work stops at the cap ({held} frames for 100, {free} without)");
        var tied = Ask(HazardKind.Deadly, 0, NeuralMask.Jump | NeuralMask.Dodge);
        Check(tied.c[2] == 0 && tied.c[4] == 0, "the guard: a masked button stays unpressed");
    }

    static readonly BotMacro Idle = new(BotMacro.Kind.Idle);

    /// <summary>The frame an idle archer dies, H: it does not.</summary>
    static int Dies(BotWorld w, BotHazards h, SimArcher a, int seat = 0, int moveX = 0, Action<SimArcher>? end = null)
    {
        var met = h.Start(); int dies = BotSearch.H;
        for (int t = 0; t < BotSearch.H && dies == BotSearch.H; t++) { w.T = t; BotSim.Step(w, ref a, new SimInput { MoveX = moveX }, out _); if (h.Meet(ref a, t, seat, moveX, ref met)) dies = t; }
        w.T = 0; end?.Invoke(a);
        return dies;
    }

    static void Dangers()
    {
        var w = Room(); var h = new BotHazards(); var p = new Vector2[H];
        BotMotion.Constant(new Vector2(60, 222), new Vector2(4f, 0f), p);
        h.Add(HazardKind.Deadly, p, -7f, -7f, 7f, 7f);
        Check(Dies(w, h, Standing(140)) is >= 16 and <= 18, $"a danger coming at 4 px a frame kills when it arrives (frame {Dies(w, h, Standing(140))})");
        Check(Dies(w, h, Standing(30)) == BotSearch.H, "and not the archer behind it");
        var dodging = Standing(140); dodging.Dodging = true; dodging.DodgeEnd = 60; dodging.DodgeCooldown = true; SimArcher after = default;
        Dies(w, h, dodging, 0, 0, a => after = a);
        Check(after.Pos.X > 145f, $"a dodging archer is thrown away, unhurt ({after.Pos})");
        h.Clear(); h.Add(HazardKind.Explosive, p, -7f, -7f, 7f, 7f);
        Check(Dies(w, h, dodging) < BotSearch.H, "an exploding ball kills it all the same");
        h.Clear(); h.Add(HazardKind.Deadly, p, -7f, -7f, 7f, 7f, 1u << 2);
        Check(Dies(w, h, Standing(140), 2) == BotSearch.H && Dies(w, h, Standing(140), 1) < BotSearch.H, "a danger that spares one seat kills the others");
        h.Clear(); h.Add(HazardKind.LavaBelow, Still(0, 228), 0f, 0f, 320f, 12f);
        Check(Dies(w, h, Standing(140)) == 0 && Dies(w, h, Standing(140, 210f) with { OnGround = false }) > 0, "the lava burns who stands in it");
        // A falling orb from above, and the same orb below the archer's centre.
        BotMotion.Constant(new Vector2(140, 190), new Vector2(0f, 4f), p); h.Clear(); h.Add(HazardKind.FallingOrb, p, -6f, -4f, 6f, 4f);
        Check(Dies(w, h, Standing(140)) < 12, "a falling orb kills from above");
        BotMotion.Constant(new Vector2(140, 224), Vector2.Zero, p); h.Clear(); h.Add(HazardKind.FallingOrb, p, -6f, -4f, 6f, 4f);
        Check(Dies(w, h, Standing(140)) == BotSearch.H, "and not from below");
        // A ghost: kills who walks into it, dies under who lands on it.
        BotMotion.Constant(new Vector2(140, 222), Vector2.Zero, p); h.Clear(); h.Add(HazardKind.Ghost, p, -4f, -4f, 4f, 4f);
        Check(Dies(w, h, Standing(140)) == 0, "a ghost kills who stands in it");
        var lands = new SimArcher { Pos = new Vector2(140, 190), Speed = new Vector2(0f, 2f), Facing = 1 }; var metGhost = h.Start(); bool died = false, up = false;
        for (int t = 0; t < H && !up; t++) { BotSim.Step(w, ref lands, default, out _); died |= h.Meet(ref lands, t, 0, 0, ref metGhost); up = lands.Speed.Y < -1f; }
        Check(!died && up && metGhost.Dropped != 0, "a ghost: who lands on it kills it and bounces");
        // A hanging orb: the archer falling on it bounces, once.
        h.Clear(); h.Add(HazardKind.Orb, Still(140, 150), -6f, -4f, 6f, 4f);
        var falling = new SimArcher { Pos = new Vector2(140, 130), Speed = new Vector2(0f, 2f), Facing = 1 }; float highest = 1000f; var met = h.Start(); int bounces = 0;
        for (int t = 0; t < 30; t++) { float was = falling.Speed.Y; BotSim.Step(w, ref falling, default, out _); h.Meet(ref falling, t, 0, 0, ref met); if (was > 0f && falling.Speed.Y < -3f) bounces++; if (t > 8) highest = Math.Min(highest, falling.Pos.Y); }
        Check(bounces == 1 && highest < 128f, $"a hanging orb throws the archer up once ({bounces}, up to {highest})");
        // The ghost: 1.2 px a frame at first, it follows its archer only.
        h.Clear(); h.GhostTarget = 0; h.GhostAt = new Vector2(120, 222); h.GhostSpeed = new Vector2(1.2f, 0f); h.GhostPush = 0.06f; h.GhostMax = 1.2f;
        Check(Dies(w, h, Standing(140)) is > 4 and < 12 && Dies(w, h, Standing(140), 1) == BotSearch.H && Dies(w, h, Standing(140), 0, 1) == BotSearch.H, "the chalice's ghost reaches an archer that waits, not one that runs");
        // Across the border.
        h.Clear(); h.Add(HazardKind.Deadly, Still(318, 222), -7f, -7f, 7f, 7f);
        Check(Dies(w, h, Standing(4)) == 0, "a danger across the right border kills on the left");
    }

    static float Jump(BotWorld w, SimArcher a)
    {
        float top = a.Pos.Y;
        for (int t = 0; t < 40; t++) { BotSim.Step(w, ref a, new SimInput { Jump = true, JumpPressed = t == 0 }, out _); top = Math.Min(top, a.Pos.Y); }
        return top;
    }

    static void Floors()
    {
        var w = Room(); w.AddMover(Still(100, 200), 0f, 0f, 40f, 10f, pad: true); w.AddMover(Still(200, 200), 0f, 0f, 40f, 10f);
        foreach (bool walls in new[] { false, true })
        {
            float pad = 192f - Jump(w, Standing(120, 200f) with { Walls = walls }), block = 192f - Jump(w, Standing(220, 200f) with { Walls = walls });
            // Half gravity up to speed 1, held: v^2 / 0.3 is about 34 px at 3.2 and 61 at 4.3.
            Check(block is > 30 and < 40 && pad is > 55 and < 68, $"a jump pad throws higher (walls {walls}: {pad:0} px, {block:0} from a block)");
        }
        w = Room(); w.AddFloor(BotWorld.Floor.Coals, 100f, 150f, 230f);
        var a = Standing(120); BotSim.Step(w, ref a, default, out _);
        Check(Is(a.Speed.Y, -2.24f) && !a.OnGround, $"hot coals throw the archer up ({a.Speed.Y})");
        a = Standing(200); BotSim.Step(w, ref a, default, out _);
        Check(a.OnGround, "and not beside them");
        w = Room(); w.AddFloor(BotWorld.Floor.Ice, 0f, 160f, 230f);
        float Slides(float x) { var s = Standing(x); s.Speed.X = 1.5f; for (int t = 0; t < 20; t++) BotSim.Step(w, ref s, default, out _); return s.Pos.X - x; }
        Check(Slides(50) > 25f && Slides(200) < 8f, $"ice: letting go does not stop ({Slides(50):0.0} px, {Slides(200):0.0} on a floor)");
        // The variants an archer carries with it.
        float Slips(float x, sbyte floors) { var s = Standing(x) with { Floors = floors }; s.Speed.X = 1.5f; for (int t = 0; t < 20; t++) BotSim.Step(w, ref s, default, out _); return s.Pos.X - x; }
        Check(Slips(50, -1) < 8f && Slips(200, 1) > 25f, "variants: no floor slips, every floor slips");
        w = Room();
        float Dodges(SimArcher s) { float x = s.Pos.X; for (int t = 0; t < 10; t++) BotSim.Step(w, ref s, new SimInput { DodgePressed = t == 0, DodgeCheck = true, Aim = new Vector2(1, 0) }, out _); return s.Pos.X - x; }
        float plain = Dodges(Standing(100)), far = Dodges(Standing(100) with { FarDodge = true }), none = Dodges(Standing(100) with { NoDodge = true, DodgeCooldown = true });
        Check(Is(far / plain, 1.8f, 0.1f) && none == 0f, $"variants: a dodge that goes further, none at all ({plain:0} px, {far:0}, {none:0})");
        var clumsy = Standing(100) with { Clumsy = true }; BotSim.Step(w, ref clumsy, new SimInput { DodgePressed = true, DodgeCheck = true }, out _);
        Check(clumsy.Dodging && clumsy.Arrows == Standing(100).Arrows - 1, "variants: a clumsy archer's dodge drops an arrow");
        float Weighs(int arrows, bool heavy) { var s = Standing(100) with { Arrows = arrows, Heavy = heavy }; for (int t = 0; t < 30; t++) BotSim.Step(w, ref s, new SimInput { MoveX = 1 }, out _); return s.Speed.X; }
        Check(Is(Weighs(4, true), 1f) && Is(Weighs(4, false), 1.5f) && Is(Weighs(0, true), 1.5f), "variants: arrows weigh");
        float Rises(byte air, bool walls, bool twice = true) { var s = new SimArcher { Pos = new Vector2(100, 150), Speed = new Vector2(1.5f, 0f), Facing = 1, AirJump = air, Walls = walls }; for (int t = 0; t < 12; t++) BotSim.Step(w, ref s, new SimInput { JumpPressed = t == 0 || twice && t == 6, Jump = true, MoveX = -1 }, out _); return s.Pos.Y; }
        Check(Rises(2, false) < 135f && Is(Rises(2, true), Rises(2, false)) && Rises(1, false) > 150f && Rises(0, true) > 150f
            && Is(Rises(2, false), Rises(2, false, false)) && Is(Rises(2, true), Rises(2, true, false)), $"variants: one more jump in the air, one only ({Rises(2, false):0}, {Rises(2, false, false):0} pressed once, {Rises(1, false):0} without)");
        w = Room(); w.AddFloor(BotWorld.Floor.Mud, 0f, 160f, 230f);
        float Runs(float x) { var s = Standing(x); for (int t = 0; t < 30; t++) BotSim.Step(w, ref s, new SimInput { MoveX = 1 }, out _); return s.Pos.X - x; }
        Check(Is(Runs(50) / Runs(200), 0.42f, 0.05f), $"mud: slower ({Runs(50):0.0} px, {Runs(200):0.0} on a floor)");
    }

    static void Rafts()
    {
        var w = Room(); var p = new Vector2[H]; BotMotion.Constant(new Vector2(100, 150), new Vector2(0.5f, 0f), p); w.AddRaft(p, 0f, 0f, 40f, 5f);
        var a = new SimArcher { Pos = new Vector2(120, 130), Speed = new Vector2(0f, 2f), Facing = 1 };
        for (int t = 0; t < 20; t++) { w.T = t; BotSim.Step(w, ref a, default, out _); }
        Check(a.OnGround && Is(a.Pos.Y, 142f), $"an archer lands on a moving platform ({a.Pos})");
        w.T = 0; w.RiddenBy(116f, 124f, 150f, 3, out var by);
        Check(Is(by.X, 0.5f), "and it carries him");
        a = new SimArcher { Pos = new Vector2(120, 170), Speed = new Vector2(0f, -3.2f), CanVarJump = true, Facing = 1 }; float top = 999f;
        for (int t = 0; t < 15; t++) { w.T = t; BotSim.Step(w, ref a, new SimInput { Jump = true }, out _); top = Math.Min(top, a.Pos.Y); }
        Check(top < 142f, $"from below he goes through ({top})");
        w.T = 0;
        Check(!w.MoverBox(100f, 148f, 140f, 160f, 0), "and it crushes nobody");
    }

    /// <summary>Calc.Floor cuts the decimals: above the top edge or left of the left one, that is a pixel from rounding down.</summary>
    static void BlastPoint()
    {
        var w = new BotWorld(new bool[768], new bool[768]);
        Vector2 At(float x, float y, float dx, float dy) => BotBlast.Centre(w, new Vector2(x, y), new Vector2(dx, dy), BotBlast.GameBackPx);
        Vector2 top = At(100.5f, 4.6f, 0f, 1f), left = At(4.6f, 100.5f, 1f, 0f), inside = At(100.5f, 60.6f, 0f, 1f);
        Check(top == new Vector2(100f, 235f) && left == new Vector2(315f, 100f) && inside == new Vector2(100f, 50f), $"a bomb arrow's blast point past the top or left edge, as the game cuts it ({top}; {left}; inside {inside})");
    }

    static void Balls()
    {
        foreach (int ping in new[] { 0, 6 })
        {
            Guard.Result blind = Guard.Play(400, 1, false, false, ping), sees = Guard.Play(400, 1, true, false, ping);
            Check(blind.Deaths >= 20 && sees.Deaths * 4 <= blind.Deaths && sees.WorstSteps <= NeuralGuard.MaxSteps + BotBoxes.Horizon, $"SYNAPSE among moving balls, buttons {ping} frames late: dies {sees.Deaths} times in 400, {blind.Deaths} without the guard ({sees.Guarded} decisions changed, {sees.Frames} frames, slowest {sees.WorstMs:0.0} ms)");
            // What the guard gave before its shared frames, without a cap (same rooms): sharing them saves work and changes nothing.
            var (deaths, guarded, asked) = ping == 0 ? (18, 1482, 58589) : (15, 1225, 58686);
            Check(sees.Deaths == deaths && sees.Guarded == guarded && sees.Frames / 4 == asked, $"the guard's shared frames change no decision, buttons {ping} late ({sees.Deaths} deaths for {deaths}, {sees.Guarded} changed for {guarded}, {sees.Frames / 4} asked for {asked})");
        }
    }

    static void Unknown()
    {
        Check(BotStrategy.ContestIn(["botsync", "chestrace:duel.a"], "duel.a") && !BotStrategy.ContestIn(["botsync", "chestrace:duel.a"], "duel.b") && BotStrategy.ContestIn(["chestrace"], "duel.b") && !BotStrategy.ContestIn([""], "duel.a"), "a trial can be one bot's alone");
        var wrong = AnyMap.Run(60, 1);
        foreach (var l in wrong) Console.WriteLine("     " + l);
        Check(wrong.Count == 0, $"any map: a plan for every shipped search bot on drawn levels of {AnyMap.Shapes.Length} shapes ({wrong.Count} failures)");
        Guard.Result none = Guard.Play(5, 1, false, true), far = Guard.Play(5, 1, true, true);
        Check(none.Buttons == far.Buttons && far.Guarded == 0, "SYNAPSE plays the same buttons when no danger is near");
        foreach (var (who, bad) in new[] { ("the policy network", AnyMap.Neural(60, 1)), ("ECHO", AnyMap.Echo(60, 1)), ("NOVA", AnyMap.Nova(20, 1)) })
        {
            foreach (var l in bad) Console.WriteLine("     " + l);
            Check(bad.Count == 0, $"any map: {who} gives buttons on every shape ({bad.Count} failures)");
        }
        var maps = AnyMap.Maps(20); foreach (var l in maps) Console.WriteLine("     " + l);
        var ghosts = AnyMap.Ghosts(20, 5); foreach (string line in ghosts) Console.WriteLine("  " + line);
        Check(ghosts.Count == 0, $"any map: a ghost gets to any tile it can reach ({ghosts.Count} failures)");
        Check(maps.Count == 0, $"any map: its travel times are made ({maps.Count} failures)");
    }

    // ------------------------------------------------------------ the search
    static BotSearch Search(BotWorld w, in SimArcher me, Action<BotSearch>? add = null)
    {
        return Again(new BotSearch { ModelsWalls = true, Macros = BotMacro.WithAerial(BotMacro.Aerial.None, walls: true), NodeBudget = 100000 }, w, me, add);
    }
    static BotSearch Again(BotSearch s, BotWorld w, in SimArcher me, Action<BotSearch>? add = null)
    {
        s.Begin(w, me); s.Seat = 0; add?.Invoke(s);
        s.Run(false, false, null, 0, null);
        return s;
    }
    static (float idle, int bestDeath, int idleDeath) Judge(BotSearch s)
    {
        int best = -1, idle = -1;
        for (int c = 0; c < s.CandCount; c++) { if (!s.Searched[c]) continue; if (best < 0 || s.Score[c] > s.Score[best]) best = c; if (s.Cands[c].What == BotMacro.Kind.Idle) idle = c; }
        return (s.Score[idle], s.RunOf(best).DeathAt, s.RunOf(idle).DeathAt);
    }

    static void Choices()
    {
        var w = Room(); var p = new Vector2[H];
        var calm = Judge(Search(w, Standing(140)));
        Check(calm.idleDeath == BotSearch.H, "the search: standing still is safe in an empty room");
        var used = Search(w, Standing(140), s => { BotMotion.Constant(new Vector2(60, 222), new Vector2(4f, 0f), p); s.Hazards.Add(HazardKind.Deadly, p, -7f, -7f, 7f, 7f); }); var ball = Judge(used);
        Check(ball.idleDeath < BotSearch.H && ball.bestDeath == BotSearch.H, $"the search: a ball arrives, it does not stand still (idle dies at {ball.idleDeath}, the best line {ball.bestDeath})");
        var again = Judge(Again(used, w, Standing(140)));
        Check(again.idle == calm.idle && again.idleDeath == BotSearch.H, "the search: Begin forgets the last level's dangers");
        // The same search was seat 0's just before. A danger that spares seat 0 (its own) must not spare an archer whose seat was not given.
        used.Begin(w, Standing(140)); used.Hazards.Add(HazardKind.Deadly, p, -7f, -7f, 7f, 7f, 1u); used.Run(false, false, null, 0, null); int unknown = Judge(used).idleDeath;
        int spared = Judge(Again(used, w, Standing(140), s => s.Hazards.Add(HazardKind.Deadly, p, -7f, -7f, 7f, 7f, 1u))).idleDeath;
        Check(unknown < BotSearch.H && spared == BotSearch.H, $"the search: Begin forgets whose seat it played (dies at {unknown}; seat 0, spared: {spared})");
        // The 17th block falls on the archer: the 16 before it are far away.
        w = Room(); for (int k = 0; k < 16; k++) w.AddMover(Still(10 * k, 20), 0f, 0f, 10f, 10f);
        BotMotion.Constant(new Vector2(130, 130), new Vector2(0f, 4f), p); w.AddMover(p, 0f, 0f, 20f, 20f);
        var crushed = Judge(Search(w, Standing(140)));
        Check(crushed.idleDeath < BotSearch.H && crushed.bestDeath == BotSearch.H, $"the search: a 17th block crushes (idle dies at {crushed.idleDeath}, the best line {crushed.bestDeath})");
        // An exploding orb hangs over the archer that jumps into it: it goes off on the way down.
        w = Room();
        var orb = Search(w, Standing(140), s => { s.ModelsBlasts = true; s.Hazards.Add(HazardKind.Orb, Still(140, 195), -6f, -4f, 6f, 4f, 0, 14, new Vector2(140, 215)); });
        int jump = Array.FindIndex(orb.Cands, m => m.What == BotMacro.Kind.JumpHeld && m.Dx == 0);
        Check(orb.RunOf(jump).DeathAt < BotSearch.H && Judge(orb).bestDeath == BotSearch.H, $"the search: jumping into an exploding orb is death (frame {orb.RunOf(jump).DeathAt})");
        // Falling on a floor that kills, the dodge spent: only a second jump in the air is a way out.
        (float, int bestDeath, int idleDeath) Falls(byte air) => Judge(Search(Room(), new SimArcher { Pos = new Vector2(140, 170), Speed = new Vector2(0f, 2f), Facing = 1, DodgeCooldown = true, NoDodge = true, AirJump = air }, s => s.Hazards.Add(HazardKind.Deadly, Still(160, 226), -160f, 0f, 160f, 14f)));
        var once = Falls(1); var again2 = Falls(2);
        Check(once.bestDeath < BotSearch.H && again2.idleDeath < BotSearch.H && again2.bestDeath == BotSearch.H, $"the search: it jumps again in the air to save itself (the best line {once.bestDeath} without, {again2.bestDeath} with)");
        // Two dangers side by side, an enemy that ignores nothing either: the enemy's run dies of the level too.
        w = Room();
        var foe = Search(w, Standing(40), s => { s.AddFoe(Standing(240), seat: 1); s.Hazards.Add(HazardKind.Deadly, Still(240, 222), -7f, -7f, 7f, 7f); });
        Check(foe.ReplyOf(0).DeathAt == 0, "the search: the level kills the enemy as well");
    }
}
