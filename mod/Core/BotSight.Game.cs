using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>What a bot with a reaction time (BotEyes) knows of a running level. After every update the level is
/// written down while such a bot is seated; the bot reads the record as old as the delay drawn for it, carried forward
/// by as much as it chooses to anticipate. Records go by the level's own frame counter.</summary>
internal sealed class BotSight
{
    internal struct Archer { public Player Who; public int Index; public SimArcher A; public BlastKind Blast; public ArrowKind Shot; }
    internal struct Flight { public Arrow Of; public BotEyes.Arrow E; public int CannotHit; public bool Dangerous, Pickup, AntiGravity, Homes; public Vector2 Heading; }
    internal struct Patch { public Vector2 At, Half; public int From; public float Radius; }

    sealed class Record
    {
        public float Frame; public bool Used;
        public readonly List<Archer> Archers = new(); public readonly List<Flight> Arrows = new(); public readonly List<Patch> Brambles = new();
        public readonly List<Vector2> Chests = new(), Pickups = new();
    }

    // At 240 updates a second, four records a frame.
    static readonly Record[] records = NewRecords(); static int newest = -1; static Level? of;
    static Record[] NewRecords() { var r = new Record[BotEyes.MaxFrames * 4 + 8]; for (int i = 0; i < r.Length; i++) r[i] = new Record(); return r; }

    /// <summary>After each Level.Update.</summary>
    internal static void Note(Level level)
    {
        bool wanted = false;
        if (TFGame.PlayerInputs != null) foreach (var input in TFGame.PlayerInputs) if (input is BotInput b && b.ReactionMs > 0) { wanted = true; break; }
        if (!wanted) { of = null; return; }
        if (!ReferenceEquals(of, level)) { of = level; newest = -1; foreach (var r in records) r.Used = false; }
        float frame = level.FrameCounter;
        // Paused or frozen: nothing moves while the counter runs, so the records keep their age.
        if ((level.Paused || level.Frozen) && newest >= 0)
        {
            float still = frame - records[newest].Frame;
            if (still > 0f) foreach (var r in records) r.Frame += still;
            return;
        }
        // The counter went back: the frames from here on are played again.
        if (newest >= 0 && records[newest].Frame >= frame - 0.01f)
            for (int k = 0; k < records.Length && records[newest].Used && records[newest].Frame >= frame - 0.01f; k++) { records[newest].Used = false; newest = (newest + records.Length - 1) % records.Length; }
        newest = (newest + 1) % records.Length;
        var w = records[newest]; w.Frame = frame; w.Used = true; Write(level, w);
    }

    static void Write(Level level, Record r)
    {
        r.Archers.Clear(); r.Arrows.Clear(); r.Brambles.Clear(); r.Chests.Clear(); r.Pickups.Clear();
        foreach (var e in level[GameTags.Player])
            if (e is Player p && !p.Dead) r.Archers.Add(new Archer { Who = p, Index = p.PlayerIndex, A = BotSearch.SnapshotFull(p), Blast = BotSearch.NextShotBlast(p), Shot = BotSearch.NextShotKind(p) });
        foreach (var e in level[GameTags.Arrow]) if (e is Arrow a) r.Arrows.Add(Read(level, a));
        foreach (var layer in level.Layers.Values)
            foreach (var piece in layer.GetList<Brambles>())
                if (BotSearch.BramblePatch(piece) is Patch patch) r.Brambles.Add(patch);
        foreach (var e in level[GameTags.TreasureChest]) if (BotLootGame.Closed(e)) r.Chests.Add(e.Position);
        foreach (var e in level[GameTags.PlayerCollectible]) if (e is Pickup && e.Collidable) r.Pickups.Add(e.Position);
    }

    static Flight Read(Level level, Arrow a)
    {
        var kind = BotSearch.KindOf(a); bool drilling = kind == ArrowKind.Drill && a.State == Arrow.ArrowStates.Drilling;
        return new Flight
        {
            Of = a,
            E = new BotEyes.Arrow
            {
                Pos = a.Position, Speed = a.Speed, Counter = ArrowPath.ShootingCounter(a), Kind = kind, Flying = ArrowPath.Flying(a) || drilling, Owner = a.PlayerIndex,
                Fuse = BotSearch.FuseLeft(a), Bounces = BotSearch.BouncesOf(a), Drill = BotSearch.DrillOf(a), TurnCd = BotSearch.TurnOf(a),
            },
            Heading = new Vector2((float)Math.Cos(a.Direction), (float)Math.Sin(a.Direction)),
            CannotHit = a.CannotHit is Player p ? p.PlayerIndex : -1, Dangerous = a.Dangerous && a is not ToyArrow, Homes = BotSearch.Homes(level, a), Pickup = BotLootGame.Lies(a),
            AntiGravity = a.PlayerIndex >= 0 && level.Session.MatchSettings.Variants.AntiGravityArrows[a.PlayerIndex],
        };
    }

