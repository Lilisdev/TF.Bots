using System;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>What lies in a level and what the arrows do, against figures worked out from the game's rules (docs/things.md).</summary>
static partial class Program
{
    static void Lives()
    {
        Check(BotLives.Takes(true, new[] { 3, 0, 0, 0 }) && BotLives.Takes(true, new[] { 0, 0, 2, 0 }), "co-op: a bot out of lives takes one of the other archer's");
        Check(!BotLives.Takes(true, new[] { 1, 0, 0, 0 }) && !BotLives.Takes(true, new[] { 1, 0, 4, 0 }), "co-op: never the last one of the archer the game takes it from");
        Check(!BotLives.Takes(false, new[] { 3, 0, 0, 0 }) && !BotLives.Takes(true, new int[4]), "co-op: no life taken before the game allows it, or when there is none");
    }

    static void Bosses()
    {
        var b = new BotBeams(); var at = new Vector2(160, 100);
        b.Add(at, new Vector2(1f, 0f), false, 10);
        Check(!b.Kills(new Vector2(220, 100), false, 9) && b.Kills(new Vector2(220, 100), false, 10), "co-op: a beam burns once its time has come");
        Check(!b.Kills(new Vector2(100, 100), false, 10), "co-op: a beam to one side leaves the other alone");
        Check(!b.Kills(new Vector2(220, 80), false, 10) && !b.Kills(new Vector2(220, 115), false, 10) && b.Kills(new Vector2(220, 90), false, 10), "co-op: over and under a beam one is safe");
        Check(b.Kills(new Vector2(220, 109), false, 10) && !b.Kills(new Vector2(220, 109), true, 10), "co-op: a beam passes over a ducking archer");
        b.Clear(); b.Add(at, new Vector2(0f, 1f), true, 0);
        Check(b.Kills(new Vector2(165, 40), false, 0) && b.Kills(new Vector2(165, 180), false, 0) && !b.Kills(new Vector2(175, 40), false, 0), "co-op: a beam to both sides, straight up and down");
        b.Clear(); b.Rise(80f, 230f, 20); var on = new Vector2(80, 222);
        Check(!b.Kills(on, false, 19) && b.Kills(on, false, 20) && b.Kills(on, false, 110) && !b.Kills(on, false, 111), "co-op: a tentacle kills from when it comes out until it is back");
        Check(!b.Kills(new Vector2(92, 222), false, 30) && !b.Kills(new Vector2(68, 222), false, 30) && b.Kills(new Vector2(91, 222), false, 30), "co-op: beside a tentacle one is safe");
        Check(!b.Kills(new Vector2(80, 180), false, 20) && b.Kills(new Vector2(80, 180), false, 40) && b.Kills(new Vector2(80, 100), false, 80) && !b.Kills(new Vector2(80, 85), false, 80), "co-op: a tentacle grows, up to 140 px");
        b.Clear(); b.Rise(80f, 230f, -50);
        Check(b.Count == 1 && b.Kills(new Vector2(80, 110), false, 0) && !b.Kills(on, false, 41), "co-op: a tentacle already out is followed too");
        Check(BotBeams.ShieldKills(new Vector2(30, 0), 0f) && !BotBeams.ShieldKills(new Vector2(-30, 0), 0f) && !BotBeams.ShieldKills(new Vector2(40, 0), 0f), "co-op: a boss's shield kills on its side only, and close");
        Check(BotBeams.ShieldKills(new Vector2(-30, 1), -MathF.PI + 0.1f) && BotBeams.Covered(new Vector2(-30, 1), 7f * MathF.PI) && !BotBeams.Covered(new Vector2(30, 1), 7f * MathF.PI), "co-op: a shield that has turned round more than once");
    }

    static void Things() { Lives(); Bosses(); Loot(); Bombs(); Arrows(); Prisms(); Worn(); Steps(); }

