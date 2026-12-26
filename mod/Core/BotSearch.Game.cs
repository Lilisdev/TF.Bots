using System;
using System.Collections.Generic;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of BotSearch: the search's start state read from the running level
/// (Bot.Arena fills it from its own arena instead).</summary>
internal sealed partial class BotSearch
{
    // Plain reflection, not AccessTools.FieldRefAccess: that one emits IL (a DynamicMethod) the
    // first time, and with the bot on the browser menu stayed on Loading (06/12). Read a few
    // times per plan only.
    static readonly System.Reflection.FieldInfo dodgeCooldownField = AccessTools.Field(typeof(Player), "dodgeCooldown"),
        canVarJumpField = AccessTools.Field(typeof(Player), "canVarJump"), graceField = AccessTools.Field(typeof(Player), "jumpGraceCounter"),
        lastPlatformField = AccessTools.Field(typeof(Player), "lastPlatform"), autoBounceField = AccessTools.Field(typeof(Player), "autoBounce"), slipperyField = AccessTools.Field(typeof(Player), "slipperyControl"),
        dodgeEndField = AccessTools.Field(typeof(Player), "dodgeEndCounter"), catchField = AccessTools.Field(typeof(Player), "dodgeCatchCounter"), dodgeStallField = AccessTools.Field(typeof(Player), "dodgeStallCounter"),
        // Walls (SimArcher.Walls; read only when the search models them).
        wallStickField = AccessTools.Field(typeof(Player), "wallStickMax"), autoMoveField = AccessTools.Field(typeof(Player), "autoMove"),
        graceLedgeField = AccessTools.Field(typeof(Player), "graceLedgeDir"), jumpBufferField = AccessTools.Field(typeof(Player), "jumpBufferCounter");
    internal static bool dodgeCooldownRef(Player p) => dodgeCooldownField != null && (bool)dodgeCooldownField.GetValue(p)!;
    static bool canVarJumpRef(Player p) => canVarJumpField != null && (bool)canVarJumpField.GetValue(p)!;
    static float CounterValue(System.Reflection.FieldInfo? f, Player p) => f?.GetValue(p) is Counter c ? c.Value : 0f;

    // The dodge cooldown's time left (user, 11/12: "dodge cooldown should be an input to bots"): the
    // game ends it with an action its scheduler runs 25 frames after the dodge; the scheduler's
    // own lists hold the frames left (read by reflection, a few times a plan).
    static readonly System.Reflection.FieldInfo? schedulerField = AccessTools.Field(typeof(Player), "scheduler"),
        actionsField = AccessTools.Field(typeof(Scheduler), "actions"), countersField = AccessTools.Field(typeof(Scheduler), "counters");

    /// <summary>Frames (60 Hz) until <paramref name="p"/>'s dodge cooldown ends; the full 25 when it
    /// cannot be read (or the dodge is still running: the cooldown starts when it ends); 0 without one.</summary>
    internal static int CooldownLeft(Player p)
    {
        if (!dodgeCooldownRef(p)) return 0;
        try
        {
            if (schedulerField?.GetValue(p) is Scheduler s && actionsField?.GetValue(s) is System.Collections.Generic.List<Action> actions
                && countersField?.GetValue(s) is System.Collections.Generic.List<float> counters)
                for (int i = 0; i < actions.Count && i < counters.Count; i++)
                    if (actions[i].Method.Name == "DodgeCooldown") return Math.Clamp((int)Math.Ceiling(counters[i]), 1, BotSim.DodgeCooldownTime);
        }
        catch (Exception) { }
        return BotSim.DodgeCooldownTime;
    }

