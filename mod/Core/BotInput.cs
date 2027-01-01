using System;
using System.Collections.Generic;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The bot's controller (docs/bot.md): a PlayerInput the game reads like any other,
/// whose buttons come from the running level, one decision per game update. In order: reflexes
/// (an arrow that will hit it → shoot it down if a shot can meet it in time, else dodge just
/// before it lands: a dodging archer catches it), then the search brain (BotBrain) at 60 steps a
/// second; the older rules (kill shot, path steering) only when the game runs at another rate. Only the level's state is
/// read (no clock, no own random): the same level gives the same buttons.</summary>
public sealed class BotInput : PlayerInput
{
    readonly Subtexture icon;

    // Buttons held this update and the previous one (Pressed = held now, not before).
    bool jump, shoot, dodge, prevJump, prevShoot, prevDodge;
    int moveX, moveY;
    Vector2 aim;
    // A planned shot: aim held with SHOOT down this update, released on the next.
    Vector2? release;
    int debugClock;
    float scanClock;

    public BotInput() : this(null) { }

    /// <summary>A bot seat playing <paramref name="kindId"/> (BotRegistry id; null: the one picked in OPTIONS).</summary>
    public BotInput(string? kindId)
    {
        icon = BotIcon.Get() ?? TFGame.MenuAtlas["controls/xb360/player1"];
        KindId = kindId;
    }

    /// <summary>User 13/12: each bot seat can play its own bot (Oracle, a style, the neural bot, a mod's),
    /// set by the seat menus; null follows OPTIONS > Bot.</summary>
    public string? KindId { get; set; }

    /// <summary>The reaction time chosen for this seat, in milliseconds; null: the bot's own (its file).</summary>
    public int? ReactionChoice { get; set; }

    /// <summary>The reaction time this seat plays with, in milliseconds; played in whole frames (BotEyes.Frames).</summary>
    public int ReactionMs => Math.Clamp(ReactionChoice ?? Kind.ReactionMs, 0, BotEyes.MaxMs);
    /// <summary>This seat's BOT CPU (BotHost.SetCpu) as the option saves it (BotOptions.Cpus); null: the option.</summary>
    /// <summary>A bot that learns does so from the matches this seat plays (BotHost.SetLearns). If not, the seat plays the bot its file gives, not what it has become nor what it tries.</summary>
    public bool Learns { get; set; } = true;
    public int? CpuChoice { get; set; }
    public int CpuMs => Math.Max(0, CpuChoice ?? TF.Bots.TfBotsMod.Instance?.GetSettings<TF.Bots.BotSettings>()?.CpuMs ?? 0);
    /// <summary>Search nodes a second this seat's bot asks instead of its file's (BotHost.SetNodes: a variant, user 1/1: « Une variante d'un bot peut changer
    /// donc le reaction time et le CPU »); null: the file's. Never more than BOT CPU, the upper limit.</summary>
    public int? NodesChoice { get; set; }

    /// <summary>The kind this seat plays.</summary>
    public TF.Bots.BotKind Kind => (TF.Bots.BotRegistry.Find(KindId) ?? TF.Bots.BotRegistry.Selected) is var kind && !Learns && kind.AsGiven is { } given ? given : kind;

    /// <summary>The bot kind of seat <paramref name="index"/> on this device, or null for a human or an empty seat.</summary>
    public static TF.Bots.BotKind? KindOf(int index) => At(index)?.Kind;

    // A host mod's match where TFGame.PlayerInputs holds the host's own controllers: it says each bot's seat (BotHost.Sit).
    static readonly BotInput?[] sat = new BotInput?[4];
    int satAt = -1, satDelay;

    internal bool Sit(int seat, int delay)
    {
        if (seat >= sat.Length) return false;
        if (satAt >= 0 && ReferenceEquals(sat[satAt], this)) sat[satAt] = null;
        satAt = Math.Max(-1, seat); satDelay = Math.Max(0, delay);
        if (satAt < 0) return true;
        if (sat[satAt] is { } other) other.satAt = -1;
        sat[satAt] = this;
        return true;
    }

    /// <summary>The bot that plays this seat on this device, or null.</summary>
    internal static BotInput? At(int seat) => seat < 0 || seat >= sat.Length ? null
        : sat[seat] ?? (TFGame.PlayerInputs is { } inputs && seat < inputs.Length && inputs[seat] is BotInput { satAt: < 0 } bot ? bot : null);

    /// <summary>A host mod carries the match: the buttons reach the archers later, and nothing is learned or recorded from it.</summary>
    internal static bool Carried => BotHost.InMatch() || Array.Exists(sat, b => b != null);
    /// <summary>By how many frames, for the bot of a seat.</summary>
    internal static int CarriedDelay(int seat) => At(seat) is { satAt: >= 0 } bot ? bot.satDelay : BotHost.InputDelay();

    int Index => satAt >= 0 ? satAt : Array.IndexOf(TFGame.PlayerInputs, this);

    // Menus: join the rollcall once (TowerFall's join is CONFIRM on the not-joined portrait).
    bool JoinPulse()
    {
        if (TFGame.Instance?.Scene is not MainMenu menu || menu.State != MainMenu.MenuState.Rollcall) return false;
        int i = Index;
        if (i < 0 || TFGame.Players[i] || TakenByOther(i)) return false;
        if (BotHost.Held()) return false;
        return join.Now(20);
    }

    // A press at once (user, 28/12: bots lock right away), held for one whole frame, then again every `every` frames while it is still
    // wanted: the same answer to every read in the frame (CONFIRM may be read before the game does; counting reads made the game miss it, 08/12).
    struct Pulse
    {
        float last; int tick; bool asked;
        public bool Now(int every)
        {
            float frame = Engine.Instance?.Scene?.FrameCounter ?? 0f;
            // Not asked for a while, or another screen: a new wish, pressed at once.
            if (!asked || frame < last || frame > last + 4f) { asked = true; tick = 0; last = frame; }
            else if (frame != last) { last = frame; tick++; }
            return tick % every == 0;
        }
    }
    Pulse join, step;

    public override bool MenuConfirm => JoinPulse();

    // A taken archer → step right until a free one, then join (lock).
    bool RightPulse()
    {
        if (TFGame.Instance?.Scene is not MainMenu menu || menu.State != MainMenu.MenuState.Rollcall) return false;
        int i = Index;
        if (i < 0 || TFGame.Players[i] || !TakenByOther(i)) return false;
        return step.Now(10);
    }