    static void Steps()
    {
        int Plans(float step, int steps, out int gap)
        {
            float since = 0f; int n = 0, last = 0; gap = 0;
            for (int k = 1; k <= steps; k++) if (BotFrames.Over(ref since, step)) { n++; gap = Math.Max(gap, k - last); last = k; }
            return n;
        }
        foreach (int hz in new[] { 60, 75, 100, 120, 144, 165, 240 })
        {
            int n = Plans(60f / hz, 10 * hz, out int gap);
            Check(BotFrames.Playable(60f / hz) && n is >= 598 and <= 602 && gap <= hz / 60 + 1, $"steps: the search plans 60 times a second on a {hz} Hz screen ({n} in 10 s, {gap} steps apart at most)");
        }
        // A minute of a slow machine's steps, then an orb: half steps, a plan every other one from the first.
        float late = 0f; int whole = 0, half = 0, row = 0, most = 0;
        for (int k = 0; k < 3600; k++) if (BotFrames.Over(ref late, 1f + 1f / 120f)) whole++;
        for (int k = 0; k < 120; k++) if (BotFrames.Over(ref late, 0.5f)) { half++; most = Math.Max(most, ++row); } else row = 0;
        Check(whole == 3600 && half == 60 && most == 1, $"steps: nothing piles up on a slow machine ({whole} plans in 3600 steps, then {half} in 120 half steps, {most} in a row)");
        Check(Plans(0.985f, 600, out int apart) == 600 && apart == 1 && BotFrames.Playable(1.0083f) && !BotFrames.Playable(1.2f)
            && Plans(0.4925f, 1200, out int two) == 600 && two == 2, "steps: one a little short of a frame is a frame, and so are two halves");
    }

    static void Loot()
    {
        bool Takes(LootKind k, bool room = true, bool shield = false, bool wings = false, bool boots = false, bool mirror = false) => BotLoot.Takes(k, room, shield, wings, boots, mirror);
        Check(Takes(LootKind.Shield) && !Takes(LootKind.Shield, shield: true) && Takes(LootKind.Shield, wings: true, boots: true, mirror: true), "loot: a second shield is left where it is");
        Check(Takes(LootKind.Wings, shield: true) && !Takes(LootKind.Wings, wings: true), "loot: second wings too");
        Check(Takes(LootKind.Boots) && !Takes(LootKind.Boots, boots: true) && !Takes(LootKind.Mirror, mirror: true), "loot: second boots and a second mirror too");
        Check(Takes(LootKind.Arrows) && !Takes(LootKind.Arrows, room: false) && Takes(LootKind.Other, false, true, true, true, true), "loot: arrows want room in the quiver, an orb wants nothing");
        Check(!BotLoot.Lies(ArrowKind.Bomb, true, false, false) && !BotLoot.Lies(ArrowKind.SuperBomb, true, false, false) && BotLoot.Lies(ArrowKind.Bomb, false, false, false), "loot: a lit bomb arrow is no arrow to pick up");
        Check(!BotLoot.Lies(ArrowKind.Bramble, false, true, false) && BotLoot.Lies(ArrowKind.Bramble, false, false, false), "loot: nor a bramble arrow among its brambles");
        Check(!BotLoot.Lies(ArrowKind.Trigger, false, false, true) && BotLoot.Lies(ArrowKind.Trigger, false, false, false), "loot: nor a trigger arrow still armed");
    }