    /// <summary>The forward model's view of a live archer (private counters read by reflection).</summary>
    internal static SimArcher Snapshot(Player p)
    {
        var a = AsItIs(p);
        if (p.Level?.Session?.MatchSettings?.Variants is not { } v || p.PlayerIndex < 0) return a;
        int seat = p.PlayerIndex;
        // A cooldown that never ends: every brain reads the cooldown. The dodge that kills unless it catches an arrow: a bot never tries it.
        a.NoDodge = NoDodge(v, seat);
        if (a.NoDodge && !a.Dodging) { a.DodgeCooldown = true; a.CooldownLeft = 0; }
        a.FarDodge = v.SuperDodging[seat]; a.Heavy = v.Encumbrance[seat]; a.Clumsy = v.ClumsyArchers[seat];
        a.AirJump = (byte)(!v.DoubleJumping[seat] ? 0 : airJumpField?.GetValue(p) is true ? 2 : 1);
        a.Floors = (sbyte)(v.SlipperyFloors[seat] ? 1 : v.NoSlipping[seat] ? -1 : 0);
        return a;
    }
    static readonly System.Reflection.FieldInfo? airJumpField = AccessTools.Field(typeof(Player), "canDoubleJump");
    internal static bool NoDodge(MatchVariants v, int seat) => v.NoDodging[seat] || v.CursedDodges[seat] && TFGame.PlayerInputs[seat] is BotInput;

    static SimArcher AsItIs(Player p) => new()
    {
        // The floor as its next update will find it: OnGround is the last one's, from before its move.
        Pos = p.Position, Speed = p.Speed, OnGround = p.State == Player.PlayerStates.LedgeGrab ? p.OnGround : p.CheckBelow(), Facing = (int)p.Facing,
        Aiming = p.Aiming, Arrows = p.Arrows.Count, Sliding = p.DodgeSliding,
        Dodging = p.State == Player.PlayerStates.Dodging,
        DodgeCooldown = dodgeCooldownRef(p), CanVarJump = canVarJumpRef(p),
        Grace = (int)CounterValue(graceField, p), DodgeEnd = (int)CounterValue(dodgeEndField, p), DodgeStall = (int)CounterValue(dodgeStallField, p),
        // The game's cooldown is a scheduled action: its frames left read from the scheduler (the
        // full 25 when unreadable: worst case for the bot); see AddFoe for the enemy's.
        // While dodging the cooldown is not counting yet (BotSim starts it when the dodge ends).
        Held = (int)Math.Ceiling(CounterValue(catchField, p)),
        CooldownLeft = p.State == Player.PlayerStates.Dodging ? 0 : CooldownLeft(p),
        Pad = lastPlatformField?.GetValue(p) is JumpPad, AutoBounce = autoBounceField?.GetValue(p) is true,
        Slip = slipperyField?.GetValue(p) is float hold ? Math.Clamp(1f - hold, 0f, 1f) : 0f,
        Boots = p.HasSpeedBoots, Wings = p.HasWings, Flap = p.HasWings && flapField?.GetValue(p) is float flap ? Math.Clamp(1f - flap, 0f, 1f) : 0f,
        // Past its time any jump or dodge breaks the cage, and 30 frames later it breaks by itself.
        CageAt = p.Prism?.Position ?? default, CageLeft = p.Prism != null && cageField?.GetValue(p.Prism) is float cage ? Math.Max(1, (int)cage) : 0,
    };
    static readonly System.Reflection.FieldInfo? flapField = AccessTools.Field(typeof(Player), "flapGravity"), cageField = AccessTools.Field(typeof(Prism), "counter"),
        boltTurnField = AccessTools.Field(typeof(BoltArrow), "canTurnCounter");
    /// <summary>Frames before a bolt may turn sharply again.</summary>
    internal static int TurnOf(Arrow arrow) => arrow is BoltArrow && boltTurnField?.GetValue(arrow) is Counter c ? Math.Max(0, (int)Math.Ceiling(c.Value)) : 0;
    internal static int DrillOf(Arrow arrow) => arrow is not DrillArrow ? 0 : arrow.State == Arrow.ArrowStates.Drilling ? 1 : arrow.HasDrilled ? 2 : 0;
    /// <summary>This arrow turns toward archers (the "no seeking arrows" variant stops it).</summary>
    internal static bool Homes(Level level, Arrow arrow) => arrow.PlayerIndex < 0 || !level.Session.MatchSettings.Variants.NoSeekingArrows[arrow.PlayerIndex];

