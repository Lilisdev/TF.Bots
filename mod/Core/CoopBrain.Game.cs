using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The one bot of Quest and Dark World (user, 22/12: "a bot (cannot be chosen) for coops only"). The Versus
/// search only knows archers; this one sees the monsters. Every few frames it plays each move (BotMacro) forward with
/// BotSim, then each of a few follow-ups, against the monsters carried on at their speed, their attacks and the arrows
/// in flight; it keeps the move whose best follow-up is worth most. Touching a monster counts as a death (some only
/// push, but their blow comes from there), landing on its head as a kill; lava, a lit floor miasma and the edge miasma
/// kill too. Once a Dark World level is cleared it walks into the portal. A shot is taken only when its path meets a
/// monster and no teammate. Not modelled: what a monster decides next, the bosses' own moves (their bodies and shots are avoided), rising lava.</summary>
internal sealed class CoopBrain : TF.Bots.IBotBrain
{
    internal const string Id = "hyperfold.coop";
    const int Horizon = 36, Every = 3, ShotFrames = 60, Near = 9;
    const float Death = 10000f, Stomp = 2200f, Shot = 2600f;

    internal static bool Plays(Level level) => level.Session?.MatchSettings?.Mode is Modes.Quest or Modes.DarkWorld;

    struct Foe { public Entity Who; public Vector2 Pos, Speed; public float L, T, R, B, HL, HT, HR, HB; public bool Stompable, Attack, Stays, Lava, Flashing, Shut, Harmless; public float? Shield; }

    static readonly BotMacro[] Next =
    {
        new(BotMacro.Kind.Idle), new(BotMacro.Kind.Walk, -1), new(BotMacro.Kind.Walk, 1), new(BotMacro.Kind.JumpHeld, -1),
        new(BotMacro.Kind.JumpHeld, 1), new(BotMacro.Kind.Dodge, -1), new(BotMacro.Kind.Dodge, 1),
    };

    readonly List<Foe> foes = new(); readonly List<List<Vector2>> flights = new(); readonly List<Vector2> allies = new();
    BotMacro current = new(BotMacro.Kind.Idle); int clock, sincePlan = Every; SimInput sent; float accum; bool started;
    readonly System.Diagnostics.Stopwatch watch = new(); double worstMs;   // for the log line only
    Entity? shotAt; int shotWait, sinceLog, shots;

    public void Reset() { Drop(); ticked = false; current = new BotMacro(BotMacro.Kind.Idle); clock = 0; sincePlan = Every; sent = default; accum = 0f; started = false; shotAt = null; shotWait = 0; chases.Clear(); given.Clear(); dying.Clear(); bats.Clear(); }

    public TF.Bots.BotButtons Decide(in TF.Bots.BotView view)
    {
        accum += view.TimeMult > 0f ? view.TimeMult : 1f;
        if (!started || accum >= 1f - BotInput.FrameSlack)
        {
            accum = started ? 0f : accum; started = true;
            if (view.Me.State == Player.PlayerStates.Frozen) { if (!warming) Drop(); sent = default; }
            else sent = Frame(view.Level, view.Me);
        }
        return new TF.Bots.BotButtons
        {
            MoveX = sent.MoveX, MoveY = sent.MoveY, Aim = sent.Aim == Vector2.Zero ? Vector2.Zero : Vector2.Normalize(sent.Aim),
            Jump = sent.Jump, Shoot = sent.Shoot, Dodge = sent.DodgeCheck,
        };
    }

    // A shot needs its aim frame and its release, a dodge or a jump its press.
    static int Locked(BotMacro m) => m.What switch { BotMacro.Kind.Shoot or BotMacro.Kind.Hyper => 2, BotMacro.Kind.Idle or BotMacro.Kind.Walk => 0, _ => 1 };

    // ------------------------------------------------------------ on another core (BotWork), as the search bots
    // Read: the level, on the game's thread. Think: the plan, from what was read alone. Settle: what it changes, on the game's.
    BotWork? work; bool thinking, ticked; BotWorld? own;
    double thinkMs, worstReadMs, worstWaitMs; static int same, different;
    BotMacro? nav; Vector2? goal; Vector2 where; SimArcher start; string why = ""; bool canShoot, calm, dodging; int seat, arrowsLeft;
    readonly List<Vector2>[] shotPaths = new List<Vector2>[BotMacro.All.Length];
    (float Best, BotMacro Move, int At, Entity? Aimed) found;

    bool Due => clock >= Locked(current) && (sincePlan >= Every || clock >= current.Length);
    void Tick() { if (shotWait > 0) shotWait--; now++; ticked = true; }

    /// <summary>The level's update is over: the plan the next frame needs starts now, from the level as it was left.</summary>
    internal void Ahead(Level level, Player me)
    {
        if (!started) return;
        if (me.State == Player.PlayerStates.Frozen) { if (!thinking && !Busy) Warm(level, me); return; }
        if (warming) Drop();
        if (thinking || Busy) return;
        if (accum + (Engine.TimeMult > 0f ? Engine.TimeMult : 1f) < 1f - BotInput.FrameSlack) return;   // the next update plays no whole frame
        if (!ticked) Tick();
        if (!Due) return;
        Read(level, me);
        Begin();
    }

    // What the plan is about, as it was asked: the running move goes on while it is made.
    (BotMacro Move, int Clock, SimInput Sent, Entity? ShotAt) asked; int late;
    bool Busy => work is { Done: false };
    void Begin() { Asked(); thinking = true; (work ??= new BotWork(Think)).Start(); }
    void Asked() => asked = (current, clock, sent, shotWait > 0 ? shotAt : null);