    static void Bombs()
    {
        Check(BotLoot.BombIn(true, 30f) == 70 && BotLoot.BombIn(true, 0.5f) == 41 && BotLoot.BombIn(false, 12f) == 12, "a bomb out of a chest: 30 frames to come out, 40 to go off");
        var w = Room(); var h = new BotHazards(); h.AddBomb(new Vector2(140, 214), 20);
        int near = Dies(w, h, Standing(140)), far = Dies(w, h, Standing(190)), slow = Dies(w, h, Standing(140) with { Dodging = true, DodgeEnd = 40 });
        Check(near is >= 19 and <= 21 && far == BotSearch.H && slow < BotSearch.H, $"a bomb kills who is near when it goes off, dodging or not, not before ({near}, {slow}) nor farther ({far})");
        var f = new BotFuses(); var spot = new Vector2(140, 214); f.Add(spot, 20);
        Check(!f.Kills(w, spot, false, 18) && f.Kills(w, spot, false, 19) && f.Kills(w, spot, true, 21) && !f.Kills(w, spot, false, 22) && !f.Kills(w, new Vector2(190, 214), false, 20), "co-op: a blast to come kills around its frame only, and near only");
        f.Clear(); f.Add(spot, 20, true); Check(f.Kills(w, new Vector2(190, 214), false, 20) && !f.Kills(w, new Vector2(170, 184), false, 20), "co-op: a super bomb's blast is a cross");
        var slid = BotFuses.Slowing(w, new Vector2(100, 100), new Vector2(1f, 0f), 0.15f, 30); var stopped = BotFuses.Slowing(w, new Vector2(100, 215), new Vector2(0f, 3f), 0f, 30); var fell = BotFuses.Falling(w, new Vector2(100, 100), default, 10);
        Check(slid.X is > 102.8f and < 102.9f && stopped.Y is > 215f and < 230f && fell.Y is > 112.3f and < 112.5f, $"co-op: where a monster blows up: it slows down, a floor stops it, a bat falls ({slid.X}, {stopped.Y}, {fell.Y})");
        // From 60 to the archer at 100 at 2.5 a frame: its box is met after 13 frames, 0-based 12 (one pixel allowed).
        var stand = new Vector2(100, 100); var right = new Vector2(1f, 0f);
        int First(Vector2 who, int from = 0) { for (int t = from; t < 36; t++) if (f.Kills(w, who, false, t)) return t; return -1; }
        f.Clear(); f.Missile(w, new Vector2(60, 100), right, 2.5f, 0, 0, BotFuses.MageTurn, null, 36); int met = First(stand);
        f.Clear(); f.Missile(w, new Vector2(60, 100), right, 2.5f, 0, 14, BotFuses.MageTurn, null, 36); int young = First(stand);
        Check(met == 12 && young == 14, $"co-op: a missile blows up on who it touches, once it can ({met}, {young})");
        // Half a degree a frame: about 3 pixels lower when it gets there, just enough to touch who straight on passes over.
        f.Clear(); f.Missile(w, new Vector2(60, 100), right, 2.5f, 0, 0, BotFuses.MageTurn, null, 36); bool aside = First(new Vector2(100, 113)) >= 0;
        f.Clear(); f.Missile(w, new Vector2(60, 100), right, 2.5f, 0, 0, BotFuses.MageTurn, new Vector2(100, 113), 36);
        Check(!aside && First(new Vector2(100, 113)) >= 0, "co-op: a missile turns toward its target");
        // Down on the floor (its top at 230): 8 frames to it, then it slides, or blows up beside it.
        var down = new Vector2(0.6f, 0.8f); var beside = new Vector2(150, 222);
        f.Clear(); f.Missile(w, new Vector2(120, 210), down, 2.5f, 36, 36, 0f, null, 36); bool slides = First(beside) < 0;
        f.Clear(); f.Missile(w, new Vector2(120, 210), down, 2.5f, 0, 36, 0f, null, 36); int wall = First(beside);
        Check(slides && wall is >= 6 and <= 9, $"co-op: a young missile slides along a wall, an older one blows up on it ({slides}, {wall})");
        f.Clear(); f.ReaperBomb(w, stand, default, 10, 36); int soon = First(new Vector2(125, 100));
        f.Clear(); f.ReaperBomb(w, stand, new Vector2(0.032f * 5, 0f), -1, 36); int later = First(new Vector2(125, 100)); bool touched = First(stand) == 0;
        Check(soon is >= 9 and <= 10 && later is >= 23 and <= 26 && touched, $"co-op: the Reaper's bomb goes off 20 frames after it stopped, or when touched ({soon}, {later}, {touched})");
        f.Clear(); bool none = !f.AnyZone && f.Inside(stand) == 0f; f.Around(stand, 30f);
        Check(none && f.AnyZone && f.Count == 0 && f.Inside(stand) is > 76f and < 78f && f.Inside(new Vector2(170, 100)) is > 6f and < 8f && f.Inside(new Vector2(180, 100)) == 0f && !f.Kills(w, stand, false, 5), "co-op: around a dying boss the bot is pushed away, not told it dies");
        h.Clear(); h.AddBomb(new Vector2(140, 214), BotBoxes.Horizon + 5);
        Check(!h.Any, "a bomb that goes off later than the bots look is not there yet");
    }