    /// <summary>The wall and ledge state of a live archer (SimArcher.Walls): the ledge hang, the
    /// wall stick, the autoMove with its frames left (the scheduler's FinishAutoMove), the
    /// grace ledge direction, the jump buffer.</summary>
    static void SnapshotWalls(Player p, ref SimArcher a)
    {
        a.Walls = true;
        a.Ledge = p.State == Player.PlayerStates.LedgeGrab;
        if (wallStickField?.GetValue(p) is float stick) a.WallStick = Math.Max(0f, stick - 0.5f);
        a.AutoMove = autoMoveField?.GetValue(p) is int am ? am : 0;
        a.GraceLedgeDir = graceLedgeField?.GetValue(p) is int gl ? gl : 0;
        a.JumpBuffer = (int)Math.Ceiling(CounterValue(jumpBufferField, p));
        a.AutoMoveLeft = a.AutoMove != 0 ? ScheduledFrames(p, "FinishAutoMove", BotSim.WallJumpAutoMove) : 0;
    }

    /// <summary>Frames left before the scheduler runs <paramref name="method"/> (<paramref name="fallback"/> when unreadable).</summary>
    static int ScheduledFrames(Player p, string method, int fallback)
    {
        try
        {
            if (schedulerField?.GetValue(p) is Scheduler s && actionsField?.GetValue(s) is System.Collections.Generic.List<Action> actions
                && countersField?.GetValue(s) is System.Collections.Generic.List<float> counters)
                for (int i = 0; i < actions.Count && i < counters.Count; i++)
                    if (actions[i].Method.Name == method) return Math.Max(1, (int)Math.Ceiling(counters[i]));
        }
        catch (Exception) { }
        return fallback;
    }

    /// <summary>The bot ping's buttons not yet applied (BotInput fills them before each plan).</summary>
    internal readonly SimInput[] ModPending = new SimInput[MaxPending];
    internal int ModPendingCount;

    readonly List<Vector2> pathBuffer = new(H);
    Player me = null!;
    readonly Player[] foes = new Player[MaxFoes];

    int preparedNodes;
    /// <summary>Back to the state <see cref="Prepare"/> left, to run the same search again (tests).</summary>
    internal void Prepared() => Nodes = preparedNodes;

    BotWorld? ownWorld;
    Action<Vector2, int>? orbBlast;
    BotPaths? ownPaths;

    /// <summary>Reads the level's current state. After it <see cref="Run"/> touches no object of the game and nothing another
    /// search uses: it may run on another thread.</summary>
    public void Prepare(Level level, Player me)
    {
        this.me = me;
        Drags = !BotStrategy.NoDrags && level.Session?.MatchSettings is { SoloMode: false } ? Dragging(level.FrameCounter) : 0f;
        var start = Snapshot(me);
        if (ModelsWalls) SnapshotWalls(me, ref start);
        Begin(ownWorld = BotWorld.For(level).CopyInto(ownWorld), start);
        if (PlansFromNow) SetPending(ModPending.AsSpan(0, ModPendingCount));
        Paths = ownPaths = BotPaths.For(level).CopyInto(ownPaths);
        BlastBackPx = BotBlast.GameBackPx;
        Seat = me.PlayerIndex;
        Hazards.Read(level, world, ModelsBlasts ? orbBlast ??= (at, frame) => AddBlast(at, frame, BlastKind.Bomb) : null);
        if (ModelsBlasts) SetShotBlast(NextShotBlast(me));
        if (ModelsSpecials != 0) SetShotKind(NextShotKind(me));
        if (Sight != null) GatherSeen(level, Sight);
        else
        {
            GatherFoes(level);
            GatherAllies(level);
            GatherArrows(level);
            GatherPickups(level);
        }
        preparedNodes = Nodes;
    }

    /// <summary>The running shot's release checked against the teammates from the level's current
    /// state (BotBrain.ReleaseNext; see <see cref="ReleaseMeetsAlly(BotMacro, int, bool, bool)"/>).</summary>
    public bool ReleaseMeetsAlly(Level level, Player me, bool prevJump, bool prevDodge, BotMacro shot, int clock)
    {
        this.me = me;
        var start = Snapshot(me);
        if (ModelsWalls) SnapshotWalls(me, ref start);
        Begin(BotWorld.For(level), start);
        if (Sight != null) SeenAllies(level, Sight); else GatherAllies(level);
        return ReleaseMeetsAlly(shot, clock, prevJump, prevDodge);
    }