    static bool TakenByOther(int i)
    {
        for (int k = 0; k < TFGame.Players.Length; k++)
            if (k != i && TFGame.Players[k] && TFGame.Characters[k] == TFGame.Characters[i]) return true;
        return false;
    }
    public override bool MenuConfirmCheck => false;
    public override bool MenuBack => TakesLife();
    static readonly System.Reflection.FieldInfo? mayTake = AccessTools.Field(typeof(QuestRoundLogic), "canStealLife");
    /// <summary>Dead without a life left in Quest: the button that takes one of the other archer's (BotLives).</summary>
    bool TakesLife() => TFGame.Instance?.Scene is Level { Paused: false, Ending: false, Session.RoundLogic: QuestRoundLogic quest }
        && Index is >= 0 and < 4 && mayTake?.GetValue(quest) is bool[] may && BotLives.Takes(may[Index], quest.ExtraLives);
    public override bool MenuBackCheck => false;
    public override bool MenuStart => false;
    public override bool MenuStartCheck => false;
    public override bool MenuAlt => false;
    public override bool MenuAltCheck => false;
    public override bool MenuAlt2 => false;
    public override bool MenuAlt2Check => false;
    public override bool MenuArrows => false;
    public override bool MenuArrowsCheck => false;
    public override bool MenuSkipReplay => false;
    public override bool MenuSaveReplay => false;
    public override bool MenuSaveReplayCheck => false;
    public override bool MenuUp => false;
    public override bool MenuDown => false;
    public override bool MenuLeft => false;
    public override bool MenuRight => RightPulse();
    public override bool MenuUpCheck => false;
    public override bool MenuDownCheck => false;
    public override bool MenuLeftCheck => false;
    public override bool MenuRightCheck => false;

    public override Subtexture Icon => icon;
    public override Subtexture ArrowsIcon => icon;
    public override Subtexture ConfirmIcon => icon;
    public override Subtexture BackIcon => icon;
    public override Subtexture AltIcon => icon;
    public override Subtexture Alt2Icon => icon;
    public override Subtexture StartIcon => icon;
    public override Subtexture SkipReplayIcon => icon;
    public override Subtexture SaveReplayIcon => icon;
    public override Subtexture JumpIcon => icon;
    public override Subtexture ShootIcon => icon;
    public override Subtexture AltShootIcon => icon;
    public override Subtexture DodgeIcon => icon;
    // The Quest / Dark World intro (IntroControls) draws every player's move icon, or the four
    // arrows when there is none: a null one crashed the level (09/12, "a bot in Quest co-op makes
    // the game freeze at start"). The pad's stick picture.
    static Subtexture? stick;
    static Subtexture Stick => stick ??= TFGame.MenuAtlas["controls/xb360/stick"];
    public override Subtexture MoveIcon => Stick;
    public override Subtexture UpIcon => Stick;
    public override Subtexture DownIcon => Stick;
    public override Subtexture LeftIcon => Stick;
    public override Subtexture RightIcon => Stick;
    public override bool Attached => true;
    /// <summary>Under its card in the archer selection. In Quest and Dark World every bot is PEBBLE (user, 28/12; DOPPLE until 0.3.9).</summary>
    public override string Name => MainMenu.RollcallMode is MainMenu.RollcallModes.Quest or MainMenu.RollcallModes.DarkWorld ? TF.Bots.BotRegistry.Coop.Name : "BOT";
    public override string ID => "TF.BOTS";

    // The game reads a controller more than once per update (a mod may read it too): the
    // bot decides once per update (the scene's frame counter) and gives the same state to each read.
    float stampFrame = float.NaN;
    object? stampScene;
    InputState cachedState;

    public override InputState GetState()
    {
        // A host mod carries this match (BotHost.Configure): it takes the bot's buttons and gives the ones to play.
        if (satAt < 0 && BotHost.InMatch())
        {
            // Frames it plays again have their buttons already: the bot does not think then.
            if (BotHost.Replaying()) return BotHost.Synced(this, cachedState);
            return BotHost.Feed(this, Decided());
        }
        return Decided();
    }

    /// <summary>This frame's decision, for a host mod that sends the bot's buttons to other devices
    /// itself (the bot is then one more local controller to it). Same frame stamp as GetState, so the
    /// search runs once.</summary>
    internal InputState BossDecide() => Decided();

    InputState Decided()
    {
        var scene = TFGame.Instance?.Scene;
        // The scene's FrameCounter moves at the start of Scene.Update, between an earlier read and
        // the player's: use a tick that moves only after each Level.Update instead.
        float frame = BotDeaths.UpdateTick;
        if (ReferenceEquals(scene, stampScene) && frame == stampFrame) return cachedState;
        bool newScene = !ReferenceEquals(scene, stampScene);
        stampScene = scene; stampFrame = frame; readTick = BotDeaths.UpdateTick;
        if (aheadOf != null && ReferenceEquals(aheadOf, scene)) { aheadOf = null; Complete(); cachedState = Late(Pressed(), newScene); return cachedState; }
        DropAhead();
        cachedState = Late(Decide(), newScene);
        return cachedState;
    }

    // The next decision, started as soon as an update is over (BotWork): from the level as the update left it. Kept until the game reads it (a pause, a freeze); left when the level changes.
    Level? aheadOf;
    int readTick = -1;
    bool starting, waiting;

    /// <summary>The level's update is over (BotDeaths): the search bots' next decision starts.</summary>
    internal void Ahead(Level level)
    {
        if (!BotWork.Early || !ReferenceEquals(TFGame.Instance?.Scene, level) || BotHost.Replaying()) return;
        // Only after an update that read the last decision: nothing is thought twice for one frame.
        if (readTick != BotDeaths.UpdateTick - 1) return;
        if (CoopBrain.Plays(level))
        {
            if (external is CoopBrain coop && externalMe is { Dead: false } me && ReferenceEquals(level.GetPlayer(Index), me))
                try { coop.Ahead(level, me); } catch (Exception e) { Say(e); }
            return;
        }
        if (!TF.Bots.BotRegistry.IsSearch(Kind))
        {
            if (external is IPreparesAhead own && ReferenceEquals(externalKind, Kind) && externalMe is { Dead: false } it && ReferenceEquals(level.GetPlayer(Index), it))
                try { own.Ahead(level, it, Index); } catch (Exception e) { Say(e); }
            return;
        }
        DropAhead();
        starting = true;
        try { DecideButtons(); } finally { starting = false; }
        aheadOf = level;
    }

    void DropAhead() { if (aheadOf == null) return; aheadOf = null; if (waiting) { waiting = false; try { brain.Drop(); } catch (Exception e) { Say(e); } } }

    /// <summary>The buttons of the plan started ahead.</summary>
    void Complete()
    {
        if (!waiting) return;
        waiting = false;
        try { Hold(brain.Lead >= 0 ? brain.Take() : brain.Finish()); }
        catch (Exception e) { Say(e); brain.Interrupt(); held = null; frameAccum = 0f; }
    }

    static void Say(Exception e) { if (!failed) Console.WriteLine("[TF.Bots] bot: " + e); failed = true; }

    void Hold(SimInput b)
    {
        held = b; heldJump = b.Jump; heldDodge = b.DodgeCheck;
        moveX = b.MoveX; moveY = b.MoveY; aim = b.Aim; jump = b.Jump; dodge = b.DodgeCheck; shoot = b.Shoot;
    }