    /// <summary>Where an arrow shot from (60, 100) to the right is, frame by frame, with an archer standing at <paramref name="to"/>.</summary>
    static System.Collections.Generic.List<Vector2> Flight(BotWorld w, ArrowKind kind, Vector2 to, int frames, float counter = 25f, int turnCd = 0)
    {
        var path = new System.Collections.Generic.List<Vector2>();
        BotSpecials.Predict(w, kind, new Vector2(60, 100), BotSpecials.ShotSpeed(kind, new Vector2(1, 0)), counter, 0, 0, 0, turnCd, new[] { to }, frames, path);
        return path;
    }

    static BotWorld Wall(int x, int y, int w, int h, bool thru = false)
    {
        var solid = new bool[768]; var thrus = new bool[768];
        for (int j = y; j < y + h; j++) for (int i = x; i < x + w; i++) (thru ? thrus : solid)[j * 32 + i] = true;
        return new BotWorld(solid, thrus);
    }

    static void Arrows()
    {
        var open = Wall(0, 0, 0, 0); float Turn(Vector2 v) => MathF.Atan2(v.Y, v.X) * 180f / MathF.PI;
        // The archer 60 px on and 20 lower is 18 degrees off: 2 a frame until it points at it.
        foreach (var kind in new[] { ArrowKind.Normal, ArrowKind.Bomb, ArrowKind.Bramble, ArrowKind.Trigger, ArrowKind.Prism, ArrowKind.Drill })
        {
            var p = Flight(open, kind, new Vector2(120, 120), 15); var first = p[4] - p[3];
            Check(Is(Turn(first), 10f, 0.2f) && Math.Abs(p[14].Y - 120f) < 4f, $"arrows: a {kind} arrow turns 2 degrees a frame toward an archer ({Turn(first):0.0} after 5, at y {p[14].Y:0} by it)");
        }
        var laser = Flight(open, ArrowKind.Laser, new Vector2(120, 120), 5);
        Check(Is(Turn(laser[4] - laser[3]), 5f, 0.2f), $"arrows: a laser turns 1 degree a frame ({Turn(laser[4] - laser[3]):0.0} after 5)");
        Check(Is(Flight(open, ArrowKind.Normal, new Vector2(100, 150), 3)[2].Y, 100f) && Is(Flight(open, ArrowKind.Normal, new Vector2(140, 120), 2)[1].Y, 100f) && Flight(open, ArrowKind.Normal, new Vector2(120, 120), 3, 0f)[2].Y < 101.5f, "arrows: not toward one more than 40 degrees off or 70 px away, nor once it falls");
        Check(Is(Flight(Wall(9, 10, 1, 2), ArrowKind.Normal, new Vector2(120, 125), 5)[4].Y, 100f), "arrows: nor toward one behind a wall");
        Check(Is(Flight(Wall(8, 11, 6, 1, true), ArrowKind.Normal, new Vector2(120, 125), 5)[4].Y, 100f), "arrows: nor one below a jump-through");
        // A jump-through stops what comes down on it, whatever the kind; not what goes up.
        var shelf = Wall(4, 13, 24, 1, true); var far = new Vector2(300, 20);
        string ends = "";
        bool Lands(ArrowKind kind, Vector2 v, float counter, bool lands)
        {
            var path = new System.Collections.Generic.List<Vector2>(); BotSpecials.Predict(shelf, kind, new Vector2(100, lands ? 100 : 160), v, counter, 0, 0, 0, 0, new[] { far }, lands ? 24 : 14, path);
            if (lands) ends += $" {kind} {path.Count} frames, y {path[^1].Y:0}";
            return lands ? path.Count < 24 && path[^1].Y is > 120f and < 130f : path.Count == 14 && path[^1].Y < 125f;
        }
        Check(Lands(ArrowKind.Normal, new Vector2(3, 0), 0f, true) && Lands(ArrowKind.Normal, new Vector2(1, 4), 25f, true) && Lands(ArrowKind.Bolt, new Vector2(1, 4), 25f, true) && Lands(ArrowKind.Feather, new Vector2(1, 6), 25f, true), $"arrows: stopped by a jump-through on the way down ({ends})");
        Check(Lands(ArrowKind.Normal, new Vector2(1, -4), 25f, false) && Lands(ArrowKind.Bolt, new Vector2(1, -4), 25f, false), "arrows: through a jump-through on the way up");
        System.Collections.Generic.List<Vector2> Ray(BotWorld w, Vector2 at, Vector2 v) { var path = new System.Collections.Generic.List<Vector2>(); BotSpecials.Predict(w, ArrowKind.Laser, at, v, 25f, 0, 0, 0, 0, new[] { far }, 10, path); return path; }
        var ray = Ray(Wall(10, 0, 1, 24), new Vector2(60, 100), new Vector2(5, 0)); var back = Ray(Wall(0, 0, 1, 24), new Vector2(33, 100), new Vector2(-5, 0)); var down = Ray(shelf, new Vector2(100, 112), new Vector2(0, 5));
        Check(Is(ray[7].X, 99f) && Is(ray[8].X, 94f) && Is(back[4].X, 11f) && Is(back[5].X, 16f), $"arrows: a laser goes up to the wall, then bounces ({ray[7].X:0}, {ray[8].X:0}; {back[4].X:0}, {back[5].X:0})");
        Check(Is(down[3].Y, 129f) && Is(down[4].Y, 124f), $"arrows: a laser bounces on a jump-through ({down[3].Y:0}, {down[4].Y:0})");
        // In sight by cells: a wall's cell on the line hides, also across the border; the corner of a wall the rounded line passes by does not.
        Check(open.TilesClear(new Vector2(60, 100), new Vector2(50, 30)) && !Wall(8, 0, 1, 24).TilesClear(new Vector2(60, 100), new Vector2(50, 30)) && !Wall(0, 0, 32, 1).TilesClear(new Vector2(100, 230), new Vector2(5, 40)) && !Wall(0, 23, 32, 1).TilesClear(new Vector2(100, 15), new Vector2(5, -40)), "arrows: a wall hides an archer, across the border too");
        // From (61, 109) 40 across and 12 down: rows 10, 10, 11 of columns 6 to 8; the straight line is in row 11 all along column 7.
        Check(Wall(7, 11, 1, 1).TilesClear(new Vector2(61, 109), new Vector2(40, 12)) && !Wall(8, 11, 1, 1).TilesClear(new Vector2(61, 109), new Vector2(40, 12)), "arrows: sight is rounded to cells");
        // A bolt turns at right angles toward an archer straight above, not in its first 6 frames.
        var bolt = Flight(open, ArrowKind.Bolt, new Vector2(90, 20), 12, 25f, BotSpecials.BoltFirstTurn);
        Check(Is(bolt[5].Y, 100f) && bolt[11].Y < 85f, $"arrows: a bolt turns sharply, 6 frames after it is shot at the soonest (y {bolt[5].Y:0}, then {bolt[11].Y:0})");
        Check(Is(Flight(Wall(6, 6, 8, 1), ArrowKind.Bolt, new Vector2(90, 20), 5)[^1].Y, 100f), "arrows: nor toward one it does not see");
        // The way up from (84, 100) to (89, 20) passes 2 px beside a wall whose left side is at 90: in sight, too narrow for the bolt.
        Check(Flight(open, ArrowKind.Bolt, new Vector2(89, 20), 10, 25f, BotSpecials.BoltFirstTurn)[^1].Y < 95f && Is(Flight(Wall(9, 3, 1, 2), ArrowKind.Bolt, new Vector2(89, 20), 10, 25f, BotSpecials.BoltFirstTurn)[^1].Y, 100f), "arrows: nor through a gap too narrow for it");
        // A drill arrow through a wall 10 px thick, and through 20.
        int Out(int thick) { var p = Flight(Wall(10, 0, thick, 24), ArrowKind.Drill, new Vector2(60, 200), 60); return p.FindIndex(q => q.X > 100f + thick * 10f + 3f) - p.FindIndex(q => q.X > 98f); }
        Check(Out(1) is >= 8 and <= 12 && Out(2) is >= 13 and <= 18, $"arrows: a drill goes slowly through a wall ({Out(1)} frames for 10 px, {Out(2)} for 20)");
        // Super Seeking Arrows, Infinite Drills.
        var eager = Wall(0, 0, 0, 0); eager.SeekTurn = 2f; var twice = Flight(eager, ArrowKind.Laser, new Vector2(120, 120), 5);
        Check(Is(Turn(twice[4] - twice[3]), 10f, 0.2f), $"arrows: super seeking ones turn twice as fast ({Turn(twice[4] - twice[3]):0.0} after 5)");
        float Goes(bool on) { var solid = new bool[768]; for (int y = 0; y < 24; y++) solid[y * 32 + 10] = solid[y * 32 + 13] = true; return Flight(new BotWorld(solid, new bool[768]) { DrillsOn = on }, ArrowKind.Drill, new Vector2(60, 200), 60)[^1].X; }
        Check(Goes(false) < 131f && Goes(true) > 145f, $"arrows: an endless drill goes through the next wall too (x {Goes(true):0}, {Goes(false):0})");
        // In the search: an arrow that would pass 12 px over the archer's head turns down on it.
        BotSearch Under(bool homes) => Search(open.SolidAt(5, 235) ? open : Room(), Standing(140), s =>
        {
            s.Homing = homes; var path = new System.Collections.Generic.List<Vector2>(); for (int t = 0; t < 25; t++) path.Add(new Vector2(74 + 4 * t, 202));
            int k = s.AddArrow(path, 1u); s.AddSeekingArrow(k, ArrowKind.Normal, new Vector2(70, 202), new Vector2(4, 0), 25f, 0, 0, 1u);
        });
        var homing = Judge(Under(true)); var straight = Judge(Under(false));
        Check(homing.idleDeath < BotSearch.H && homing.bestDeath == BotSearch.H && straight.idleDeath == BotSearch.H, $"the search: an arrow that homes kills who stands still (frame {homing.idleDeath}), one that flew straight would not");
        // An enemy 20 px away, a little lower: the flat shot is aimed at it.
        var close = Search(Room(), Standing(140) with { Pos = new Vector2(140, 205), OnGround = false, Grace = 0 }, s => s.AddFoe(Standing(160), seat: 1));
        int flat = Array.FindIndex(close.Cands, m => m.What == BotMacro.Kind.Shoot && m.Dx == 1 && m.Dy == 0); var shot = close.RunOf(flat);
        Check(shot.ShotSpeed0.Y > 0.5f && shot.ShotSpeed0.X > 0f && Is(shot.ShotSpeed0.Length(), 4f), $"the search: a shot at an enemy 20 px away goes straight at it ({shot.ShotSpeed0})");
    }

