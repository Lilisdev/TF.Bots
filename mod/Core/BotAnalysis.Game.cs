using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;
using TF.Bots.Core;

namespace TF.Bots;

/// <summary>What threatens an archer. Risk: its chance (0..1) of dying within a second, fitted on human 1v1
/// matches. The rest in frames of 1/60 s, <see cref="Never"/> when it is not coming.</summary>
public readonly record struct ArcherDanger(float Risk, int ArrowIn, int ShotIn, int StompIn, int MiasmaIn, int TrappedReactions, bool CanDodge)
{
    public const int Never = BotDanger.None;
    /// <summary>Frames until a moving block crushes it if it lets go of the buttons. Not counted in Risk.</summary>
    public int CrushIn { get; init; } = Never;
}

/// <summary>One of the eight shots an archer could release now at another. HitIn: frames until it hits a target
/// that lets go of the buttons (<see cref="ArcherDanger.Never"/>: it does not). Covers: how many of
/// <see cref="Reactions"/> simple reactions (stay, walk, jump, dodge) it kills.</summary>
public readonly record struct ShotLine(Vector2 Direction, int HitIn, int Covers)
{
    public const int Reactions = BotDanger.ReactionCount;
}

/// <summary>Where an archer stands, as plain facts: on human matches none of them told who dies first well enough
/// to make a score of it. Height: pixels above the bottom of the screen. FromCentre: pixels from the middle
/// column. NextArrow: the kind it shoots next (the game's ArrowTypes number), -1 without arrows.</summary>
public readonly record struct ArcherFacts(float Height, float FromCentre, int Arrows, int NextArrow, bool DodgeReady, bool OnGround, bool Aiming);

/// <summary>A chest or an arrow on the ground and the fastest way found to it: frames of 1/60 s
/// (<see cref="Unknown"/>: none found), and the buttons that start it, frame by frame.</summary>
public sealed class ItemRoute
{
    public const int Unknown = BotRoutes.Far;
    public Vector2 Position { get; internal init; }
    public bool Chest { get; internal init; }
    public int Frames { get; internal init; }
    internal int Script = -1;
    /// <summary>The buttons of the way's frame <paramref name="t"/>; false when there is none.</summary>
    public bool TryButtons(int t, out BotButtons buttons)
    {
        buttons = default;
        if (Script < 0 || t < 0) return false;
        bool j = false, d = false; var i = BotRoutes.ButtonsOf(Script, t, ref j, ref d);
        buttons = new BotButtons { MoveX = i.MoveX, MoveY = i.MoveY, Aim = i.Aim, Jump = i.Jump, Dodge = i.DodgeCheck };
        return true;
    }
}

/// <summary>An item seen as a race. Takes: the chance (0..1) that a human there
/// takes it within two seconds, wanting it or not (not the success rate of a bot that goes for it). First:
/// if someone takes it soon, the chance that it is this archer rather than any of the enemies.</summary>
public readonly record struct ItemChance(ItemRoute Route, float Takes, float First);

/// <summary>Analyses any bot can read about any archer, itself or an enemy (user, 22/12). They propose nothing
/// and choose nothing. Ask from <see cref="IBotBrain.Decide"/>; work starts only once asked for, and is shared
/// by every bot of the level. Tables of levels already seen are kept, so two devices may have <see cref="Routes"/>
/// at different frames: a bot that reads them is not to be computed twice and compared.</summary>
public static class BotAnalysis
{
    /// <summary>Simulated frames a game frame may spend on the level's tables, and on the ways.</summary>
    internal const int BuildSteps = 240, RouteSteps = 240, RefreshEvery = 30;

    sealed class Question
    {
        public SimArcher From; public Vector2[] Items = Array.Empty<Vector2>(); public bool[] Chest = Array.Empty<bool>(); public int[][] To = Array.Empty<int[]>();
        public int[] Frames = Array.Empty<int>(), Script = Array.Empty<int>(); public int Next, At; public bool Running;
        /// <summary>The level as it was when this question started, its moving blocks with it.</summary>
        public BotWorld? Live;
        public IReadOnlyList<ItemRoute> Answer = Array.Empty<ItemRoute>(); public int AnsweredAt = int.MinValue / 2, Worked = -1;
    }

    // Levels come back within a session: their tables are kept, by their tiles.
    static readonly Dictionary<string, BotRoutes> known = new();
    static Level? level; static BotRoutes? routes; static int built = -1; static bool wasReady;
    static readonly Question?[] questions = new Question?[8];
    static readonly Dictionary<(float, float, bool), int[]> tables = new();
    static readonly uint[] shutAs = new uint[BotWorld.H];
    static readonly (int frame, ArcherDanger danger)[] dangers = new (int, ArcherDanger)[8];

    static int Now(Level l) => (int)l.FrameCounter;

    static void Enter(Level l)
    {
        if (ReferenceEquals(level, l)) return;
        level = l; routes = null; built = -1; wasReady = false; tables.Clear(); Array.Clear(questions);
        for (int i = 0; i < dangers.Length; i++) dangers[i].frame = int.MinValue / 2;
    }