    // Simulated ping (OPTIONS > BOT PING, user 09/12): the bot's buttons reach its archer that many
    // frames later. Bot.Arena trains with the same delay (Arena.Settings.Ping).
    InputState[] late = Array.Empty<InputState>();
    int lateAt;
    InputState Late(InputState now, bool newScene)
    {
        // Off by default: a bot plays at once. A host mod's match has its own delay.
        int frames = Carried ? 0 : BotHost.Delay();
        if (frames <= 0) { lateCount = 0; lastDue = now; return now; }
        if (late.Length != frames || newScene) { late = new InputState[frames]; lateAt = 0; lastDue = default; }
        var due = late[lateAt];
        late[lateAt] = now;
        lateAt = (lateAt + 1) % late.Length;
        lateCount = frames; lastDue = due;
        return due;
    }
    int lateCount;
    /// <summary>The buttons the archer got last update (the ping ring's last output).</summary>
    InputState lastDue;

    /// <summary>The buttons still in the ping ring, oldest (next to reach the archer) first, into the
    /// search (BotSearch.PlansFromNow; docs/bot.md, "Falls and stomps (12/12)"): it plans from the
    /// archer as it is now and plays them first, in step with the enemies' replies and the arrows.</summary>
    void PendingToSearch()
    {
        var s = brain.Search;
        s.ModPendingCount = Math.Min(lateCount, BotSearch.MaxPending);
        for (int k = 0; k < s.ModPendingCount; k++)
        {
            var b = late[(lateAt + k) % late.Length];
            s.ModPending[k] = new SimInput { MoveX = b.MoveX, MoveY = b.MoveY, Aim = b.AimAxis, Jump = b.JumpCheck, DodgeCheck = b.DodgeCheck, Shoot = b.ShootCheck };
        }
    }

    InputState Decide() { DecideButtons(); return Pressed(); }

    void DecideButtons()
    {
        prevJump = jump; prevShoot = shoot; prevDodge = dodge;
        jump = shoot = dodge = false; moveX = moveY = 0; aim = Vector2.Zero;
        brainUsed = false; pressAgain = dodgeAgain = false; itself = null;
        // A bot added by another mod (BotRegistry): its brain decides in a match.
        // Quest and Dark World: one bot, whatever the seat was given (user, 22/12: it "cannot be chosen").
        var kind = TFGame.Instance?.Scene is Level l && CoopBrain.Plays(l) ? TF.Bots.BotRegistry.Coop : Kind;
        // Seated for co-op, then the match is a Versus one: that brain knows no archer.
        if (ReferenceEquals(kind, TF.Bots.BotRegistry.Coop) && TFGame.Instance?.Scene is Level v && !CoopBrain.Plays(v)) kind = TF.Bots.BotRegistry.Selected;
        if (TFGame.Instance?.Scene is Level && ReactionMs != saidReaction) { saidReaction = ReactionMs; Console.WriteLine($"[TF.Bots] bot P{Index + 1} {kind.Name} plays with a reaction time of {ReactionMs} ms, {BotEyes.Draw(ReactionMs)} frames for dashes and shots, half for the rest"); }
        if (TFGame.Instance?.Scene is Level haunted && haunted[GameTags.PlayerGhost].Count > 0 && Haunts(haunted)) return;
        // A search style or a registered search bot: the same search with its weights, value network and models.
        if (!brain.SearchBusy) { (kind.Search ?? BotSearchSetup.Mod).Apply(brain.Search); brain.Search.Strategy.Contest = BotStrategy.ContestFor(kind.Id); brain.Search.Homing = brain.Search.PrismKills = !BotStrategy.OldArrows(kind.Id); }
        // BOT CPU: search nodes a second, counted (BotBrain.NodesPerSecond), never a time nor a rhythm imposed (1/1); the bot plans as it
        // always does. Only the botbudget trial still spaces plans from their own times (BotBrain.Spare).
        brain.BudgetMs = 0;
        brain.NodesPerSecond = TF.Bots.BotOptions.NodesFor(CpuMs, NodesChoice ?? kind.NodesPerSecond);
        if (!BotWork.Budget) brain.ReplanEvery = BotBrain.ReplanFor(kind.Id);
        // Without another core a plan can only be made while the game waits: as before.
        int lead = BotWork.Leads ? BotWork.LeadFor(kind.Id) : -1;
        if (brain.Lead != lead) { brain.Drop(); brain.Lead = lead; }
        if (!TF.Bots.BotRegistry.IsSearch(kind))
        {
            try { if (External(kind)) return; }
            catch (Exception e) { if (!failedExternal) Console.WriteLine($"[TF.Bots] bot {kind.Id}: " + e); failedExternal = true; }
        }
        try { Think(); }
        catch (Exception e) { if (!failed) Console.WriteLine("[TF.Bots] bot: " + e); failed = true; }
        if (!brainUsed) { brain.Interrupt(); held = null; frameAccum = 0f; }
    }

    /// <summary>This seat's archer is dead and back as a ghost: it flies at the enemies (BotGhost).</summary>
    bool Haunts(Level level)
    {
        PlayerGhost? me = null;
        foreach (var e in level[GameTags.PlayerGhost]) if (e is PlayerGhost g && g.PlayerIndex == Index) me = g;
        if (me == null || level.GetPlayer(Index) is { Dead: false }) return false;
        Player? prey = null; float near = float.MaxValue;
        foreach (var e in level[GameTags.Player])
            if (e is Player p && !p.Dead && (me.Allegiance == Allegiance.Neutral || p.Allegiance != me.Allegiance) && ArrowPath.Distance(me.Position, p.Position) is var d && d < near) { near = d; prey = p; }
        brain.Interrupt(); held = null; frameAccum = 0f;
        if (prey == null) return true;
        aim = BotGhost.Toward(BotWorld.For(level), me.Position, prey.Position, out bool dash);
        moveX = Math.Sign(aim.X); moveY = Math.Sign(aim.Y); dodge = dash && !prevDodge;
        return true;
    }