    static void Prisms()
    {
        BotSearch Prism(BotMacro move, out BotRun run)
        {
            var s = Search(Room(), Standing(140), s =>
            {
                s.ModelsSpecials = BotSearch.SpecialBit(ArrowKind.Prism); s.Homing = false;
                var path = new System.Collections.Generic.List<Vector2>(); for (int t = 0; t < 25; t++) path.Add(new Vector2(104 + 4 * t, 222));
                s.MarkPrism(s.AddArrow(path, 1u, ArrowKind.Prism));
            });
            run = s.RunOf(Array.FindIndex(s.Cands, m => m.What == move.What && m.Dx == move.Dx && m.Dy == move.Dy)); return s;
        }
        Prism(new BotMacro(BotMacro.Kind.Idle), out var idle); Prism(new BotMacro(BotMacro.Kind.Dodge, -1, 0), out var dodge);
        Check(idle.DeathAt < 12, $"prism: it kills who stands there (frame {idle.DeathAt})");
        Check(dodge.DeathAt == BotSearch.H && dodge.Gain == 0 && dodge.End.CageLeft > 60, $"prism: who catches it in a dodge lives, in a cage, no arrow richer ({dodge.End.CageLeft} frames left)");
        var still = Standing(140) with { Dodging = true, DodgeEnd = 18, Speed = new Vector2(5f, 0f), Held = BotSim.CatchHold, Grace = 0 }; float from = still.Pos.X; var held = Room();
        for (int t = 0; t < 10; t++) BotSim.Step(held, ref still, default, out _);
        float stayed = still.Pos.X; BotSim.Step(held, ref still, default, out _);
        Check(Is(stayed, from) && still.Pos.X > from + 0.5f, $"a dodge that catches an arrow hangs there 10 frames ({stayed - from:0.0} px, then {still.Pos.X - stayed:0.0})");
        var a = Standing(140); BotSim.Cage(ref a); var w = Room();
        for (int t = 0; t < 60; t++) BotSim.Step(w, ref a, new SimInput { MoveX = 1 }, out _);
        Check(Is(a.Pos.X, 151f), $"prism: its captive does not leave the cage (x {a.Pos.X})");
        for (int t = 0; t < 80; t++) BotSim.Step(w, ref a, new SimInput { MoveX = 1 }, out _);
        Check(a.Pos.X > 160f, "prism: until it breaks");
    }