    Level? warmFor; int warmed; bool warming;

    /// <summary>The archer cannot move yet (a level's start). The first reading of a level is slow (44 to 79 ms at once, 25/12): its
    /// parts are gone through now, one an update, and what they found is thrown away.</summary>
    void Warm(Level level, Player me)
    {
        if (!ReferenceEquals(warmFor, level)) { warmFor = level; warmed = 0; }
        if (warmed >= 9) return;
        watch.Restart(); int part = warmed++;
        switch (part)
        {
            case 0: Look(level, me); break;
            case 1: BotWorld.For(level); break;
            case 2: own = BotWorld.For(level).CopyInto(own); break;
            case 3: dangers.Read(level, own!, null); break;
            case 4: BotPaths.For(level); break;
            case 5: Map(BotPaths.For(level)); break;
            case 6: Goal(level, me, out _); Spread(me.Position); _ = Left(me.Position, me.Position); break;
            case 7: BotPaths.For(level).FirstStep(BotPaths.CellOf(me.Position), BotPaths.CellOf(me.Position + new Vector2(80f, 0f))); ArrowPath.PredictShot(level, me.PlayerIndex, me.Position, 0f, ShotFrames, 1f); break;
            case 8:
                // Left to run: its first time is slow, and nothing waits for it before the archer moves.
                Read(level, me); warming = true; Begin();
                break;
        }
        // Nothing of it is kept for the real plans.
        given.Clear(); chases.Clear(); lastGoal = default; changes = 0; worstReadMs = 0;
        double took = watch.Elapsed.TotalMilliseconds;
        if (part < 8 && took >= SlowReadMs) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] co-op bot P{me.PlayerIndex + 1} slow warm-up {took:0.0} ms: part {part}"));
    }

    void Finish()
    {
        thinking = false; worstWaitMs = Math.Max(worstWaitMs, work!.Wait());
        if (BotWork.Checks)
        {
            var first = found; Think();
            bool ok = BitConverter.SingleToInt32Bits(first.Best) == BitConverter.SingleToInt32Bits(found.Best) && first.At == found.At && first.Move.ToString() == found.Move.ToString() && ReferenceEquals(first.Aimed, found.Aimed);
            if (ok) same++; else different++;
            if ((same + different) % 120 == 0 || !ok && different < 10) Console.WriteLine($"[TF.Bots] co-op plan check: {same} the same, {different} different");
        }
        Settle();
    }

    /// <summary>Leaves the plan started, if any: it ends by itself, unread, and nothing is read for another until then (<see cref="Busy"/>).</summary>
    void Drop() => warming = thinking = false;

    SimInput Frame(Level level, Player me)
    {
        if (!ticked) Tick();
        ticked = false;
        if (warming) Drop();
        if (!thinking && !Busy && Due) { Read(level, me); Begin(); }
        // Not over: the running move goes on, then no button (docs/commands.md).
        if (thinking && (BotWork.Waits || !Busy)) Finish();
        else if (Busy && Due) late++;
        var i = clock >= current.Length + BotPrepared.HoldMax ? default : current.Input(clock); clock++; sincePlan++; sinceLog++;
        return i;
    }

    // ------------------------------------------------------------ what is there
    static readonly System.Reflection.FieldInfo? miasmaState = HarmonyLib.AccessTools.Field(typeof(FloorMiasma), "state");
    const int MiasmaLit = 3; // FloorMiasma.States: Activating, then Dangerous

    /// <summary>Spikeballs, orbs, icicles, tornadoes, lava at the borders: where they will be, as the Versus search has them.</summary>
    readonly BotHazards dangers = new();

    /// <summary>Trials only (TFBOTS_PREVIEW=botblind): the level's dangers and moving blocks not foreseen, as before 25/12, to tell
    /// what foreseeing them is worth.</summary>
    static readonly bool Blind = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("botblind");

    /// <summary>Trials only (TFBOTS_PREVIEW=blastblind): the blasts to come are not foreseen, as before.</summary>
    static readonly bool BlastBlind = Blind || (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("blastblind");
    readonly BotFuses fuses = new();
    static readonly System.Reflection.FieldInfo? exploderTween = HarmonyLib.AccessTools.Field(typeof(Exploder), "explodeTween"), batKind = HarmonyLib.AccessTools.Field(typeof(Bat), "batType");
    static readonly (System.Reflection.FieldInfo? Heading, System.Reflection.FieldInfo? Speed, System.Reflection.FieldInfo? Slides, System.Reflection.FieldInfo? Safe, System.Reflection.FieldInfo? Target)
        mageMissile = MissileFields(typeof(TechnoMage.TechnoMissile)), cataclysmMissile = MissileFields(typeof(CataclysmMissile));
    static (System.Reflection.FieldInfo?, System.Reflection.FieldInfo?, System.Reflection.FieldInfo?, System.Reflection.FieldInfo?, System.Reflection.FieldInfo?) MissileFields(Type t) =>
        (HarmonyLib.AccessTools.Field(t, "normal"), HarmonyLib.AccessTools.Field(t, "speed"), HarmonyLib.AccessTools.Field(t, "explodeCounter"), HarmonyLib.AccessTools.Field(t, "collidableCounter"), HarmonyLib.AccessTools.Field(t, "target"));
    /// <summary>Longer than any boss takes to die.</summary>
    const int BossDies = 720;
    /// <summary>CataclysmEye's and KingReaper's last state.</summary>
    const int BossDead = 4;
    readonly HashSet<Entity> seenDying = new();
    const int ExploderKilled = 3, ExploderArmed = 4;   // Exploder's states
    // When a monster with no clock to read was first seen dead: up to Every frames late.
    readonly Dictionary<Enemy, float> dying = new();
    /// <summary>The bomb bats met: a dead one leaves the level's list of monsters at once, and blows up 10 frames later.</summary>
    readonly List<Bat> bats = new();

    /// <summary>What is about to blow up: monsters, lit arrows, bombs out of chests, exploding orbs on their way down.</summary>
    void Fuses(Level level, BotWorld world)
    {
        fuses.Clear(); seenDying.Clear();
        if (BlastBlind) return;
        foreach (var e in level[GameTags.Enemy])
            switch (e)
            {
                case Exploder { State: ExploderKilled or ExploderArmed } m:
                {
                    int left = exploderTween?.GetValue(m) is Tween { Active: true } clock ? (int)Math.Ceiling(clock.FramesLeft) : 0;
                    fuses.Add(BotFuses.Slowing(world, m.Position, m.Speed, m.State == ExploderArmed ? BotFuses.ArmedSlowing : BotFuses.KilledSlowing, left), left);
                    break;
                }
                case Bat m when batKind?.GetValue(m) is Bat.BatType.Bomb or Bat.BatType.SuperBomb: if (!bats.Contains(m)) bats.Add(m); break;
                case TechnoMage { Alive: false } m:
                {
                    int left = Left(m, BotFuses.Mage);
                    fuses.Add(BotFuses.Slowing(world, m.Position, m.Speed, 0f, left), left, false, Every);
                    break;
                }
            }
        bats.RemoveAll(m => !ReferenceEquals(m.Scene, level));
        foreach (var m in bats)
        {
            if (m.Alive) continue;
            int left = Left(m, BotFuses.Bat);
            fuses.Add(BotFuses.Falling(world, m.Position, m.Speed, left), left, batKind!.GetValue(m) is Bat.BatType.SuperBomb, Every);
        }
        foreach (var e in level[GameTags.Arrow])
            if (e is Arrow a && BotSearch.FuseLeft(a) is >= 0 and <= Horizon) fuses.Add(BotSearch.BlastOf(level, world, a), BotSearch.FuseLeft(a), a is SuperBombArrow);

        // A boss that dies blows up here and there for a while; not for ever: its body may stay.
        foreach (var e in level[GameTags.Enemy]) if (e is DarkWorldBoss or KingReaper) Dying((Enemy)e);
        foreach (var e in level[GameTags.DarkWorldBoss]) if (e is DarkWorldBoss m) Dying(m);
        foreach (var e in level[GameTags.LightSource]) if (e is DreadEye { AlwaysShake: true } eye) fuses.Around(eye.Position + new Vector2(0f, 10f), 0f);
        // What flies and blows up when touched, a dodge or not.
        foreach (var e in level[GameTags.PlayerCollider])
            switch (e)
            {
                case TechnoMage.TechnoMissile: Missile(e, mageMissile, BotFuses.MageTurn); break;
                case CataclysmMissile: Missile(e, cataclysmMissile, BotFuses.CataclysmTurn); break;
                case KingReaper.ReaperBomb b:
                {
                    int left = -1;
                    foreach (var part in b.Components) if (part is Tween { Active: true } clock) left = (int)Math.Ceiling(clock.FramesLeft);
                    fuses.ReaperBomb(world, b.Position, b.Speed, left, Horizon);
                    break;
                }
            }

        void Missile(Entity e, (System.Reflection.FieldInfo? Heading, System.Reflection.FieldInfo? Speed, System.Reflection.FieldInfo? Slides, System.Reflection.FieldInfo? Safe, System.Reflection.FieldInfo? Target) of, float turn)
        {
            if (of.Heading?.GetValue(e) is not Vector2 heading || of.Speed?.GetValue(e) is not float speed) return;
            fuses.Missile(world, e.Position, heading, speed, Frames(of.Slides), Frames(of.Safe), turn, of.Target?.GetValue(e) is Player { Dead: false } p ? p.Position : null, Horizon);
            int Frames(System.Reflection.FieldInfo? f) => f?.GetValue(e) is Counter c ? (int)Math.Ceiling(Math.Max(0f, c.Value)) : 0;
        }

        void Dying(Enemy m)
        {
            // Only once its blasts come: Cataclysm fights on for long without a life left, and the King Reaper just goes away before the last wave.
            // Dreadwood's are its eyes', above; the Amaranth has none.
            bool blows = m switch { CyclopsEye => !m.Alive, CataclysmEye or KingReaper => m.State == BossDead && !Weak(m), _ => false };
            if (!blows || !seenDying.Add(m)) return;
            if (!dying.TryGetValue(m, out float since)) dying[m] = since = level.FrameCounter;
            if (level.FrameCounter - since > BossDies) return;
            // Cataclysm's go from 30 px before its middle to 60 after it, the others' stay within 30 px.
            if (m is CataclysmEye) fuses.Around(m.Position + new Vector2(15f, 15f), 64f); else fuses.Around(m.Position, 30f);
        }

        int Left(Enemy m, int whole)
        {
            if (!dying.TryGetValue(m, out float since)) dying[m] = since = level.FrameCounter;
            return Math.Max(0, whole - (int)(level.FrameCounter - since));
        }
    }

    static readonly System.Reflection.FieldInfo? reaperShield = HarmonyLib.AccessTools.Field(typeof(KingReaper), "shieldCounter"), eyeOpen = HarmonyLib.AccessTools.Field(typeof(CataclysmEye), "open"),
        amaranthShield = HarmonyLib.AccessTools.Field(typeof(AmaranthBoss), "shield"), beamWay = HarmonyLib.AccessTools.Field(typeof(KingReaper.ReaperBeam), "normal"),
        beamBoth = HarmonyLib.AccessTools.Field(typeof(KingReaper.ReaperBeam), "bothSides"), beamFading = HarmonyLib.AccessTools.Field(typeof(KingReaper.ReaperBeam), "fading");
    /// <summary>Trials only (TFBOTS_PREVIEW=bossblind): a boss's shield, beams and crystals not known, as before.</summary>
    static readonly bool BossBlind = Blind || (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("bossblind");
    readonly BotBeams beams = new();

    /// <summary>A boss nothing hurts for now, and that kills whoever touches it, from above too.</summary>
    static bool Shut(Enemy m) => !BossBlind && (m is KingReaper && reaperShield?.GetValue(m) is Counter { Value: > 0f }
        || m is CataclysmEye && heartBeats?.GetValue(m) is not true && (m.State >= 3 || eyeOpen?.GetValue(m) is false));

    static readonly System.Reflection.FieldInfo? heartBeats = HarmonyLib.AccessTools.Field(typeof(CataclysmEye), "heart"), heartHealth = HarmonyLib.AccessTools.Field(typeof(CataclysmEye), "heartHealth"), dreadOpen = HarmonyLib.AccessTools.Field(typeof(DreadEye), "open"),
        dreadControl = HarmonyLib.AccessTools.Field(typeof(DreadEye), "control"), cyclopsOpen = HarmonyLib.AccessTools.Field(typeof(CyclopsEye), "open");

    /// <summary>What wins a boss's fight though the game counts it as dead: Dreadwood's open eyes, which have no health of their own, and
    /// Cataclysm's heart. Touching them does nothing.</summary>
    static bool Weak(Enemy m) => !BossBlind && (m is DreadEye { Alive: true } eye && dreadOpen?.GetValue(eye) is true && dreadControl?.GetValue(eye) is DreadwoodBossControl { CanHurtEyes: true }
        || m is CataclysmEye && heartBeats?.GetValue(m) is true && heartHealth?.GetValue(m) is > 0);

    /// <summary>Darkfang with its eye shut: arrows fall off it, touching it does nothing.</summary>
    static bool Asleep(Enemy m) => !BossBlind && m is CyclopsEye && cyclopsOpen?.GetValue(m) is false;

    void Beams(Level level)
    {
        beams.Clear();
        if (BossBlind) return;
        foreach (var e in level[GameTags.LightSource])
        {
            if (e is DreadTentacle root) { Root(root); continue; }
            if (e is not KingReaper.ReaperBeam b || beamFading?.GetValue(b) is not false || beamWay?.GetValue(b) is not Vector2 way) continue;
            int from = 0;
            // It shows for a second before it burns.
            if (!b.Collidable) { from = Horizon; foreach (var part in b.Components) if (part is Tween { Active: true } clock) from = (int)Math.Max(0f, clock.FramesLeft - 1f); }
            beams.Add(b.Position, way, beamBoth?.GetValue(b) is true, from);
        }
    }

    /// <summary>Trials only (TFBOTS_PREVIEW=rootblind): Dreadwood's tentacles seen only once they are out, as before.</summary>
    static readonly bool RootBlind = BossBlind || (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("rootblind");
    static readonly System.Reflection.FieldInfo? rootWarns = HarmonyLib.AccessTools.Field(typeof(DreadTentacle), "drawFlash"), rootShows = HarmonyLib.AccessTools.Field(typeof(DreadTentacle), "showLight"),
        rootFloor = HarmonyLib.AccessTools.Field(typeof(DreadTentacle), "startY"), rootTurn = HarmonyLib.AccessTools.Field(typeof(DreadTentacle), "attackCoroutine"), waits = HarmonyLib.AccessTools.Field(typeof(Coroutine), "waitTimer");

    /// <summary>A tentacle flashes where it will come out, for more than a second, before it kills.</summary>
    void Root(DreadTentacle e)
    {
        bool warns = rootWarns?.GetValue(e) is true;
        if (RootBlind || !(warns || e.Collidable) || rootFloor?.GetValue(e) is not float floor) return;
        int left = rootTurn?.GetValue(e) is Coroutine turn && waits?.GetValue(turn) is Counter c ? (int)Math.Ceiling(Math.Max(0f, c.Value)) : 0;
        // On its way down its turn is over: what it still kills is read as it is seen, by Look.
        int from = warns ? Math.Max(0, left - 1) : rootShows?.GetValue(e) is true ? left - BotBeams.RootUp : 1;
        if (from <= (warns ? Horizon : 0)) beams.Rise(e.Position.X, floor, from);
    }

    static bool Deadly(Entity e) => !BossBlind && e is KingReaper.ReaperCrystal || e is EnemyAttack or AmaranthShot or BrambleSpore or Brambles or CataclysmBlade or CataclysmBullet
        or CyclopsShot or DreadTentacle || Blind && e is Icicle or Spikeball or Tornado;

    void Look(Level level, Player me)
    {
        foes.Clear(); flights.Clear(); allies.Clear();
        foreach (var e in level[GameTags.Enemy])
            if (e is Enemy m && (m.Collidable && (m.Alive || m is CataclysmEye && Shut(m)) || Weak(m)) && m.Collider is Collider c)
            {
                var h = m.TargetCollider ?? c;
                foes.Add(new Foe { Who = m, Pos = m.Position, Speed = m.Speed, L = c.Left, T = c.Top, R = c.Right, B = c.Bottom, HL = h.Left, HT = h.Top, HR = h.Right, HB = h.Bottom, Stompable = m.CanBounceOn && !Shut(m), Flashing = m.Flashing, Shut = Shut(m) || Asleep(m), Harmless = Weak(m) || Asleep(m),
                    Shield = !BossBlind && m is AmaranthBoss && amaranthShield?.GetValue(m) is GraphicsComponent s ? s.Rotation : null });
            }
        foreach (var e in level[GameTags.PlayerCollider])
            if (Deadly(e) && e.Collidable && e.Collider is Collider c && ArrowPath.Distance(e.Position, me.Position) < 160f)
                foes.Add(new Foe { Who = e, Pos = e.Position, L = c.Left - 2f, T = c.Top - 2f, R = c.Right + 2f, B = c.Bottom + 2f, Attack = true });
        // Solid dangers, whatever their size or distance: they stay for the whole look ahead.
        foreach (var e in level[GameTags.PlayerCollectible])
            if (e is FloorMiasma f && f.Collidable && f.Collider is Collider c && Convert.ToInt32(miasmaState?.GetValue(f) ?? MiasmaLit) is >= MiasmaLit and <= MiasmaLit + 1)
                foes.Add(new Foe { Who = e, Pos = e.Position, L = c.Left, T = c.Top - 2f, R = c.Right, B = c.Bottom, Attack = true, Stays = true });
        foreach (var e in level[GameTags.LightSource])
            if (e is Lava v && v.Collidable && v.Collider is Collider c)
                foes.Add(new Foe { Who = e, Pos = e.Position, L = c.Left, T = c.Top - 6f, R = c.Right, B = c.Bottom, Attack = true, Stays = true, Lava = true });
        foreach (var e in level[GameTags.Arrow])
            if (e is Arrow a && a.Dangerous && ArrowPath.Flying(a) && a.CannotHit != me) flights.Add(ArrowPath.Predict(level, a, Horizon, 1f));
        foreach (var e in level[GameTags.Player]) if (e is Player p && p != me && !p.Dead) allies.Add(p.Position);
    }

    // ------------------------------------------------------------ one line played forward
    /// <summary>Plays <paramref name="m"/> from its frame <paramref name="from"/> over frames t0..t1; false when the archer dies.
    /// <paramref name="score"/> takes the stomps, the near misses and the death.</summary>
    bool Run(BotWorld w, ref SimArcher a, BotMacro m, int from, int t0, int t1, ref SimInput last, ref float score, ref ulong gone, ref BotHazards.Met met, int seat)
    {
        for (int t = t0; t < t1; t++)
        {
            var i = m.Input(from + t - t0);
            i.JumpPressed = i.Jump && !last.Jump; i.DodgePressed = i.DodgeCheck && !last.DodgeCheck; last = i;
            // Moving blocks carry the archer, or crush it, dodging or not.
            w.T = Blind ? 0 : t;
            if (w.HasMovers && !Blind)
            {
                if (w.RiddenBy(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f, t, out var carried) >= 0) a.Pos += carried;
                w.T = t + 1;
                if (w.MoverBox(a.Pos.X - 3f, a.Pos.Y - 5f, a.Pos.X + 3f, a.Pos.Y + 7f, t + 1)) { score -= Death - 60f * t; return false; }
            }
            BotSim.Step(w, ref a, i, out _);
            // Before the dodge's rule below: an exploding ball or orb kills a dodging archer too, the others throw it.
            if (dangers.Meet(ref a, t, seat, i.MoveX, ref met) || (met.BlastAt > 0 && t == met.BlastAt && BotBlast.Kills(w, met.Blast, a.Pos, false, a.Ducking))) { score -= Death - 60f * t; return false; }
            if (fuses.Count > 0 && fuses.Kills(w, a.Pos, a.Ducking, t)) { score -= Death - 60f * t; return false; }
            if (a.Dodging) continue;   // nothing hurts a dodging archer, lava included (Player.CanHurt)
            if (beams.Count > 0 && beams.Kills(a.Pos, a.Ducking, t)) { score -= Death - 60f * t; return false; }
            if (w.InMiasma(a.Pos.X, t)) { score -= Death - 60f * t; return false; }
            float top = a.Ducking ? 2f : -6f;
            foreach (var path in flights)
                if (t < path.Count && BotSim.ArrowHits(a.Pos, path[t], a.Ducking)) { score -= Death - 60f * t; return false; }
            for (int f = 0; f < foes.Count; f++)
            {
                if (f < 64 && (gone >> f & 1) != 0) continue;
                var foe = foes[f]; if (foe.Harmless) continue;
                // Carried on at its speed for a third of a second: after that nobody knows.
                float dt = foe.Attack ? 0f : Math.Min(t + 1, 20);
                // The lava's box is as wide as the screen: no wrapping to the nearest side.
                if (foe.Lava)
                {
                    if (a.Pos.X + 4f > foe.Pos.X + foe.L && a.Pos.X - 4f < foe.Pos.X + foe.R && a.Pos.Y + 8f > foe.Pos.Y + foe.T && a.Pos.Y + top < foe.Pos.Y + foe.B) { score -= Death - 60f * t; return false; }
                    continue;
                }
                float dx = BotWorld.Delta(foe.Pos.X + foe.Speed.X * dt - a.Pos.X, BotWorld.Width), dy = BotWorld.Delta(foe.Pos.Y + foe.Speed.Y * dt - a.Pos.Y, BotWorld.Height);
                if (foe.Shield is float turned && BotBeams.ShieldKills(new Vector2(-dx, -dy), turned)) { score -= Death - 60f * t; return false; }
                if (dx + foe.L > 4f + Near || dx + foe.R < -4f - Near || dy + foe.T > 8f + Near || dy + foe.B < top - Near) continue;
                bool touch = dx + foe.L < 4f && dx + foe.R > -4f && dy + foe.T < 8f && dy + foe.B > top;
                bool above = 8f - a.Speed.Y - (dy + foe.T) <= 6f;
                if (foe.Attack) { if (touch && (foe.Stays || t < 15)) { score -= Death - 60f * t; return false; } continue; }
                if (touch && above && foe.Stompable) { score += Stomp - 25f * t; if (f < 64) gone |= 1ul << f; a.Speed.Y = -3.2f; a.OnGround = false; continue; }
                if (touch) { score -= Death - 60f * t; return false; }
                if (!above) score -= 60f * Math.Max(0f, 1f - t / 30f);   // within its blow
            }
        }
        return true;
    }

    // ------------------------------------------------------------ the shot
    /// <summary>What a shot along (dx, dy) is worth now: 0 when it meets no monster, or a teammate first.</summary>
    float ShotWorth(List<Vector2> shotPath, Entity? waits, out Entity? target)
    {
        target = null;
        for (int k = 0; k < shotPath.Count; k++)
        {
            var p = shotPath[k];
            foreach (var ally in allies)
                if (Math.Abs(BotWorld.Delta(ally.X - p.X, BotWorld.Width)) < 9f + 0.4f * Math.Min(k, 20) && Math.Abs(BotWorld.Delta(ally.Y + 1f - p.Y, BotWorld.Height)) < 12f + 0.4f * Math.Min(k, 20)) return 0f;
            foreach (var foe in foes)
            {
                if (foe.Attack || foe.Shut || (waits != null && foe.Who == waits) || foe.Flashing) continue;
                float dt = Math.Min(k + 2, 30);
                float x = BotWorld.Delta(foe.Pos.X + foe.Speed.X * dt - p.X, BotWorld.Width), y = BotWorld.Delta(foe.Pos.Y + foe.Speed.Y * dt - p.Y, BotWorld.Height);
                if (x + foe.HL < 1f && x + foe.HR > -1f && y + foe.HT < 1f && y + foe.HB > -1f)
                {
                    // The side it comes from, a few steps back: on the shield it bounces off.
                    if (foe.Shield is float turned && BotBeams.Covered(new Vector2(BotWorld.Delta(shotPath[Math.Max(0, k - 3)].X - foe.Pos.X, BotWorld.Width), BotWorld.Delta(shotPath[Math.Max(0, k - 3)].Y - foe.Pos.Y, BotWorld.Height)), turned)) return 0f;
                    target = foe.Who; return Shot - 28f * k;
                }
            }
        }
        return 0f;
    }

    // ------------------------------------------------------------ where to go
    const int W = 32, H = 24, Far = 9999;
    BotPaths? mapFor; readonly List<int>[] into = new List<int>[W * H];   // the cells a move leads here from
    readonly int[] toGoal = new int[W * H], fromMe = new int[W * H]; readonly Queue<int> queue = new();
    static int CellAt(Point c) => c.Y * W + c.X;

    void Map(BotPaths paths)
    {
        if (ReferenceEquals(mapFor, paths)) return;
        mapFor = paths; given.Clear(); chases.Clear();
        for (int k = 0; k < into.Length; k++) (into[k] ??= new List<int>()).Clear();
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
            if (paths.Stand(x, y)) foreach (var s in paths.Next(new Point(x, y))) into[CellAt(s.To)].Add(y * W + x);
    }

    /// <summary>Moves from every cell to one that touches <paramref name="at"/> (Far: no way known).</summary>
    void Spread(Vector2 at)
    {
        Array.Fill(toGoal, Far); queue.Clear();
        for (int y = 0; y < H; y++) for (int x = 0; x < W; x++)
        {
            if (!mapFor!.Stand(x, y)) continue;
            var c = BotPaths.Centre(new Point(x, y));
            float dx = BotWorld.Delta(at.X - c.X, BotWorld.Width), dy = BotWorld.Delta(at.Y - c.Y, BotWorld.Height);
            // A jump reaches what hangs up to 40 px above its floor.
            if (Math.Abs(dx) <= 12f && dy >= -40f && dy <= 15f) { toGoal[y * W + x] = 0; queue.Enqueue(y * W + x); }
        }
        while (queue.Count > 0) { int c = queue.Dequeue(); foreach (int p in into[c]) if (toGoal[p] == Far) { toGoal[p] = toGoal[c] + 1; queue.Enqueue(p); } }
    }

    void SpreadFrom(Vector2 at)
    {
        Array.Fill(fromMe, Far); queue.Clear();
        if (mapFor!.StandOrLand(at) is not Point s) return;
        fromMe[CellAt(s)] = 0; queue.Enqueue(CellAt(s));
        while (queue.Count > 0)
        {
            int c = queue.Dequeue();
            foreach (var n in mapFor.Next(new Point(c % W, c / W))) { int k = CellAt(n.To); if (fromMe[k] == Far) { fromMe[k] = fromMe[c] + 1; queue.Enqueue(k); } }
        }
    }

    /// <summary>Moves from the archer to <paramref name="at"/>, or Far.</summary>
    int Moves(Vector2 at)
    {
        int best = Far; var c = BotPaths.CellOf(at);
        for (int y = -1; y <= 4; y++) for (int x = -1; x <= 1; x++) best = Math.Min(best, fromMe[(c.Y + y + H) % H * W + (c.X + x + W) % W]);
        return best;
    }

    /// <summary>How far a place is from the goal, in pixels of way; the straight line counts a little, to finish.</summary>
    float Left(Vector2 at, Vector2 goal)
    {
        float straight = ArrowPath.Distance(at, goal);
        int moves = mapFor!.StandOrLand(at) is Point c ? toGoal[CellAt(c)] : Far;
        return moves == Far ? 300f + straight : 12f * moves + 0.3f * straight;
    }

    // A goal it does not get nearer to for 4 seconds is dropped for 10: something the map does not show is in the way.
    // Counted for each goal by itself: it may go back and forth between two of them within one jump.
    sealed class Chase { public Vector2 At; public float Nearest; public int Spent, Seen; }
    readonly List<(Vector2 At, int Until)> given = new(); readonly List<Chase> chases = new(); Vector2 lastGoal; int now, changes;

    Vector2? Goal(Level level, Player me, out string why)
    {
        Vector2? best = null; float near = float.MaxValue; string kind = "";
        SpreadFrom(me.Position); given.RemoveAll(g => g.Until <= now);
        void Offer(Vector2 at, float handicap, string what)
        {
            foreach (var g in given) if (ArrowPath.Distance(g.At, at) < 10f) return;
            int moves = Moves(at); float d = (moves == Far ? 600f : 10f * moves) + 0.2f * ArrowPath.Distance(me.Position, at) + handicap;
            if (d < near) { near = d; best = at; kind = what; }
        }
        foreach (var e in level[GameTags.TeamReviver]) if (e is TeamReviver { PlayerCanRevive: true, AutoRevive: false } r) Offer(r.Position + new Vector2(0f, -8f), -200f, "revive");
        // Dark World, level cleared: the way out, after what is left to pick up nearby.
        foreach (var e in level[GameTags.LightSource]) if (e is DarkWorldPortal { Collidable: true }) Offer(e.Position, foes.Count == 0 ? 60f : 400f, "portal");
        foreach (var e in level[GameTags.Arrow])
            if (e is Arrow lying && BotLootGame.Lies(lying)) Offer(e.Position, me.Arrows.Count == 0 ? -120f : me.Arrows.Count < 3 ? 20f : 120f, "arrow");
        foreach (var e in level[GameTags.TreasureChest]) if (BotLootGame.Closed(e)) Offer(e.Position, 0f, "chest");
        foreach (var e in level[GameTags.PlayerCollectible]) if (BotLootGame.Takes(e, me)) Offer(e.Position, 0f, "pickup");
        if (me.Arrows.HasArrows || best == null) foreach (var f in foes) if (!f.Attack && !f.Shut) Offer(f.Pos, 40f, "monster");
        why = kind;
        if (best is not Vector2 to) return null;
        if (ArrowPath.Distance(lastGoal, to) > 10f) { changes++; lastGoal = to; }
        Spread(to);
        chases.RemoveAll(c => now - c.Seen > 600);
        if (kind == "monster") return best;
        float left = Left(me.Position, to);
        var chase = chases.Find(c => ArrowPath.Distance(c.At, to) < 10f);
        if (chase == null) chases.Add(chase = new Chase { At = to, Nearest = left, Seen = now });
        chase.Spent += Math.Min(now - chase.Seen, 2 * Every); chase.Seen = now;
        if (left < chase.Nearest - 6f) { chase.Nearest = left; chase.Spent = 0; }
        else if (chase.Spent > 240)
        {
            Console.WriteLine($"[TF.Bots] co-op bot P{me.PlayerIndex + 1}: gives up {kind} {to.X:0},{to.Y:0} from {me.X:0},{me.Y:0}");
            given.Add((to, now + 600)); chases.Remove(chase);
        }
        return best;
    }

    void Read(Level level, Player me)
    {
        watch.Restart();
        Look(level, me); Lap(0);
        // Its own copy: the level's is read again while the plan runs.
        var shared = BotWorld.For(level); Lap(1);
        own = shared.CopyInto(own); own.T = 0; Lap(2);
        Fuses(level, own); Beams(level);
        if (Blind) dangers.Clear(); else dangers.Read(level, own, BlastBlind ? null : (at, frames) => fuses.Add(at, frames)); Lap(3);
        start = BotSearch.SnapshotFull(me); seat = me.PlayerIndex; dodging = me.State == Player.PlayerStates.Dodging;
        var paths = BotPaths.For(level); Lap(4);
        Map(paths); Lap(5);
        goal = Goal(level, me, out why); Lap(6);
        nav = null;
        if (goal is Vector2 g && me.OnGround && paths.FirstStep(BotPaths.CellOf(me.Position), BotPaths.CellOf(g)) is BotPaths.Step s) nav = BotPaths.ToMacro(s, me.Position);
        Lap(7);
        canShoot = me.Arrows.HasArrows && me.State == Player.PlayerStates.Normal;
        calm = flights.Count == 0 && fuses.Count == 0 && beams.Count == 0 && !dangers.Any && dangers.GhostTarget < 0 && !foes.Exists(f => f.Stays || !f.Harmless && ArrowPath.Distance(f.Pos, me.Position) < 110f);
        for (int c = 0; c < shotPaths.Length; c++)
        {
            (shotPaths[c] ??= new()).Clear(); var m = BotMacro.All[c];
            if (canShoot && m.What == BotMacro.Kind.Shoot) shotPaths[c].AddRange(ArrowPath.PredictShot(level, seat, me.Position + new Vector2(0f, -1f), (float)Math.Atan2(m.Dy, m.Dx), ShotFrames, 1f));
        }
        where = me.Position; arrowsLeft = me.Arrows.Count;
        Lap(8);
        double all = watch.Elapsed.TotalMilliseconds; worstReadMs = Math.Max(worstReadMs, all);
        if (all >= SlowReadMs) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] co-op bot P{seat + 1} slow reading {all:0.0} ms, frame {(int)level.FrameCounter}: ") + string.Join(", ", Array.ConvertAll(StageList, k => FormattableString.Invariant($"{Stages[k]} {laps[k]:0.0}"))));
    }

    // Where a slow reading's time goes.
    const double SlowReadMs = 8;
    static readonly string[] Stages = { "monsters", "tiles", "copy", "dangers", "paths", "moves", "goal", "way", "shots" };
    static readonly int[] StageList = { 0, 1, 2, 3, 4, 5, 6, 7, 8 };
    readonly double[] laps = new double[9]; double lapped;
    void Lap(int k) { double now = watch.Elapsed.TotalMilliseconds; if (k == 0) lapped = 0; laps[k] = now - lapped; lapped = now; }

    /// <summary>Points for each pixel deep among a dying boss's blasts: more than any goal is worth.</summary>
    const float ZonePull = 8f;

    /// <summary>The best move from what <see cref="Read"/> left: nothing of the game is touched, so it runs on any thread.</summary>
    void Think()
    {
        watch.Restart(); var world = own!; world.T = 0;
        float best = float.MinValue; var (running, ran, held, waits) = asked; var chosen = running; int at = ran; Entity? aimed = null;
        for (int c = -1; c < BotMacro.All.Length; c++)
        {
            // First the running move, kept when nothing is clearly better.
            var m = c < 0 ? running : BotMacro.All[c]; int from = c < 0 ? ran : 0;
            if (c < 0 && (m.What == BotMacro.Kind.Shoot || ran == 0 || ran >= m.Length)) continue;
            if (m.What is BotMacro.Kind.Dodge or BotMacro.Kind.Hyper && from == 0 && (dodging || start.DodgeCooldown)) continue;
            float score = c < 0 ? 30f : 0f; Entity? target = null;
            if (m.What == BotMacro.Kind.Shoot)
            {
                float worth = canShoot ? ShotWorth(shotPaths[c], waits, out target) : 0f;
                if (worth <= 0f) continue;
                score += worth;
            }
            else if (m.What is BotMacro.Kind.Dodge or BotMacro.Kind.Hyper) score -= 70f;
            if (nav is BotMacro n && n.What == m.What && n.Dx == m.Dx) score += 120f;
            var a = start; var last = held; ulong gone = 0; var met = dangers.Start(); int cut = Math.Min(Horizon, m.Length - from);
            if (Run(world, ref a, m, from, 0, cut, ref last, ref score, ref gone, ref met, seat))
            {
                float follow = float.MinValue;
                foreach (var n2 in Next)
                {
                    if (calm && n2.What == BotMacro.Kind.Dodge) continue;
                    if (n2.What == BotMacro.Kind.Dodge && (a.DodgeCooldown || a.Dodging)) continue;
                    var b = a; var l = last; ulong g2 = gone; var met2 = met; float s2 = 0f;
                    if (Run(world, ref b, n2, 0, cut, Horizon, ref l, ref s2, ref g2, ref met2, seat) && goal is Vector2 to) s2 -= Left(b.Pos, to);
                    if (fuses.AnyZone) s2 -= ZonePull * fuses.Inside(b.Pos);
                    if (n2.What == BotMacro.Kind.Dodge) s2 -= 70f;
                    if (s2 > follow) follow = s2;
                }
                score += follow;
            }
            if (score > best) { best = score; chosen = m; at = from; aimed = target; }
        }
        found = (best, chosen, at, aimed); thinkMs = watch.Elapsed.TotalMilliseconds;
    }

    void Settle()
    {
        var (best, chosen, at, aimed) = found;
        worstMs = Math.Max(worstMs, thinkMs); sincePlan = 0;
        if (at == 0) { current = chosen; clock = 0; }
        if (current.What == BotMacro.Kind.Shoot && at == 0) { shotAt = aimed; shotWait = 40; shots++; }
        if (sinceLog >= 60)
        {
            sinceLog = 0;
            Console.WriteLine($"[TF.Bots] co-op bot P{seat + 1}: {current} = {best:0}, at {where.X:0},{where.Y:0} arrows {arrowsLeft}, monsters and blows {foes.Count}, goal {why} {goal?.X:0},{goal?.Y:0}, shots {shots}, goal changes {changes}, worst plan {worstMs:0.0} ms, the game waited {worstWaitMs:0.0} ms and read {worstReadMs:0.0} ms at most, {late} frames late"); late = 0; worstMs = worstWaitMs = worstReadMs = 0; changes = 0;
        }
    }
}