    InputState Pressed()
    {
        // One line a press, whatever decided it (search, reflex or network): the tests count them.
        if (TFGame.Instance?.Scene is Level { Session.MatchSettings.Variants: { } rules } ruled && ruled.GetPlayer(Index) is { Dead: false } archer)
        {
            // A cursed dodge that catches nothing kills, and so does a cursed bow with no arrow.
            if (dodge && BotSearch.NoDodge(rules, Index)) dodge = false;
            // A bot that never jumps: whatever decided, JUMP goes through only where it drops through a jump-through.
            if (jump && NeverJumps && !(archer.State == Player.PlayerStates.Ducking && archer.CollideCheck(GameTags.JumpThru, archer.Position + Vector2.UnitY) && !archer.CollideCheck(GameTags.Solid, archer.Position + Vector2.UnitY * 3f))) jump = false;
            if (shoot && !archer.Aiming && !archer.Arrows.HasArrows && rules.CursedBows[Index]) shoot = false;
        }
        if (shoot && !prevShoot) Console.WriteLine($"[TF.Bots] bot P{Index + 1} presses SHOOT");
        var buttons = new InputState
        {
            MoveX = moveX, MoveY = moveY, AimAxis = aim,
            JumpCheck = jump, JumpPressed = jump && (!prevJump || pressAgain),
            ShootCheck = shoot, ShootPressed = shoot && !prevShoot,
            DodgeCheck = dodge, DodgePressed = dodge && (!prevDodge || pressAgain || dodgeAgain),
        };
        if (itself is { Presses: var own })
        {
            buttons.JumpPressed = jump && own.Jump; buttons.DodgePressed = dodge && own.Dodge; buttons.ShootPressed = shoot && own.Shoot;
            buttons.ArrowsPressed = own.SwapArrows; buttons.AltShootCheck = buttons.AltShootPressed = own.Detonate;
            return buttons;
        }
        // Buttons that reach the archer later (a host's match, the bot ping) would go off at the wrong time: without it there.
        if (!Carried && BotHost.Delay() <= 0 && TFGame.Instance?.Scene is Level l && l.GetPlayer(Index) is { Dead: false, AmountOfTriggerArrowsActive: > 0 }) detonator.Press(ref buttons, Index, DetonatorSight());
        return buttons;
    }

    /// <summary>BotParams.NoJump, for the search bot in this seat.</summary>
    bool NeverJumps => BotRegistry.IsSearch(Kind) && brain.P.NoJump >= 1f;

    readonly BotDetonator detonator = new();
    /// <summary>What this bot knows of the others for its detonator: null, all of it.</summary>
    BotSight? DetonatorSight()
    {
        if (ReactionMs <= 0 || TFGame.Instance?.Scene is not Level level || level.GetPlayer(Index) is not { Dead: false } me) return null;
        (ownSight ??= new BotSight()).Look(level, me, ReactionMs, Guess);
        return ownSight;
    }

    /// <summary>Told only that it sees late, the bot in this seat anticipates by that many frames.</summary>
    int Guess => BotRegistry.IsSearch(Kind) ? (int)MathF.Round(brain.P.Anticipate) : BotEyes.Guess;

    /// <summary>JUMP and DODGE held are pressed again this update (NovaBot).</summary>
    bool pressAgain;
    /// <summary>The brain that decided this update, when it says its own presses (JIMMY, KEPLER).</summary>
    IPressesItself? itself;
    /// <summary>DODGE held is pressed again this update (EchoHands).</summary>
    bool dodgeAgain;
    static bool failed, failedExternal;
    int saidReaction = -1;
    TF.Bots.BotKind? externalKind;
    TF.Bots.IBotBrain? external;
    Player? externalMe;
    int externalLog;

    /// <summary>A registered bot's brain plays this update; false outside a match (menus stay ours).</summary>
    bool External(TF.Bots.BotKind kind)
    {
        if (TFGame.Instance?.Scene is not Level level) return false;
        var me = level.GetPlayer(Index);
        if (me == null || me.Dead) { externalMe = null; return true; }
        if (!ReferenceEquals(kind, externalKind) || external == null) { externalKind = kind; external = kind.Create(); externalMe = null; }
        if (external is NeuralBot own) own.ReactionMs = ReactionMs;
        if (external is EchoBot echo) echo.ReactionMs = ReactionMs;
        if (!ReferenceEquals(me, externalMe)) { externalMe = me; external.Reset(); }
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        var b = external.Decide(new TF.Bots.BotView(level, me, Index, Engine.TimeMult > 0f ? Engine.TimeMult : 1f, ReactionMs > 0));
        double took = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        var prepared = (external as IPreparesAhead)?.Prepared;
        if (prepared != null) took = Math.Max(took, prepared.FreshMs);   // the device's time for a decision, wherever it was made
        else { ownFrames++; ownLate += Math.Min((int)(took * 60 / 1000), 60); ownWorst = Math.Max(ownWorst, took); }
        if (kind.Id != CoopBrain.Id) BotCosts.Played(kind, external, took);
        moveX = Math.Sign(b.MoveX); moveY = Math.Sign(b.MoveY); aim = b.Aim;
        jump = b.Jump; shoot = b.Shoot; dodge = b.Dodge;
        itself = external as IPressesItself; pressAgain = external is NovaBot { NewFrame: true }; dodgeAgain = external is EchoBot { DodgeAgain: true };
        if (externalLog++ % 120 == 0) Console.WriteLine($"[TF.Bots] bot {kind.Id} P{Index + 1}: at {me.X:0},{me.Y:0} move {moveX},{moveY} jump {jump} shoot {shoot} dodge {dodge}{(prepared == null ? FormattableString.Invariant($", worst {ownWorst:0.00} ms, {ownLate} frames late of {ownFrames}") : $", {prepared.Late} frames late of {prepared.Frames}")}");
        return true;
    }
    long ownFrames, ownLate; double ownWorst;
    /// <summary>Of the frames played since this bot took its seat, those that came while it was still computing: 0 to 1 (docs/commands.md).</summary>
    internal float LateShare { get
    {
        var p = (external as IPreparesAhead)?.Prepared;
        long all = brain.FramesPlayed + ownFrames + (p?.Frames ?? 0);
        return all == 0 ? 0f : Math.Min(1f, (brain.FramesHeld + ownLate + (p?.Late ?? 0)) / (float)all);
    } }

    static readonly Vector2[] Directions =
    {
        new(1, 0), new(-1, 0), new(0, -1), new(0, 1),
        Vector2.Normalize(new Vector2(1, -1)), Vector2.Normalize(new Vector2(-1, -1)),
        Vector2.Normalize(new Vector2(1, 1)), Vector2.Normalize(new Vector2(-1, 1)),
    };