    void GatherFoes(Level level)
    {
        int n = 0;
        // Nearest enemies first (ties: lower player index), kept sorted by insertion: the first
        // one replies in the search.
        foreach (var e in level[GameTags.Player])
        {
            if (e is not Player p || p == me || p.Dead || !me.IsEnemy(p)) continue;
            float d = ArrowPath.Distance(me.Position, p.Position);
            int at = n;
            while (at > 0 && Closer(d, p.PlayerIndex, foes[at - 1])) at--;
            if (at >= MaxFoes) continue;
            for (int k = Math.Min(n, MaxFoes - 1); k > at; k--) foes[k] = foes[k - 1];
            foes[at] = p;
            if (n < MaxFoes) n++;
        }
        for (int f = 0; f < n; f++)
        {
            var foe = Snapshot(foes[f]);
            if (ModelsWalls) SnapshotWalls(foes[f], ref foe);
            AddFoe(foe, ModelsBlasts ? NextShotBlast(foes[f]) : BlastKind.None, ModelsSpecials != 0 ? NextShotKind(foes[f]) : ArrowKind.Normal, foes[f].PlayerIndex);
        }
    }

    /// <summary>Teammates (not enemies by the game's own Player.IsEnemy: both archers in Quest and
    /// Dark World, a team in team Versus) the bot's arrows can hurt (the game's Session.CanHurtPlayer:
    /// all of them unless the no-friendly-fire variant is on), in the level's order (at most three
    /// others: MaxAllies holds them all).</summary>
    void GatherAllies(Level level)
    {
        int n = 0;
        foreach (var e in level[GameTags.Player])
        {
            if (n >= MaxAllies) break;
            if (e is not Player p || p == me || p.Dead || me.IsEnemy(p) || !level.Session.CanHurtPlayer(me.PlayerIndex, p.PlayerIndex)) continue;
            var ally = Snapshot(p);
            if (ModelsWalls) SnapshotWalls(p, ref ally);
            // A bot teammate on this device: its running macro (AllyPlan), its archer InputDelay frames behind its brain.
            if (BotInput.RunningOf(p.PlayerIndex) is (BotMacro plan, int clock)) AddAlly(ally, plan, clock - InputDelay);
            else AddAlly(ally);
            n++;
        }
    }

    bool Closer(float d, int index, Player other)
    {
        float od = ArrowPath.Distance(me.Position, other.Position);
        return d < od || (d == od && index < other.PlayerIndex);
    }

    void GatherArrows(Level level)
    {
        int n = 0;
        foreach (var e in level[GameTags.Arrow])
        {
            if (n >= MaxArrows) break;
            if (e is not Arrow arrow) continue;
            var raw = KindOf(arrow);
            var kind = ModelsSpecials != 0 ? Modelled(raw) : ArrowKind.Normal;
            // A drill inside a solid is still on its way (ArrowStates.Drilling).
            bool flying = ArrowPath.Flying(arrow) || (kind == ArrowKind.Drill && arrow.State == Arrow.ArrowStates.Drilling);
            int index = -1;
            if (arrow.Dangerous && flying && arrow is not ToyArrow)
            {
                var path = kind == ArrowKind.Normal ? ArrowPath.Predict(level, arrow, H, 1f, pathBuffer) : PredictSpecial(level, arrow, kind);
                uint hurts = arrow.CannotHit != me ? 1u : 0u;
                for (int f = 0; f < foeCount; f++) if (arrow.CannotHit != foes[f]) hurts |= 2u << f;
                index = AddArrow(path, hurts, raw);
                if (kind == ArrowKind.Prism) MarkPrism(index);
                // A bolt or feather is flown again in each run toward that run's archer.
                // (and any arrow, toward one that it passes near).
                if (Homes(level, arrow))
                {
                    uint who = arrow.PlayerIndex != me.PlayerIndex ? 1u : 0u;
                    for (int f = 0; f < foeCount; f++) if (arrow.PlayerIndex != foes[f].PlayerIndex) who |= 2u << f;
                    AddSeekingArrow(index, kind, arrow.Position, arrow.Speed, ArrowPath.ShootingCounter(arrow), 0, TurnOf(arrow), who, BouncesOf(arrow), DrillOf(arrow));
                }
                n++;
            }
            if (ModelsBlasts) GatherBlast(level, arrow, flying, index);
            // A trigger arrow of a live archer: it blasts the others coming near it (its owner detonates it).
            if (kind == ArrowKind.Trigger && (flying ? index >= 0 : arrow.State == Arrow.ArrowStates.Stuck || arrow.State == Arrow.ArrowStates.LayingOnGround) && OwnerAlive(level, arrow.PlayerIndex))
            {
                uint who = arrow.PlayerIndex != me.PlayerIndex ? 1u : 0u;
                for (int f = 0; f < foeCount; f++) if (arrow.PlayerIndex != foes[f].PlayerIndex) who |= 2u << f;
                AddTrigger(flying ? index : -1, arrow.Position, who);
            }
        }
        if ((ModelsSpecials & SpecialBit(ArrowKind.Bramble)) != 0) GatherBrambles(level);
    }