    /// <summary>What threatens this archer now, from the arrows, every enemy, the miasma and the moving blocks.
    /// <paramref name="maxAge"/>: an answer up to that many frames old will do (it is the costly analysis: with
    /// 3, an archer is worked out one frame in four), at a price: 10 frames old it is clearly less right (docs/analyses.md).</summary>
    public static ArcherDanger Danger(Level l, Player archer, int maxAge = 0)
    {
        Enter(l);
        int now = Now(l), who = archer.PlayerIndex & 7;
        int old = now - dangers[who].frame;
        if (old >= 0 && old <= maxAge) return dangers[who].danger;
        var world = BotWorld.For(l); var foes = new List<SimArcher>(); var shots = new List<ArrowKind>();
        foreach (var e in l[GameTags.Player]) if (e is Player p && p != archer && !p.Dead && archer.IsEnemy(p)) { foes.Add(BotSearch.SnapshotFull(p)); shots.Add(BotSearch.NextShotKind(p)); }
        var arrows = new List<BotDanger.Arrow>();
        foreach (var e in l[GameTags.Arrow])
        {
            if (e is not Arrow a) continue;
            bool flying = ArrowPath.Flying(a) || a.State == Arrow.ArrowStates.Drilling; int fuse = BotSearch.FuseLeft(a);
            if (!flying && fuse < 0) continue;
            arrows.Add(new BotDanger.Arrow { Pos = a.Position, Speed = a.Speed, Counter = ArrowPath.ShootingCounter(a), Kind = BotSearch.KindOf(a), Fuse = fuse, Stuck = !flying, Spares = !flying || !a.Dangerous || a.CannotHit == archer });
        }
        var brambles = new List<Vector2>();
        foreach (var e in l[GameTags.PlayerCollider]) if (e is Brambles b && b.Collidable) brambles.Add(b.Position);
        var r = BotDanger.OfAll(world, BotSearch.SnapshotFull(archer), CollectionsMarshal.AsSpan(foes), CollectionsMarshal.AsSpan(shots), CollectionsMarshal.AsSpan(arrows), CollectionsMarshal.AsSpan(brambles));
        dangers[who] = (now, new ArcherDanger(r.Risk, r.ArrowIn, r.ShotIn, r.StompIn, r.MiasmaIn, r.Trapped, !r.NoDodge) { CrushIn = r.CrushIn });
        return dangers[who].danger;
    }

    /// <summary>The eight shots <paramref name="shooter"/> could release now, with the arrow it shoots next, against
    /// <paramref name="target"/>. It is about the lines: whether the shooter has an arrow is in <see cref="Facts"/>.</summary>
    public static ShotLine[] Shots(Level l, Player shooter, Player target)
    {
        Span<int> hit = stackalloc int[8], covers = stackalloc int[8];
        BotDanger.Shots(BotWorld.For(l), BotSearch.SnapshotFull(shooter), BotSearch.NextShotKind(shooter), BotSearch.SnapshotFull(target), hit, covers);
        var lines = new ShotLine[8];
        for (int k = 0; k < 8; k++) lines[k] = new ShotLine(Vector2.Normalize(new Vector2(BotMacro.Eight[k].dx, BotMacro.Eight[k].dy)), hit[k], covers[k]);
        return lines;
    }

    public static ArcherFacts Facts(Player archer)
    {
        var a = BotSearch.SnapshotFull(archer);
        return new ArcherFacts(BotWorld.Height - a.Pos.Y, Math.Abs(a.Pos.X - BotWorld.Width / 2f), a.Arrows, a.Arrows > 0 ? (int)BotSearch.NextShotKind(archer) : -1, !a.DodgeCooldown, a.OnGround, a.Aiming);
    }

    /// <summary>The fastest ways found from this archer to every closed chest and arrow on the ground. Worked out
    /// over several frames: empty at first, on a level not seen before only the ways of about a second, then renewed about twice a second while it is asked for
    /// (<paramref name="age"/>: frames since the archer was where these ways start). No way goes through a block
    /// that stays shut; a lift is seen while the first buttons play (docs/analyses.md).</summary>
    public static IReadOnlyList<ItemRoute> Routes(Level l, Player archer, out int age)
    {
        Enter(l);
        int now = Now(l); var q = questions[archer.PlayerIndex & 7] ??= new Question();
        if (routes == null)
        {
            var world = BotWorld.TilesOf(l); string tiles = world.TileKey();
            if (known.Count > 24) known.Clear();
            if (!known.TryGetValue(tiles, out routes)) known[tiles] = routes = new BotRoutes(world, BotPaths.For(l), now: false);
        }
        if (!routes.Ready && built != now) { built = now; routes.Build(BuildSteps); }
        // The tables just came: the short answers given without them are renewed at once.
        if (routes.Ready && !wasReady) { wasReady = true; tables.Clear(); foreach (var x in questions) if (x != null) { x.Running = false; x.AnsweredAt = int.MinValue / 2; } }
        if (q.Worked != now)
        {
            q.Worked = now;
            if (!q.Running && now - q.AnsweredAt >= RefreshEvery) Begin(l, archer, q, now);
            if (q.Running) Work(q);
        }
        age = Math.Max(0, now - q.AnsweredAt);
        return q.Answer;
    }