    void Think()
    {
        if (TFGame.Instance?.Scene is not Level level) { release = null; return; }
        var me = level.GetPlayer(Index);
        if (me == null || me.Dead) { release = null; return; }
        if (me.State == Player.PlayerStates.Dodging && lastState != Player.PlayerStates.Dodging) Log("dodging");
        lastState = me.State;
        float tm = Engine.TimeMult > 0f ? Engine.TimeMult : 1f;
        // A reaction time: everything about the others is read from what this bot knows of them (BotSight).
        sight = ReactionMs > 0 ? ownSight ??= new BotSight() : null;
        sight?.Look(level, me, ReactionMs, Guess); brain.Search.Sight = sight;

        // Finish a planned shot: SHOOT released with the aim held (the game shoots on release).
        if (release is Vector2 r) { aim = r; release = null; return; }

        // 1. Danger: the first dangerous arrow that will reach our hitbox.
        int horizon = (int)(40f / tm);
        List<Vector2>? threatPath = null; int threatAt = int.MaxValue;
        foreach (var path in Threats(level, me, horizon, tm))
        {
            for (int k = 0; k < path.Count && k < threatAt; k++)
                if (Hits(me.Position, path[k])) { threatAt = k; threatPath = path; break; }
        }
        if (threatPath != null)
        {
            if (threatPath != lastThreatPath && threatPath.Count > 0 && (lastThreatAt < 0 || threatAt > lastThreatAt + 4))
                Log($"threat in {threatAt * tm:0} frames at {me.X:0},{me.Y:0}, arrows {me.Arrows.Count} aiming {me.Aiming} state {me.State}");
            lastThreatPath = threatPath; lastThreatAt = threatAt;
            // Shoot it down: a shot released next update whose path meets the arrow head-on in time.
            if (parryCooldown > 0f) parryCooldown -= tm;
            if (me.Arrows.HasArrows && !me.Aiming && parryCooldown <= 0f && brain.P.NoShoot < 1f)
            {
                foreach (var d in Directions)
                {
                    var shot = ArrowPath.PredictShot(level, Index, me.Position + new Vector2(0f, -1f), (float)Math.Atan2(d.Y, d.X), threatAt, tm);
                    for (int k = 0; k + 1 < threatAt && k < shot.Count; k++)
                    {
                        if (Math.Abs(Wrap(shot[k].X - threatPath[k + 1].X, 320f)) < 4f && Math.Abs(Wrap(shot[k].Y - threatPath[k + 1].Y, 240f)) < 4f)
                        {
                            shoot = true; aim = d; release = d; parryCooldown = threatAt * tm + 2f;
                            Log($"parry at {threatAt * tm:0} frames");
                            return;
                        }
                    }
                }
            }
            // Else dodge just before impact: a dodging archer catches the arrow. At 60 steps a second
            // the search brain models the arrow, the catch and the escapes, so it decides; at other
            // rates only a press that can start a dodge (no cooldown, DODGE free to press again):
            // holding DODGE during the cooldown would never make a new press and freeze the bot.
            bool brainRate = BrainRate(tm);
            if (!brainRate && threatAt * tm <= 10f && me.State != Player.PlayerStates.Dodging && !prevDodge && !BotSearch.dodgeCooldownRef(me))
            {
                dodge = true;
                if (me.State != lastState || !prevDodge) Log($"dodge at {threatAt * tm:0} frames");
                return;
            }
        }

        if (debugClock++ % 2400 == 0)
            Log($"at {me.X:0},{me.Y:0} arrows {me.Arrows.Count} aiming {me.Aiming} ground {me.OnGround} state {me.State} timeMult {tm:0.000}");

        // The search brain (BotBrain) drives the bot at 60 steps a second (its forward model
        // counts in whole frames); hanging on a ledge stays with Steer (not in the model).
        if (BrainRate(tm) && me.State != Player.PlayerStates.LedgeGrab)
        {
            thinkLevel = level; thinkMe = me; brainUsed = true;
            goToStep ??= () => PathMacro(thinkLevel!, thinkMe!, Goal(thinkLevel!, thinkMe!));
            // The brain counts in whole 60 Hz frames. The game steps at 60/s
            // (TimeMult 1); 240/s (TimeMult 0.25) is handled too: it plans once per whole frame and its buttons are held over the frame's steps
            // (a press is a press on the first step only, as for a player holding a button).
            // TowerFall's variable step (Engine: IsFixedTimeStep false) gives TimeMult 0.98-1.008 in
            // the browser and on desktop, never exactly 1: up to 5 % short of a whole frame still plans.
            if (me.State == Player.PlayerStates.Frozen && BotWork.Early && BotWork.Threads)
            {
                if (starting && !BotWork.Cold) brain.Warm(level, me, Index, Kind.Search ?? BotSearchSetup.Mod, () => Rehearse(level, me));
                Hold(default); frameAccum = 1f;   // a plan on the first free frame
                return;
            }
            if (BotFrames.Over(ref frameAccum, tm) || held == null)
            {
                // The buttons' delay in 60 Hz frames (as Late and NeuralBot): the search leads its teammates by it.
                int delay = (int)Math.Round((Carried ? CarriedDelay(Index) : BotHost.Delay()) * tm);
                if (brain.Lead >= 0)
                {
                    // A host mod plays them at the next update: one frame more under way.
                    if (Carried) delay = (int)Math.Round((CarriedDelay(Index) + 1) * tm);
                    brain.StartAhead(level, me, Index, delay, goToStep);
                    if (starting) waiting = true; else Hold(brain.Take());
                    return;
                }
                brain.Search.InputDelay = delay;
                // With the bot ping the archer's last buttons are the ring's output, not the brain's last ones.
                PendingToSearch();
                bool pj = lateCount > 0 ? lastDue.JumpCheck : heldJump, pd = lateCount > 0 ? lastDue.DodgeCheck : heldDodge;
                if (starting) { brain.Start(level, me, Index, pj, pd, goToStep, BotWork.Threads); waiting = true; return; }
                Hold(brain.Next(level, me, Index, pj, pd, goToStep));
                return;
            }
            Hold(held.Value);
            return;
        }
        held = null; frameAccum = 0f;

        // 2. Kill shot: once per frame, a direction whose arrow reaches an enemy where it is now.
        // One kill shot at a time: wait 30 frames after a shot (its arrow is on the way) instead of
        // emptying the quiver on the same line.
        scanClock += tm;
        if (shotCooldown > 0f) shotCooldown -= tm;
        if (scanClock >= 1f && shotCooldown <= 0f && me.Arrows.HasArrows && !me.Aiming && brain.P.NoShoot < 1f)
        {
            scanClock = 0f;
            foreach (var enemy in Enemies(level, me))
            {
                foreach (var d in Directions)
                {
                    var shot = ArrowPath.PredictShot(level, Index, me.Position + new Vector2(0f, -1f), (float)Math.Atan2(d.Y, d.X), (int)(70f / tm), tm);
                    // Lead the target: where the enemy will be when the arrow gets there (its
                    // speed held; gravity left out over these few frames).
                    for (int k = 0; k < shot.Count; k++)
                    {
                        var p = shot[k];
                        var at = enemy.pos + enemy.speed * tm * (k + 1);
                        if (Hits(at, p))
                        {
                            shoot = true; aim = d; release = d;
                            shotCooldown = 30f;
                            Log($"shot at P{enemy.index + 1} dir {d.X:0.0},{d.Y:0.0} from {me.X:0},{me.Y:0} arrows {me.Arrows.Count} state {me.State} ground {me.OnGround}");
                            return;
                        }
                    }
                }
            }
        }

        Steer(level, me, Goal(level, me), tm);
    }

    BotSight? sight, ownSight;