    // Special arrows (ModelsSpecials; docs/bot.md, "Special arrows in the search"): LaserArrow's
    // Bounced (bounces made, of LaserBounces), Brambles' delayAlarm (frames before a patch hurts).
    static readonly System.Reflection.PropertyInfo? laserBouncedProp = AccessTools.Property(typeof(LaserArrow), "Bounced");
    static readonly System.Reflection.FieldInfo? brambleDelayField = AccessTools.Field(typeof(Brambles), "delayAlarm"), brambleOutField = AccessTools.Field(typeof(Brambles), "tweenedOut");
    readonly Vector2[] seekBuffer = new Vector2[4];

    static bool OwnerAlive(Level level, int index)
    {
        foreach (var e in level[GameTags.Player]) if (e is Player p && p.PlayerIndex == index) return !p.Dead;
        return false;
    }

    /// <summary>The kind of a game arrow (ArrowKind numbers the game's ArrowTypes; bombs only for
    /// the value features: ModelsSpecials never holds them).</summary>
    internal static ArrowKind KindOf(Arrow arrow) => arrow switch
    {
        SuperBombArrow => ArrowKind.SuperBomb, BombArrow => ArrowKind.Bomb, LaserArrow => ArrowKind.Laser, DrillArrow => ArrowKind.Drill, BrambleArrow => ArrowKind.Bramble,
        BoltArrow => ArrowKind.Bolt, FeatherArrow => ArrowKind.Feather,
        _ => arrow.ArrowType is ArrowTypes.Trigger or ArrowTypes.Prism ? (ArrowKind)(int)arrow.ArrowType : ArrowKind.Normal,
    };

    /// <summary>A special arrow's path by BotSpecials (a laser with its bounces left, a drill in or
    /// past its solid, a bolt or feather seeking the archers other than its owner where they are
    /// now); a bramble arrow that sticks within the horizon leaves a patch (the arena's diamond,
    /// BrambleDelay frames later: approximated).</summary>
    List<Vector2> PredictSpecial(Level level, Arrow arrow, ArrowKind kind)
    {
        int bounces = BouncesOf(arrow), drill = DrillOf(arrow);
        int n = 0;
        if (kind is ArrowKind.Bolt or ArrowKind.Feather)
            foreach (var e in level[GameTags.Player])
                if (e is Player p && !p.Dead && p.PlayerIndex != arrow.PlayerIndex && n < seekBuffer.Length) seekBuffer[n++] = p.Position;
        bool stuck = BotSpecials.Predict(world, kind, arrow.Position, arrow.Speed, ArrowPath.ShootingCounter(arrow), bounces, drill, 0, TurnOf(arrow), seekBuffer.AsSpan(0, n), H, pathBuffer);
        if (stuck && kind == ArrowKind.Bramble)
            AddBramble(pathBuffer.Count > 0 ? pathBuffer[^1] : arrow.Position, pathBuffer.Count + BotSpecials.BrambleDelay, BotSpecials.BrambleRadius);
        return pathBuffer;
    }