    static void Worn()
    {
        foreach (bool walls in new[] { false, true })
        {
            float Runs(bool boots) { var a = Standing(60) with { Boots = boots, Walls = walls }; var w = Room(); for (int t = 0; t < 40; t++) BotSim.Step(w, ref a, new SimInput { MoveX = 1 }, out _); return a.Speed.X; }
            Check(Is(Runs(true), 2.1f) && Is(Runs(false), 1.5f), $"speed boots: 1.4 times as fast (walls {walls}: {Runs(true)}, {Runs(false)} without)");
            SimArcher Falls(bool wings, bool press)
            {
                var a = Standing(140) with { Pos = new Vector2(140, 60), OnGround = false, Grace = 0, Wings = wings, Walls = walls }; var w = Room();
                for (int t = 0; t < 40; t++) BotSim.Step(w, ref a, new SimInput { Jump = true, JumpPressed = press && t == 10 }, out _);
                return a;
            }
            Check(Is(Falls(true, false).Speed.Y, 0.8f) && Is(Falls(false, false).Speed.Y, 2.8f), $"wings: JUMP held glides (walls {walls}: {Falls(true, false).Speed.Y}, {Falls(false, false).Speed.Y} without)");
            Check(Falls(true, true).Pos.Y < Falls(true, false).Pos.Y - 20f && Is(Falls(false, true).Pos.Y, Falls(false, false).Pos.Y), $"wings: a jump in the air is a flap (walls {walls}: {Falls(true, true).Pos.Y:0} px, {Falls(true, false).Pos.Y:0} gliding)");
        }
        foreach (bool walls in new[] { false, true })
        {
            var a = Standing(140, 226f) with { Speed = new Vector2(1.5f, 2.8f), OnGround = false, Grace = 0, Walls = walls }; var w = Room(); int t = 0;
            for (; t < 5 && !a.OnGround; t++) BotSim.Step(w, ref a, new SimInput { MoveX = 1 }, out _);
            Check(a.OnGround && Is(a.Speed.X, 0.6f, 0.02f), $"landing: a full fall leaves 40 % of the sideways speed (walls {walls}: {a.Speed.X:0.00} of 1.5)");
        }
        var by = Wall(16, 0, 1, 24); var slide = new SimArcher { Pos = new Vector2(155, 60), Facing = 1, Walls = true }; var fly = slide with { Wings = true };
        for (int t = 0; t < 30; t++) { BotSim.Step(by, ref slide, new SimInput { MoveX = 1 }, out _); BotSim.Step(by, ref fly, new SimInput { MoveX = 1 }, out _); }
        Check(slide.Speed.Y < 1f && Is(fly.Speed.Y, 2.8f), $"wings: no sliding down a wall ({fly.Speed.Y}, {slide.Speed.Y} without)");
    }
}