    /// <summary>The paths of the dangerous arrows that can hit this archer, as far as the bot knows them.</summary>
    IEnumerable<List<Vector2>> Threats(Level level, Player me, int horizon, float tm)
    {
        if (sight != null)
        {
            foreach (var a in sight.Arrows) if (a.Dangerous && a.E.Flying && a.CannotHit != me.PlayerIndex) yield return BotSight.Path(level, a, horizon, tm);
            yield break;
        }
        foreach (var entity in level[GameTags.Arrow])
            if (entity is Arrow arrow && arrow.Dangerous && arrow.CannotHit != me) yield return ArrowPath.Predict(level, arrow, horizon, tm);
    }

    IEnumerable<(Vector2 pos, Vector2 speed, int index)> Enemies(Level level, Player me)
    {
        static bool Foe(Player p, Player me) => p.Allegiance == Allegiance.Neutral || p.Allegiance != me.Allegiance;
        if (sight != null)
        {
            foreach (var o in sight.Others) if (Foe(o.Who, me)) yield return (o.A.Pos, o.A.Speed, o.Index);
            yield break;
        }
        foreach (var entity in level[GameTags.Player])
            if (entity is Player p && p != me && !p.Dead && Foe(p, me)) yield return (p.Position, p.Speed, p.PlayerIndex);
    }

    /// <summary>Goal's rules on what a bot with a reaction time knows.</summary>
    Vector2 SeenGoal(Level level, Player me, BotSight s)
    {
        static Vector2? Near(Vector2 from, IEnumerable<Vector2> all)
        {
            Vector2? best = null; float d = float.MaxValue;
            foreach (var p in all) if (ArrowPath.Distance(from, p) is float x && x < d) { d = x; best = p; }
            return best;
        }
        if (!me.Arrows.HasArrows && Near(me.Position, s.Arrows.FindAll(a => a.Pickup).ConvertAll(a => a.E.Pos)) is Vector2 pick) return pick;
        var foes = new List<Vector2>(); foreach (var e in Enemies(level, me)) foes.Add(e.pos);
        var foe = Near(me.Position, foes); var things = new List<Vector2>(s.Chests); things.AddRange(s.Pickups);
        var nearest = Near(me.Position, things);
        // The chests as it sees them, late too: the same choice as in Goal.
        if (BotStrategy.ContestFor(Kind.Id) && foe is Vector2 rival && s.Chests.Count > 1 && nearest is Vector2 n && s.Chests.Contains(n))
        {
            var at = s.Chests.ToArray(); var all = new bool[at.Length]; Array.Fill(all, true);
            int which = BotStrategy.Contested(BotPaths.For(level).Info, me.Position, rival, at, all, at.Length);
            if (which >= 0) nearest = at[which];
        }
        if (nearest is Vector2 loot && (foe == null || ArrowPath.Distance(me.Position, foe.Value) > 100f)) return loot;
        return foe ?? new Vector2(160f, me.Y);
    }

    // A plan every frame (user, 11/12: "the bots decide at every frame"); the 30-frame forecast
    // is revised each frame and the running move kept unless another is clearly better
    // (duel vs every 4 frames, miasma on, 200 games a seed: 51.0 / 53.0 %).
    readonly BotBrain brain = WithWalls(new BotBrain { ReplanEvery = 1, KeepRunning = true });

    /// <summary>The running macro and clock of the search bot driving player <paramref name="index"/>
    /// on this device (BotSearch.AllyPlan), null for anyone else (a human, a remote seat, a registered bot).</summary>
    internal static (BotMacro, int)? RunningOf(int index)
    {
        if (At(index) is not { brainUsed: true } b) return null;
        if (b.brain.Lead < 0) b.Complete();   // a teammate's plan is read whole, as when both think in turn
        return (b.brain.Current, b.brain.Clock - b.brain.Promised);
    }

    /// <summary>The mod's search (BotSearchSetup.Mod, set again each update by the seat's kind): walls
    /// and the wall macros (wall slide, wall jump, ledge grab; docs/bot.md, "Walls and ledges (11/12)"):
    /// duel --walls-a vs the former default, 200 games a seed, 53.2 % (seed 7) and 57.3 % (seed 11);
    /// most 4649 nodes a plan. Bomb blasts (docs/bot.md, "Bomb blasts in the search"): duel --blasts-a
    /// --blast-kills --bombs 3, 200 games a seed: 67.7 % (seed 7), 72.5 % (seed 11); without bombs it
    /// plays as before (BOMBS-STATUS.md). Special arrows (docs/bot.md, "Special arrows in the search"),
    /// duel --specials-a KIND --start-kind KIND --start-count 3 (with blasts on both seats), 200 games a
    /// seed: drill 68.8 % (seed 7), 67.7 % (seed 11); bramble 64.0 %, 62.3 %; laser (v5) 55.7 %, 55.7 %.
    /// Without special arrows it plays as before (SPECIALS-STATUS.md). Bolt (each run's archer sought
    /// frame by frame, the bot's own bolt flying straight), against drill + bramble + laser: 57.3 %,
    /// 62.0 % (BOLT-STATUS.md); feather (the same seeking), 64.0 %, 61.3 %; prism (v9: an encasing shot
    /// is not wasted), 55.7 % (223 of 400, seed 7), 55.5 % (222 of 400, seed 11).</summary>
    static BotBrain WithWalls(BotBrain b)
    {
        // Plans from the archer now with the bot ping's pending buttons played first (docs/bot.md,
        // "Falls and stomps (12/12)"): before, it planned from now as if its buttons acted at once.
        b.Search.PlansFromNow = true;
        BotSearchSetup.Mod.Apply(b.Search);
        return b;
    }
    SimInput? held; float frameAccum; bool heldJump, heldDodge;

    /// <summary>The brain drives at any step of the game (BotFrames). Before 25/12 only at 60 steps a second and whole multiples: at 75, 100,
    /// 144 or 165 Hz the older steering played.</summary>
    internal static bool BrainRate(float tm) => BotFrames.Playable(tm);
    internal const float FrameSlack = BotFrames.Slack;
    // The path step is computed only when the brain plans (one delegate, made once).
    Func<BotMacro?>? goToStep;
    bool brainUsed;
    Level? thinkLevel;
    Player? thinkMe;

    // The last BFS answer, reused while the bot and its goal stay in the same cells (the BFS is
    // the costliest part of a plan and the answer only depends on those two cells and the level).
    Level? stepLevel;
    Point stepFrom, stepGoal;
    BotPaths.Step? stepCached;
    BotPlatform? shareOf; Action? share;