    /// <summary>The level's bramble patches (Brambles pieces, every layer): deadly where their
    /// collider is, from when their growth delay (delayAlarm) runs out.</summary>
    void GatherBrambles(Level level)
    {
        foreach (var layer in level.Layers.Values)
            foreach (var piece in layer.GetList<Brambles>())
            {
                if (BramblePatch(piece) is BotSight.Patch p) AddBramble(p.At, p.From, 0f, p.Half);
            }
    }

    /// <summary>One piece of brambles, null when harmless.</summary>
    internal static BotSight.Patch? BramblePatch(Brambles piece)
    {
        if (piece.Collider == null) return null;
        int from = 0;
        if (!piece.Collidable)
        {
            // Not yet: a delay, then BrambleGrowth frames of growing. Shrinking, or gone: harmless.
            if (brambleOutField?.GetValue(piece) is true) return null;
            if (brambleDelayField?.GetValue(piece) is Alarm { Active: true } delay) from = (int)Math.Ceiling(delay.FramesLeft) + BotSpecials.BrambleGrowth - 1;
            else foreach (var part in piece.Components) if (part is Tween { Active: true } growth) from = Math.Max(0, (int)Math.Ceiling(growth.FramesLeft) - 1);
        }
        var c = piece.Collider;
        return new BotSight.Patch { At = new Vector2(c.AbsoluteLeft + c.Width / 2f, c.AbsoluteTop + c.Height / 2f), From = from, Half = new Vector2(c.Width / 2f, c.Height / 2f) };
    }

    /// <summary>With infinite lasers, one that will not stop within any horizon.</summary>
    internal static int BouncesOf(Arrow arrow) => arrow is not LaserArrow ? 0 : arrow.PlayerIndex >= 0 && arrow.Level?.Session?.MatchSettings?.Variants?.InfiniteLasers[arrow.PlayerIndex] == true ? -1000
        : laserBouncedProp?.GetValue(arrow) is int b ? b : 0;

    // ------------------------------------------------------------ with a reaction time
    /// <summary>What a bot with a reaction time knows of the level (BotInput sets it before each plan); null: it sees the level itself.</summary>
    internal BotSight? Sight;
    readonly int[] seenFoe = new int[MaxFoes];