    // ------------------------------------------------------------ one bot's view
    internal readonly List<Archer> Others = new(); internal readonly List<Flight> Arrows = new(); internal readonly List<Patch> Brambles = new();
    internal readonly List<Vector2> Chests = new(), Pickups = new();
    readonly Vector2[] targets = new Vector2[8];
    /// <summary>The arrows that flew in the record read.</summary>
    readonly HashSet<Arrow> flew = new();
    Level? madeFor; float madeAt = float.NaN, seen; int match;

    /// <summary>The level as this bot knows it now, with a reaction time of <paramref name="ms"/> on average, and as it expects it to be when it
    /// anticipates by <paramref name="guess"/> frames.</summary>
    internal void Look(Level level, Player me, int ms, int guess)
    {
        if (ReferenceEquals(madeFor, level) && madeAt == level.FrameCounter) return;
        if (!ReferenceEquals(madeFor, level) || level.FrameCounter < madeAt) seen = float.MinValue;
        // Each round draws its own delays: from its number and from where the archers stand when the bot first looks.
        if (!ReferenceEquals(madeFor, level))
        {
            match = (level.Session?.MatchSettings?.RandomLevelSeed ?? 0) * 31 + (level.Session?.RoundIndex ?? 0);
            foreach (var e in level[GameTags.Player]) match = unchecked((match * 31 + (int)e.X) * 31 + (int)e.Y);
        }
        madeFor = level; madeAt = level.FrameCounter;
        int lag = BotEyes.DrawHalf(ms, match, me.PlayerIndex, (int)level.FrameCounter), whole = BotEyes.Draw(ms, match, me.PlayerIndex, (int)level.FrameCounter);
        Others.Clear(); Arrows.Clear(); Brambles.Clear(); Chests.Clear(); Pickups.Clear();
        if (!ReferenceEquals(of, level) || newest < 0) return; // the level has not run yet: nothing seen
        // The newest record at least that old, or the oldest there is (the round just began).
        // Local play asks in the middle of an update (Player.Update): the arrows have already moved in it (they are
        // updated before the archers), the archers have not.
        float now = records[newest].Frame, into = level.Updating ? Engine.TimeMult : 0f; var r = records[newest];
        for (int k = 1; k < records.Length && r.Frame > now + into - lag + 0.01f; k++)
        {
            var older = records[(newest + records.Length - k) % records.Length];
            // What it has seen it does not forget: a longer delay drawn, it waits.
            if (!older.Used || older.Frame >= r.Frame || older.Frame < seen - 0.01f) break;
            r = older;
        }
        seen = r.Frame;
        // The record as old as the whole delay: a dash or a shot of another player newer than it is not known yet.
        var full = r;
        for (int k = 1; k < records.Length && full.Frame > now + into - whole + 0.01f; k++)
        {
            var older = records[(newest + records.Length - k) % records.Length];
            if (!older.Used || older.Frame >= full.Frame) break;
            full = older;
        }
        // The bot's guess, whatever was drawn: the true delay is used nowhere past this line.
        int flight = guess, frames = Math.Max(0, guess - (int)Math.Round(into));
        var world = BotWorld.For(level); world.T = 0;
        int hidden = (int)Math.Round(r.Frame - full.Frame);
        foreach (var a in r.Archers)
        {
            if (a.Index == me.PlayerIndex) continue;
            // A dash begun since the whole delay: the archer is seen as it was before it, going on with what it was doing.
            if (a.A.Dodging && hidden > 0 && full.Archers.FindIndex(o => o.Index == a.Index) is var i and >= 0 && !full.Archers[i].A.Dodging)
            {
                var before = full.Archers[i];
                for (int f = 0; f < hidden; f++) BotEyes.Carry(world, ref before.A);
                Others.Add(before);
            }
            else Others.Add(a);
        }
        // An arrow another player shot since the whole delay is not known yet.
        foreach (var a in r.Arrows)
            if (!(hidden > 0 && a.E.Flying && a.E.Owner >= 0 && a.E.Owner != me.PlayerIndex && !full.Arrows.Exists(o => ReferenceEquals(o.Of, a.Of)))) Arrows.Add(a);
        flew.Clear(); foreach (var a in Arrows) if (a.E.Flying) flew.Add(a.Of);
        Brambles.AddRange(r.Brambles); Chests.AddRange(r.Chests); Pickups.AddRange(r.Pickups);
        for (int b = 0; b < Brambles.Count; b++) { var p = Brambles[b]; p.From = Math.Max(0, p.From - frames); Brambles[b] = p; }
        for (int f = 0; f < flight; f++)
        {
            for (int j = 0; f < frames && j < Others.Count; j++) { var o = Others[j]; BotEyes.Carry(world, ref o.A); Others[j] = o; }
            for (int k = 0; k < Arrows.Count; k++)
            {
                var a = Arrows[k]; float counter = a.E.Counter; int n = 0;
                if (a.Homes && a.E.Owner != me.PlayerIndex) targets[n++] = me.Position;
                if (a.Homes) foreach (var o in Others) if (o.Index != a.E.Owner && n < targets.Length) targets[n++] = o.A.Pos;
                if (a.AntiGravity && a.E.Flying) a.E.Counter = 25f;
                if (!BotEyes.Carry(world, ref a.E, targets.AsSpan(0, n), out bool stuck)) { Arrows.RemoveAt(k--); continue; }
                if (a.AntiGravity) a.E.Counter = counter;
                if (stuck)
                {
                    a.Pickup = a.E.Fuse < 0 && a.E.Kind != ArrowKind.Bramble; a.Dangerous = false;
                    if (a.E.Kind == ArrowKind.Bramble) Brambles.Add(new Patch { At = a.E.Pos, Radius = BotSpecials.BrambleRadius, From = Math.Max(0, BotSpecials.BrambleDelay - (flight - f)) });
                }
                Arrows[k] = a;
            }
        }
        Own(level, me);
    }