    /// <summary>The path-finder's next step toward <paramref name="goal"/> as a macro-action
    /// (the search gives it a bonus), null on no step or in the air.</summary>
    BotMacro? PathMacro(Level level, Player me, Vector2 goal)
    {
        if (!me.OnGround) return null;
        // The exact platform planner once its graph of the level is made: a share of it with each plan, on the bot's
        // thread (a count of simulated frames, never a clock: the same level gives the same graph).
        if (BotPlatform.Enabled)
        {
            var platform = BotPlatform.For(level);
            if (!platform.Ready((int)level.FrameCounter)) { platform.Owe(); if (platform != shareOf) { shareOf = platform; share = platform.Make; } brain.Before = share; }
            else if (platform.NavMacro(BotSearch.Snapshot(me), goal, 0) is BotMacro planned) return planned;
        }
        Point from = BotPaths.CellOf(me.Position), to = BotPaths.CellOf(goal);
        if (!ReferenceEquals(level, stepLevel) || from != stepFrom || to != stepGoal)
        {
            stepLevel = level; stepFrom = from; stepGoal = to;
            stepCached = BotPaths.For(level).FirstStep(from, to);
        }
        return stepCached is BotPaths.Step s ? BotPaths.ToMacro(s, me.Position) : null;
    }

    /// <summary>The goal and the path to it gone through once, for the warm-up (BotBrain.Warm): the planner of platforms is a
    /// throwaway one (the level's own grows with each plan, so it would be further on than without the warm-up).</summary>
    void Rehearse(Level level, Player me)
    {
        var loot = lastLoot; var goal = Goal(level, me); lastLoot = loot;
        var paths = BotPaths.For(level);
        paths.FirstStep(BotPaths.CellOf(me.Position), BotPaths.CellOf(goal));
        if (BotPlatform.Enabled) new BotPlatform(BotWorld.TilesOf(level), paths).NavMacro(BotSearch.Snapshot(me), goal, 2000);
    }

    /// <summary>Where the bot wants to go: an arrow when out of them, a chest or pickup near
    /// and nearer than the enemy, else the nearest enemy (to get a line on it), else the middle.</summary>
    Vector2 Goal(Level level, Player me)
    {
        if (sight != null) return SeenGoal(level, me, sight);
        Vector2 goal = new(160f, me.Y);
        if (!me.Arrows.HasArrows && Nearest(level, me.Position, e => e is Arrow a && BotLootGame.Lies(a)) is Entity pick)
            goal = pick.Position;
        else
        {
            var foe = Nearest(level, me.Position, e => e is Player p && p != me && !p.Dead && (p.Allegiance == Allegiance.Neutral || p.Allegiance != me.Allegiance));
            float foeD = foe == null ? float.MaxValue : ArrowPath.Distance(me.Position, foe.Position);
            // A closed chest or a pickup (shield, wings, arrows…) near us and nearer than the enemy.
            var loot = NearestTagged(level, me.Position, e => BotLootGame.Closed(e) || BotLootGame.Takes(e, me), GameTags.TreasureChest, GameTags.PlayerCollectible);
            if (BotStrategy.ContestFor(Kind.Id) && foe != null && loot is TreasureChest && ContestedChest(level, me, foe) is { } raced && raced != loot)
            {
                if (raced != lastLoot) Log($"races for the chest at {raced.X:0},{raced.Y:0}, not the nearest at {loot.X:0},{loot.Y:0}");
                loot = raced;
            }
            // User 13/12 ("does not go for chests"): 200 px, was 120, and a chest always beats a farther
            // enemy (the arrows, wings or shield it holds are what the round turns on).
            // User 13/12: a chest (or a pickup) is a secondary objective and its distance does not matter:
            // the bot walks to it whatever the gap, and only drops it when an enemy is in its face.
            if (loot != null && ArrowPath.Distance(me.Position, loot.Position) is float lootD && foeD > 100f)
            {
                if (loot != lastLoot) Log($"loot {loot.GetType().Name} at {loot.X:0},{loot.Y:0}");
                lastLoot = loot;
                goal = loot.Position;
            }
            else if (foe != null) goal = foe.Position;
        }
        return goal;
    }

    // Jump held for a full jump (JumpCheck makes it higher), counted in frames.
    float jumpHold, shotCooldown, parryCooldown, hyperCooldown;
    int hyperPhase, hyperDir;

    void Steer(Level level, Player me, Vector2 goal, float tm)
    {
        // Hanging on a ledge: climb up (a jump), or let go (down) when the goal is below.
        if (me.State == Player.PlayerStates.LedgeGrab)
        {
            if (NeverJumps || Wrap(goal.Y - me.Y, 240f) > 16f) moveY = 1;
            else { jump = true; jumpHold = 8f; }
            return;
        }
        // A held jump goes on until it has risen enough (JumpCheck makes it higher).
        if (jumpHold > 0f) { jump = true; jumpHold -= tm; moveX = stepDir; return; }

        // Hyperdash, only when safe: on the ground, the goal far on the same level, a clear floor
        // and no wall over the next 60 px. A dodge slide down-diagonal, then a jump while it slides
        // (the jump keeps the slide's speed).
        if (hyperCooldown > 0f) hyperCooldown -= tm;
        if (hyperPhase == 1)
        {
            if (me.State == Player.PlayerStates.Dodging) { jump = true; moveX = hyperDir; hyperPhase = 2; Log("hyperdash"); return; }
            hyperPhase = 0;
        }
        else if (hyperPhase == 2) { hyperPhase = 0; }
        float hx = Wrap(goal.X - me.X, 320f);
        if (hyperPhase == 0 && hyperCooldown <= 0f && me.OnGround && me.State == Player.PlayerStates.Normal && !me.Aiming
            && !NeverJumps && Math.Abs(hx) > 70f && Math.Abs(Wrap(goal.Y - me.Y, 240f)) < 8f && ClearRun(level, me, Math.Sign(hx)))
        {
            hyperDir = Math.Sign(hx);
            dodge = true; aim = Vector2.Normalize(new Vector2(hyperDir, 1f)); moveX = hyperDir; moveY = 1;
            hyperPhase = 1; hyperCooldown = 90f;
            return;
        }

        var paths = BotPaths.For(level);
        var from = BotPaths.CellOf(me.Position);
        var step = me.OnGround ? paths.FirstStep(from, BotPaths.CellOf(goal)) : planned;
        planned = step;
        if (step is not BotPaths.Step s)
        {
            float gx = Wrap(goal.X - me.X, 320f);
            if (Math.Abs(gx) > 6f) moveX = Math.Sign(gx);
            return;
        }
        var target = BotPaths.Centre(s.To);
        float dx = Wrap(target.X - me.X, 320f);
        stepDir = Math.Abs(dx) > 2f ? Math.Sign(dx) : 0;
        moveX = stepDir;
        if (!me.OnGround) return;
        switch (s.How)
        {
            case BotPaths.Move.Jump:
                jump = true;
                jumpHold = 6f + 4f * Math.Max(0f, (me.Y - target.Y) / 10f);
                break;
            case BotPaths.Move.Drop:
                moveY = 1; jump = true; moveX = 0;
                break;
        }
    }

    BotPaths.Step? planned;
    Player.PlayerStates lastState;
    List<Vector2>? lastThreatPath;
    Entity? lastLoot;
    int lastThreatAt = -1;
    int stepDir;