    void GatherSeen(Level level, BotSight s)
    {
        // Enemies nearest first, as GatherFoes.
        int n = 0;
        for (int o = 0; o < s.Others.Count; o++)
        {
            var x = s.Others[o]; if (!me.IsEnemy(x.Who)) continue;
            float d = ArrowPath.Distance(me.Position, x.A.Pos); int at = n;
            while (at > 0 && ArrowPath.Distance(me.Position, s.Others[seenFoe[at - 1]].A.Pos) is float od && (d < od || d == od && x.Index < s.Others[seenFoe[at - 1]].Index)) at--;
            if (at >= MaxFoes) continue;
            for (int k = Math.Min(n, MaxFoes - 1); k > at; k--) seenFoe[k] = seenFoe[k - 1];
            seenFoe[at] = o; if (n < MaxFoes) n++;
        }
        for (int f = 0; f < n; f++) { var x = s.Others[seenFoe[f]]; AddFoe(x.A, ModelsBlasts ? x.Blast : BlastKind.None, ModelsSpecials != 0 ? x.Shot : ArrowKind.Normal, x.Index); }
        SeenAllies(level, s);
        int mine = me.PlayerIndex, arrows = 0;
        uint Others(int owner) { uint w = owner != mine ? 1u : 0u; for (int f = 0; f < foeCount; f++) if (owner != s.Others[seenFoe[f]].Index) w |= 2u << f; return w; }
        foreach (var a in s.Arrows)
        {
            if (a.Pickup) AddPickup(a.E.Pos, false);
            if (arrows >= MaxArrows) continue;
            var kind = ModelsSpecials != 0 ? Modelled(a.E.Kind) : ArrowKind.Normal; bool flying = a.E.Flying && (a.E.Drill != 1 || kind == ArrowKind.Drill); int index = -1;
            if (flying && (a.Dangerous || a.E.Drill == 1))
            {
                if (kind == ArrowKind.Normal) BotSight.Path(level, a, H, 1f, pathBuffer);
                else
                {
                    int t = 0;
                    if (Seeks(kind))
                    {
                        if (a.E.Owner != mine) seekBuffer[t++] = me.Position;
                        foreach (var o in s.Others) if (o.Index != a.E.Owner && t < seekBuffer.Length) seekBuffer[t++] = o.A.Pos;
                    }
                    if (BotSpecials.Predict(world, kind, a.E.Pos, a.E.Speed, a.E.Counter, a.E.Bounces, a.E.Drill, 0, a.E.TurnCd, seekBuffer.AsSpan(0, t), H, pathBuffer) && kind == ArrowKind.Bramble)
                        AddBramble(pathBuffer.Count > 0 ? pathBuffer[^1] : a.E.Pos, pathBuffer.Count + BotSpecials.BrambleDelay, BotSpecials.BrambleRadius);
                }
                index = AddArrow(pathBuffer, Others(a.CannotHit), a.E.Kind);
                if (kind == ArrowKind.Prism) MarkPrism(index);
                if (a.Homes) AddSeekingArrow(index, kind, a.E.Pos, a.E.Speed, a.E.Counter, 0, a.E.TurnCd, Others(a.E.Owner), a.E.Bounces, a.E.Drill);
                arrows++;
            }
            if (ModelsBlasts && a.E.Fuse >= 0 && a.E.Fuse < H + LateBlastFrames && a.E.Kind is ArrowKind.Bomb or ArrowKind.SuperBomb && a.E.Fuse >= 0)
            {
                var tip = a.E.Pos; var heading = a.E.Flying ? a.E.Speed : a.Heading;
                if (a.E.Flying)
                {
                    var path = BotSight.Path(level, a, a.E.Fuse + 2, 1f, blastPathBuffer);
                    if (path.Count > 0) { int k = Math.Min(a.E.Fuse, path.Count - 1); tip = path[k]; var prev = k > 0 ? path[k - 1] : a.E.Pos; if (tip != prev) heading = tip - prev; }
                }
                AddBlast(BotBlast.Centre(world, tip, heading, BlastBackPx), a.E.Fuse, a.E.Kind == ArrowKind.SuperBomb ? BlastKind.Super : BlastKind.Bomb, index);
            }
            if (kind == ArrowKind.Trigger && (flying ? index >= 0 : !a.E.Flying) && (a.E.Owner == mine || s.Others.Exists(o => o.Index == a.E.Owner))) AddTrigger(flying ? index : -1, a.E.Pos, Others(a.E.Owner));
        }
        if ((ModelsSpecials & SpecialBit(ArrowKind.Bramble)) != 0) foreach (var p in s.Brambles) AddBramble(p.At, p.From, p.Radius, p.Half);
        foreach (var c in s.Chests) AddPickup(c, true);
        foreach (var c in s.Pickups) AddPickup(c, true);
    }

    /// <summary>Teammates as seen; what their brains plan is not known to a bot with a reaction time.</summary>
    void SeenAllies(Level level, BotSight s)
    {
        foreach (var x in s.Others) if (!me.IsEnemy(x.Who) && level.Session.CanHurtPlayer(me.PlayerIndex, x.Index)) AddAlly(x.A);
    }

    // The bombs' fuses (BombArrow / SuperBombArrow's private explodeAlarm: a Persist alarm of 50
    // frames started on the shot, stopped when the arrow is dropped; Explode when it runs out).
    static readonly System.Reflection.FieldInfo? bombAlarmField = AccessTools.Field(typeof(BombArrow), "explodeAlarm"),
        superAlarmField = AccessTools.Field(typeof(SuperBombArrow), "explodeAlarm");
    /// <summary>Frames before a lit bomb's blast (0: at the next update), -1 when the arrow is no lit bomb.</summary>
    internal static int FuseLeft(Arrow arrow)
    {
        var field = arrow is SuperBombArrow ? superAlarmField : arrow is BombArrow ? bombAlarmField : null;
        return field?.GetValue(arrow) is Alarm alarm && alarm.Active ? Math.Max(0, (int)Math.Ceiling(alarm.FramesLeft) - 1) : -1;
    }