    /// <summary>What the bot did itself, known at once: what it took is gone, its own arrows are there.</summary>
    void Own(Level level, Player me)
    {
        var at = me.Position; var live = level[GameTags.Arrow];
        for (int k = 0; k < Arrows.Count; k++)
        {
            if (!BotEyes.Mine(at, Arrows[k].E.Pos)) continue;
            if (!live.Contains(Arrows[k].Of)) Arrows.RemoveAt(k--);
        }
        foreach (var e in live)
        {
            if (e is not Arrow a || a.PlayerIndex != me.PlayerIndex) continue;
            int k = Arrows.FindIndex(x => ReferenceEquals(x.Of, a));
            if (k < 0) Arrows.Add(Read(level, a)); else if (flew.Contains(a)) Arrows[k] = Read(level, a);
        }
        Chests.RemoveAll(c => BotEyes.Mine(at, c) && !Any(level[GameTags.TreasureChest], c, e => e is TreasureChest t && t.State == TreasureChest.States.Closed));
        Pickups.RemoveAll(c => BotEyes.Mine(at, c) && !Any(level[GameTags.PlayerCollectible], c, e => e is Pickup && e.Collidable));
        // What it has already stays where it is.
        Pickups.RemoveAll(c => Any(level[GameTags.PlayerCollectible], c, e => e is Pickup) && !Any(level[GameTags.PlayerCollectible], c, e => BotLootGame.Takes(e, me)));
    }

    static bool Any(List<Entity> list, Vector2 at, Func<Entity, bool> ok)
    {
        foreach (var e in list) if (ok(e) && ArrowPath.Distance(e.Position, at) < 8f) return true;
        return false;
    }

    /// <summary>An arrow's path over the next updates of <paramref name="tm"/> frames each, as it is known now.</summary>
    internal static List<Vector2> Path(Level level, in Flight a, int frames, float tm, List<Vector2>? into = null) =>
        ArrowPath.Predict(level, a.E.Pos, a.E.Speed, a.E.Counter > 0f || a.AntiGravity, a.E.Counter, a.AntiGravity, frames, tm, into);

    internal int FlyingCount() { int n = 0; foreach (var a in Arrows) if (a.E.Flying && a.E.Drill != 1) n++; return n; }
}