    /// <summary>Floor under and no wall in front over the next 60 px (a hyperdash stays on it).</summary>
    static bool ClearRun(Level level, Player me, int dir)
    {
        for (int k = 8; k <= 60; k += 4)
        {
            float x = me.X + dir * k; if (x < 0f) x += 320f; else if (x >= 320f) x -= 320f;
            var body = new Rectangle((int)x - 4, (int)me.Y - 6, 8, 14);
            if (level.CollideCheck(body, GameTags.Solid)) return false;
            var under = new Rectangle((int)x - 4, (int)me.Y + 8, 8, 2);
            if (!level.CollideCheck(under, GameTags.Solid) && !level.CollideCheck(under, GameTags.JumpThru)) return false;
        }
        return true;
    }

    static BotPaths? timed;

    /// <summary>The chest worth racing for (BotChests), null when the map knows no way to one.</summary>
    static Entity? ContestedChest(Level level, Player me, Entity foe)
    {
        var chests = new List<Entity>(); foreach (var e in level[GameTags.TreasureChest]) if (BotLootGame.Closed(e)) chests.Add(e);
        if (chests.Count < 2) return null;
        var at = chests.ConvertAll(e => e.Position).ToArray(); var all = new bool[at.Length]; Array.Fill(all, true);
        var paths = BotPaths.For(level); long began = System.Diagnostics.Stopwatch.GetTimestamp();
        var map = paths.Info;   // made on first use: the cost to know before this trial is kept
        if (!ReferenceEquals(timed, paths))
        {
            timed = paths;
            Console.WriteLine($"[TF.Bots] bot map: {map.Cells.Length} cells, travel times ready in {System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds:0.0} ms");
        }
        int pick = BotStrategy.Contested(map, me.Position, foe.Position, at, all, at.Length);
        return pick < 0 ? null : chests[pick];
    }

    static Entity? NearestTagged(Level level, Vector2 from, Func<Entity, bool> ok, params GameTags[] tags)
    {
        Entity? best = null; float bestD = float.MaxValue;
        foreach (var tag in tags)
            foreach (var e in level[tag])
            {
                if (!ok(e)) continue;
                float d = ArrowPath.Distance(from, e.Position);
                if (d < bestD) { bestD = d; best = e; }
            }
        return best;
    }

    static readonly GameTags[] NearestTags = { GameTags.Arrow, GameTags.Player };

    static Entity? Nearest(Level level, Vector2 from, Func<Entity, bool> ok)
    {
        Entity? best = null; float bestD = float.MaxValue;
        foreach (var tag in NearestTags)
            foreach (var e in level[tag])
            {
                if (!ok(e)) continue;
                float d = ArrowPath.Distance(from, e.Position);
                if (d < bestD) { bestD = d; best = e; }
            }
        return best;
    }

    // The archer's hitbox (8x14 from -4,-6) against the arrow's (2x2 centred), screen wrap included.
    static bool Hits(Vector2 player, Vector2 arrow)
    {
        float dx = Wrap(arrow.X - player.X, 320f), dy = Wrap(arrow.Y - (player.Y + 1f), 240f);
        return Math.Abs(dx) <= 5f && Math.Abs(dy) <= 8f;
    }

    static float Wrap(float d, float size)
    {
        if (d > size / 2f) d -= size; else if (d < -size / 2f) d += size;
        return d;
    }

    int logged;
    void Log(string what)
    {
        if (logged++ < 300) Console.WriteLine("[TF.Bots] bot P" + (Index + 1) + ": " + what);
    }
}

/// <summary>TFBOTS_BOT=1 (tests): player 2 is the bot, after TowerFall assigns its
/// controllers (and the touch pad, AssignTouchInput, which runs first or after: both keep it).</summary>
[HarmonyPatch(typeof(PlayerInput), nameof(PlayerInput.AssignInputs))]
[HarmonyPriority(Priority.Last)]
internal static class AssignBotInput
{
    internal static readonly bool On = Environment.GetEnvironmentVariable("TFBOTS_BOT") == "1";

    static void Postfix()
    {
        // Runs on TowerFall's loading thread at start-up: an exception there leaves the menu on
        // "Loading" for ever, so it is caught and logged.
        try { Assign(); }
        catch (Exception e) { Console.WriteLine("[TF.Bots] bot: " + e.ToString().Replace("\n", " | ")); }
    }

    static void Assign()
    {
        if (TFGame.PlayerInputs == null || TFGame.PlayerInputs.Length < 2) return;
        if (!On)
        {
            BotSeats.Apply();
            return;
        }
        TFGame.PlayerInputs[1] = new BotInput();
        Console.WriteLine("[TF.Bots] bot: player 2 is the bot");
    }


}

/// <summary>Deaths in a level, for the bot's tests (TFBOTS_BOT=1).</summary>
[HarmonyPatch(typeof(Level), nameof(Level.Update))]
internal static class BotDeaths
{
    static readonly bool[] wasAlive = new bool[4];

    static int fired;
    static float fireClock;
    static readonly bool fire = Environment.GetEnvironmentVariable("TFBOTS_BOT_FIRE") == "1";

    internal static int UpdateTick;
    static bool noteFailed;

    // Last: other postfixes still read the buttons of the update just played.
    [HarmonyPriority(Priority.Last)]
    static void Postfix(Level __instance)
    {
        UpdateTick++;
        try { BotSight.Note(__instance); }
        catch (Exception e) { if (!noteFailed) Console.WriteLine("[TF.Bots] bot sight: " + e); noteFailed = true; }
        for (int seat = 0; seat < 4; seat++) BotInput.At(seat)?.Ahead(__instance);
        if (!AssignBotInput.On) return;
        // TFBOTS_BOT_FIRE=1 (tests): every 4 s of play, P1 "shoots" an arrow at the bot from 80 px
        // away, alternating sides, to measure the parry and the dodge.
        if (fire && !__instance.Frozen && __instance.GetPlayer(1) is Player bot && !bot.Dead && __instance.GetPlayer(0) is Player p1 && !p1.Dead)
        {
            fireClock += Engine.TimeMult;
            if (fireClock >= 240f)
            {
                fireClock = 0f; fired++;
                float side = fired % 2 == 0 ? 1f : -1f;
                var from = bot.Position + new Vector2(80f * side, -1f);
                var arrow = Arrow.Create(ArrowTypes.Normal, p1, from, side > 0 ? (float)Math.PI : 0f);
                __instance.Add(arrow);
                Console.WriteLine($"[TF.Bots] bot test: fire {fired} from {from.X:0},{from.Y:0}");
            }
        }
        for (int i = 0; i < 4; i++)
        {
            var p = __instance.GetPlayer(i);
            bool alive = p != null && !p.Dead;
            if (!alive && wasAlive[i]) Console.WriteLine("[TF.Bots] bot test: P" + (i + 1) + " died");
            wasAlive[i] = alive;
        }
    }
}