    /// <summary>An archer's whole state for the shared analyses (BotAnalysis): walls, ledge and ducking included.</summary>
    internal static SimArcher SnapshotFull(Player p)
    {
        var a = Snapshot(p);
        SnapshotWalls(p, ref a);
        a.Ducking = p.State == Player.PlayerStates.Ducking;
        return a;
    }

    readonly List<Vector2> blastPathBuffer = new(H + LateBlastFrames);

    /// <summary>A lit bomb (ModelsBlasts): its blast at the frame its fuse runs out, where it is
    /// then (a flying one along its predicted path), <see cref="BotBlast.GameBackPx"/> behind its tip
    /// as the game's Explode. <paramref name="index"/>: its AddArrow index while flying (a catch defuses it).</summary>
    void GatherBlast(Level level, Arrow arrow, bool flying, int index)
    {
        var kind = arrow is SuperBombArrow ? BlastKind.Super : arrow is BombArrow ? BlastKind.Bomb : BlastKind.None;
        if (kind == BlastKind.None) return;
        if ((kind == BlastKind.Super ? superAlarmField : bombAlarmField)?.GetValue(arrow) is not Alarm alarm || !alarm.Active) return;
        // The alarm counts down after the arrow's move each update and fires at 0: search frame t
        // is update t + 1.
        int at = Math.Max(0, (int)Math.Ceiling(alarm.FramesLeft) - 1);
        if (at >= H + LateBlastFrames) return;
        AddBlast(BlastOf(level, world, arrow, flying, at, BlastBackPx, blastPathBuffer), at, kind, index);
    }

    /// <summary>Where a lit arrow goes off.</summary>
    internal static Vector2 BlastOf(Level level, BotWorld world, Arrow arrow) => BlastOf(level, world, arrow, ArrowPath.Flying(arrow), FuseLeft(arrow), BotBlast.GameBackPx, null);

    static Vector2 BlastOf(Level level, BotWorld world, Arrow arrow, bool flying, int at, float backPx, List<Vector2>? buffer)
    {
        var tip = arrow.Position;
        var heading = new Vector2((float)Math.Cos(arrow.Direction), (float)Math.Sin(arrow.Direction));
        if (flying)
        {
            var path = ArrowPath.Predict(level, arrow, at + 2, 1f, buffer);
            if (path.Count > 0)
            {
                int k = Math.Min(at, path.Count - 1);
                tip = path[k];
                var prev = k > 0 ? path[k - 1] : arrow.Position;
                if (tip != prev) heading = tip - prev;
            }
        }
        return BotBlast.Centre(world, tip, heading, backPx);
    }

    /// <summary>The blast of the arrow <paramref name="p"/> fires next: its quiver's first (the game
    /// shoots ArrowList.UseArrow's Arrows[0]; specials are sorted before normal arrows).</summary>
    internal static BlastKind NextShotBlast(Player p) => p.Arrows.Count == 0 ? BlastKind.None : p.Arrows.Arrows[0] switch
    {
        ArrowTypes.Bomb => BlastKind.Bomb, ArrowTypes.SuperBomb => BlastKind.Super, _ => BlastKind.None,
    };

    /// <summary>The kind of the arrow <paramref name="p"/> fires next: its quiver's first (ArrowKind
    /// numbers the game's ArrowTypes).</summary>
    internal static ArrowKind NextShotKind(Player p) => p.Arrows.Count == 0 ? ArrowKind.Normal : (ArrowKind)(int)p.Arrows.Arrows[0];

    void GatherPickups(Level level)
    {
        foreach (var e in level[GameTags.Arrow])
            if (e is Arrow a && BotLootGame.Lies(a)) AddPickup(a.Position, false);
        foreach (var e in level[GameTags.TreasureChest])
            if (BotLootGame.Closed(e)) AddPickup(e.Position, true);
        // What came out of one is worth as much.
        foreach (var e in level[GameTags.PlayerCollectible])
            if (BotLootGame.Takes(e, me)) AddPickup(e.Position, true);
    }
}