    /// <summary>The items of <see cref="Routes"/> with the archer's chances against every enemy (BotRace.Of; every enemy's ways are
    /// worked out too). An item the enemy's ways do not list yet counts as out of its reach.</summary>
    public static ItemChance[] Chances(Level l, Player archer, out int age)
    {
        var mine = Routes(l, archer, out age); var foes = new List<Player>(); var theirs = new List<IReadOnlyList<ItemRoute>>();
        foreach (var e in l[GameTags.Player])
            if (e is Player p && p != archer && !p.Dead && archer.IsEnemy(p)) { foes.Add(p); theirs.Add(Routes(l, p, out int foeAge)); age = Math.Max(age, foeAge); }
        var all = new ItemChance[mine.Count]; if (all.Length == 0) return all;
        float risk = Danger(l, archer).Risk; Span<int> frames = stackalloc int[foes.Count]; Span<float> far = stackalloc float[foes.Count];
        for (int k = 0; k < all.Length; k++)
        {
            var i = mine[k]; float d = ArrowPath.Distance(archer.Position, i.Position);
            for (int f = 0; f < foes.Count; f++)
            {
                frames[f] = BotRoutes.Far; far[f] = ArrowPath.Distance(foes[f].Position, i.Position);
                foreach (var x in theirs[f]) if (x.Chest == i.Chest && x.Position == i.Position) { frames[f] = x.Frames; break; }
            }
            var (takes, first) = BotRace.Of(i.Chest, i.Frames, d, frames, far, risk, archer.Arrows.Count);
            all[k] = new ItemChance(i, takes, first);
        }
        return all;
    }

    /// <summary>Tests only (BotRouteWalk): the answer of <see cref="Routes"/> worked out at once, tables included, and the items' tables.</summary>
    internal static (BotRoutes, IReadOnlyList<ItemRoute>, int[][]) AtOnce(Level l, Player archer)
    {
        Routes(l, archer, out _); routes!.Build(int.MaxValue);
        var q = questions[archer.PlayerIndex & 7]!; q.Worked = -1; Routes(l, archer, out _);
        Begin(l, archer, q, Now(l)); while (q.Running) Work(q);
        return (routes, q.Answer, q.To);
    }

    static void Begin(Level l, Player archer, Question q, int now)
    {
        var items = new List<Vector2>(); var chest = new List<bool>();
        foreach (var e in l[GameTags.TreasureChest]) if (e is TreasureChest c && c.State == TreasureChest.States.Closed) { items.Add(c.Position); chest.Add(true); }
        foreach (var e in l[GameTags.Arrow]) if (e is Arrow a && a.State is Arrow.ArrowStates.Stuck or Arrow.ArrowStates.LayingOnGround) { items.Add(((Arrow)e).Position); chest.Add(false); }
        q.Live = BotWorld.For(l).CopyInto(q.Live);
        // The tables of the items hold for the blocks as they are shut now.
        Span<uint> rows = stackalloc uint[BotWorld.H]; q.Live.ShutTiles(rows);
        if (tables.Count > 64 || !rows.SequenceEqual(shutAs)) { tables.Clear(); rows.CopyTo(shutAs); }
        q.From = BotSearch.SnapshotFull(archer); q.Items = items.ToArray(); q.Chest = chest.ToArray(); q.To = new int[items.Count][];
        for (int k = 0; k < items.Count; k++)
        {
            var key = (items[k].X, items[k].Y, chest[k]);
            if (!tables.TryGetValue(key, out var to)) tables[key] = to = routes!.Ready ? routes.To(items[k], chest[k], q.Live) : routes.Unknown();
            q.To[k] = to;
        }
        q.Frames = new int[items.Count]; q.Script = new int[items.Count]; Array.Fill(q.Frames, BotRoutes.Far); Array.Fill(q.Script, -1);
        for (int k = 0; k < items.Count; k++) if (BotRoutes.Touching(q.From.Pos, items[k], chest[k])) q.Frames[k] = 0;
        q.Next = 0; q.At = now; q.Running = true;
    }

    static void Work(Question q)
    {
        q.Next = q.Items.Length == 0 ? BotRoutes.ScriptCount : routes!.Try(q.From, q.Items, q.Chest, q.To, q.Frames, q.Script, q.Next, RouteSteps, q.Live);
        if (q.Next < BotRoutes.ScriptCount) return;
        var answer = new ItemRoute[q.Items.Length];
        for (int k = 0; k < answer.Length; k++) answer[k] = new ItemRoute { Position = q.Items[k], Chest = q.Chest[k], Frames = q.Frames[k], Script = q.Script[k] };
        q.Answer = answer; q.AnsweredAt = q.At; q.Running = false;
    }
}
