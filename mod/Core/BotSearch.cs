using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>A candidate's simulated run: per frame position, vertical speed and dodging; its
/// shot (released at ShotAt, -1 if none); death by a flying arrow (DeathAt, H if alive).</summary>
internal sealed class BotRun
{
    public readonly Vector2[] Pos = new Vector2[BotSearch.H];
    public readonly float[] Vy = new float[BotSearch.H];
    public readonly bool[] Dodging = new bool[BotSearch.H];
    public readonly bool[] Ducking = new bool[BotSearch.H];
    public readonly Vector2[] Shot = new Vector2[BotSearch.H];
    public readonly bool[] ShotAlive = new bool[BotSearch.H];
    public int ShotAt, DeathAt, Arrows, Gain;
    /// <summary>The shot sticks in a solid within BotSearch.WallShotPx of where it left (at WallAt).</summary>
    public bool WallShot;
    public Vector2 WallAt;
    /// <summary>The frame after the shot's last frame in flight (ShotAt + 1 when it never flies).</summary>
    public int ShotEnd;
    /// <summary>Leftmost and rightmost x over the horizon (unwrapped: MinX may be below 0 when
    /// the run crosses the left/right border).</summary>
    public float MinX, MaxX;
    public bool Cooldown, OpenedChest;
    /// <summary>The archer at the horizon's last frame (BotValueNet's leaf features).</summary>
    public SimArcher End;
    /// <summary>The shot is a bomb (BotSearch.ModelsBlasts): its blast goes off at frame BlastAt
    /// (H or later: after the horizon) at BlastCentre.</summary>
    public BlastKind ShotBlast;
    public int BlastAt;
    public Vector2 BlastCentre;
    /// <summary>The shot is a bramble arrow that stuck (BotSearch.ModelsSpecials): its patch at
    /// BrambleCentre hurts from frame BrambleAt (H: no patch within the horizon).</summary>
    public int BrambleAt;
    public Vector2 BrambleCentre;
    /// <summary>The shot's kind (ModelsSpecials), where it left and its first speed: a seeking shot
    /// (bolt, feather) is flown again against each reply's run (BotSearch.SeekingShot).</summary>
    public ArrowKind ShotKind;
    public Vector2 ShotFrom, ShotSpeed0;
    /// <summary>The frame its own archer caught the shot back (H: never).</summary>
    public int ShotCaughtAt;
    /// <summary>The frame the shot hits a teammate (BotSearch.AddAlly; H: never). The shot stops there.</summary>
    public int AllyHitAt;
    /// <summary>The shot's kind as the value features see it (a bomb's included, modelled or not), when ShotAt &gt;= 0.</summary>
    public ArrowKind ValueKind;
    /// <summary>Encased in a prism (ModelsSpecials with Prism) over frames FrozenFrom..FrozenTo - 1:
    /// frozen, out of the arrows' and stomps' reach (FrozenFrom H: never).</summary>
    public int FrozenFrom, FrozenTo;
    /// <summary>Enemy arrows its own shot met (BotParams.Tink), and whether that shot left across its hyperdash (BotParams.Across).</summary>
    public int Tinks;
    public bool Across;
    /// <summary>A dodge of this run leads to no hyperdash and catches nothing (BotParams.NoPlainDodge; false for the other bots).</summary>
    public bool PlainDodge;
    public bool Frozen(int t) => t >= FrozenFrom && t < FrozenTo;
    /// <summary>What another shot from the same start needs of this run (BotSearch.AimedAgain): the frame it dies of anything
    /// but blasts, the arrows it caught, the nodes and pair frames of its body alone, where it faced at the release.</summary>
    public int BodyDeathAt, BodyNodes, BodyPairFrames, ShotFacing;
    public uint Caught;
    /// <summary>A bolt's or a feather's way while nobody turns it, after 0, 1... frames, known up to WayTo; it sticks in its frame
    /// WayEnd (BotSearch.SeekingShot). WayTo -1: not flown yet.</summary>
    public BotSearch.Flight[]? Way;
    public int WayTo, WayEnd;
}

/// <summary>The bot's search brain (docs/bot.md, "Search brain"): depth 2 like chess, over a
/// 30-frame horizon. Ply 1: each of the bot's macro-actions (BotMacro.All, plus "keep going" with
/// the running one). Ply 2: the nearest enemy's replies from its own candidate set; a move is
/// worth 0.7 × its worst reply + 0.3 × the mean over replies (pure minimax against an enemy that
/// reacts perfectly from frame 0 never finds a sure shot, so the bot would never shoot; a death
/// in any reply still sinks the move through the worst term). The two archers' motions do not
/// depend on each other (only kills do), so each candidate's trajectory is simulated once (BotSim) and the pairs
/// only check interactions: arrows (flying ones, and the shots each candidate makes) hitting a
/// non-dodging archer or caught by a dodging one, stomps. Each pair ends with BotEval. A reply
/// loop stops as soon as the move cannot reach the pick pool any more (alpha cut-off), and a hard
/// node budget (simulated frames + pair frames) bounds the cost. Everything reads only the level
/// state; buffers are reused from one search to the next.</summary>
internal sealed partial class BotSearch
{
    internal const int H = 30, DefaultNodeBudget = 5000; // 06/12, browser (interpreted): ~0.6 us a node; 15-17k nodes cost 8-20 ms a plan, 8k about 5 ms; one plan every 4 frames
    /// <summary>Pair frames (Interact) and flying-arrow checks counted as one node: a pair frame only compares two
    /// recorded runs, a simulated frame moves an archer through the tiles. Bot.Arena measured 7 ns
    /// against 50 ns (10/12); counted one for one, the budget was spent after the first 7 of 28
    /// candidates in 90 % of plans, so dodges, drops, hyperdashes and shots were never scored.</summary>
    internal const int PairFramesPerNode = 8;
    int pairFrames;
    /// <summary>The last Interact's enemy died of the bot's own shot.</summary>
    bool myShotKilled;
    /// <summary>The last Interact's enemy was encased by the bot's own prism shot.</summary>
    bool myShotEncased;
    /// <summary>The search as of 60d384d, before the movement review (every frame of a pair and
    /// every flying-arrow check one node, candidates in the fixed order, all 17 replies, the pull
    /// to the middle column everywhere): Bot.Arena's duel --legacy measures against it. The mod
    /// never sets it.</summary>
    public bool Legacy;
    /// <summary>The search sees the miasma (docs/bot.md, "Miasma"). Off: main's search before it
    /// (Bot.Arena's duel --blind-b measures against it). The mod never clears it.</summary>
    public bool SeesMiasma = true;
    bool miasma;
    /// <summary>The search takes the teammates of <see cref="AddAlly"/> (docs/bot-coop.md, plan step 1).
    /// Off: AddAlly is ignored, the search as before it (Bot.Arena's duel --teams --allies-off-b
    /// measures against it). The mod never clears it.</summary>
    public bool ModelsAllies = true;
    /// <summary>Frames between the bot's buttons and its archer (the ping; Bot.Arena: Settings.Ping).
    /// The bot's shot at run frame t leaves that much later than now, so a teammate seen now is led
    /// that many frames before its run (<see cref="AllyLead"/>; docs/bot-coop.md, section 8).</summary>
    internal int InputDelay;
    /// <summary>How the search models teammates (docs/bot-coop.md, section 8): led by
    /// <see cref="InputDelay"/> frames (AllyLead), on its course (AllyHeld: its sideways speed's way
    /// and its rising jump held, instead of idle buttons), and its hitbox AllyMarginPx wider each way
    /// for the bot's shot. All off: the teammate idle from where it is now (step 1). Default: led and
    /// 4 px (2v2 against both off, 200 games: teamkills 0.062 a round against 0.092; won 95 of 200, lost 81).</summary>
    public bool AllyLead = true, AllyHeld;
    public float AllyMarginPx = 4f;
    /// <summary>A teammate whose running macro is known (a bot: <see cref="AddAlly"/>'s plan) runs that
    /// macro's buttons instead of idle ones over <see cref="AllyPlanSpan"/> (docs/bot-coop.md, section 9.2).
    /// Off, or a teammate without a known plan (a human): idle or AllyHeld as before. Default: on over
    /// the lead (2v2 against the step-1 search, 100 games a seed: won 45/44 and 45/42, teamkills 15 and 21
    /// against 23 and 33 with lead and margin alone; to the horizon and over the script lost seed 11).</summary>
    public bool AllyPlan = true;
    public enum PlanSpan : byte { Horizon, Script, Lead }
    /// <summary>With AllyPlan, how long the teammate runs its macro: to the horizon (its continuation),
    /// over its script (BotMacro.Length: it replans by then), or over the lead only (the buttons its
    /// brain has already sent, InputDelay frames); idle (or AllyHeld) after.</summary>
    public PlanSpan AllyPlanSpan = PlanSpan.Lead;
    /// <summary>Off (screened, not kept: seed 7 won 44, lost 45). The brain plans again, before a planned shot's release, when the shot from the state
    /// now meets a teammate (<see cref="ReleaseMeetsAlly"/>; docs/bot-coop.md, section 9.3): from the
    /// archer still aiming the plan can aim elsewhere (a Shoot macro), release the way it faces (any
    /// other macro) or keep the shot (scoring the hit as a death). Without teammates nothing changes.</summary>
    public bool AllyReplan;
    /// <summary>The search sees bomb blasts (docs/bot.md, "Bomb blasts in the search"): lit bombs
    /// (<see cref="AddBlast"/>) and the bombs the archers' shots fire (<see cref="SetShotBlast"/>,
    /// <see cref="AddFoe"/>) kill every archer in reach when they go off, their owner too; a
    /// blast after the horizon kills an archer that could not get far enough from it at
    /// BotBlast.EscapePxPerFrame (seen as a death at the horizon's last frame). Off (the default):
    /// the search as before.</summary>
    public bool ModelsBlasts;
    /// <summary>With ModelsBlasts: the bot's bomb shot whose blast catches the enemy (in the reply's
    /// run, or after the horizon unless it can get away) kills it.</summary>
    public bool ScoresBlastKills;
    /// <summary>The blast centre is this many pixels behind the shot's tip (the mod: the game's
    /// BotBlast.GameBackPx; Bot.Arena blasts at the tip).</summary>
    internal float BlastBackPx;
    internal const int MaxBlasts = 8;
    /// <summary>Blasts up to this many frames after the horizon are checked (a bomb shot's fuse is 50).</summary>
    internal const int LateBlastFrames = BotBlast.BombFuse;
    readonly Vector2[] blastCentre = new Vector2[MaxBlasts];
    readonly int[] blastFrame = new int[MaxBlasts];
    readonly bool[] blastSuper = new bool[MaxBlasts];
    /// <summary>The flying arrow (AddArrow's index) each blast is, -1 for a stuck one.</summary>
    readonly int[] blastArrow = new int[MaxBlasts];
    int blastCount;
    /// <summary>The blast of the arrow each archer fires next (the game shoots its special arrows first).</summary>
    BlastKind meShot;
    readonly BlastKind[] foeShot = new BlastKind[MaxFoes];
    /// <summary>The special arrows the search predicts (docs/bot.md, "Special arrows in the search";
    /// Bot.Arena duel --specials-a): a set of ArrowKind bits (<see cref="SpecialBit"/>). A kind in
    /// the set flies by BotSpecials' rules in the arrows the caller predicts (<see cref="AddArrow"/>)
    /// and in the archers' next shots (<see cref="SetShotKind"/>, <see cref="AddFoe"/>): a laser at
    /// 5 px a frame bouncing off the tiles, a drill through its first solid, a bolt or a feather
    /// seeking the other side where it stands at the plan's start (approximated). A special shot
    /// can hit its own archer once OwnShotSafeFrames have passed (a laser bouncing back). A bramble
    /// shot that sticks leaves a patch (BotSpecials.BrambleRadius, from BrambleDelay frames on)
    /// deadly to both sides when not dodging; patches already there and those of bramble arrows in
    /// flight come from <see cref="AddBramble"/>. 0 (the default): every arrow flies as a normal
    /// one, the search as before.</summary>
    public uint ModelsSpecials;
    /// <summary>Every arrow homes a little (BotSpecials.HomeTurn), and a shot at an enemy within 36 px goes straight at it
    /// (Player.FindAutoLockAngle). The arrows in flight are flown again in each run that they could turn to; the shots of the two
    /// archers only get the aim, their homing would cost a flight a pair. Off: straight flights, as the search was before.</summary>
    public bool Homing = true;
    /// <summary>The game's prism arrow: it kills like any other, and cages who catches it in a dodge (SimArcher.CageLeft). Off: the
    /// rule the search had, wrongly: it cages who it hits, unhurt, and is caught like any other.</summary>
    public bool PrismKills = true;
    const float LockReach = 36f;
    static readonly float LockCone = MathF.Cos(MathF.PI * 13f / 36f);
    /// <summary>Of the arrows flown again, those that only home (not a bolt, nor a feather): where they go changes little.</summary>
    uint homingArrows;
    internal static uint SpecialBit(ArrowKind k) => 1u << (int)k;
    /// <summary>The bot's own laser is followed this many frames past the horizon (its way back).</summary>
    internal const int LateLaserFrames = 15;
    /// <summary>The kind as the search predicts it: <paramref name="k"/> when in ModelsSpecials, else a normal arrow.</summary>
    internal ArrowKind Modelled(ArrowKind k) => (ModelsSpecials & SpecialBit(k)) != 0 ? k : ArrowKind.Normal;
    /// <summary>The kind of the arrow each archer fires next (a kind in ModelsSpecials, else Normal).</summary>
    ArrowKind meShotKind;
    readonly ArrowKind[] foeShotKind = new ArrowKind[MaxFoes];
    /// <summary>The next arrow's kind as the caller gave it, modelled or not (the value features' layout 2).</summary>
    ArrowKind meShotRaw;
    readonly ArrowKind[] foeShotRaw = new ArrowKind[MaxFoes];
    /// <summary>Each flying arrow's kind as the caller gave it (<see cref="AddArrow"/>; the value features' layout 2).</summary>
    readonly ArrowKind[] arrowKind = new ArrowKind[MaxArrows];
    /// <summary>Whom a seeking shot looks for: the other side's archers where they stand at the plan's start.</summary>
    readonly Vector2[] seekFoes = new Vector2[MaxFoes], seekMe = new Vector2[1];
    /// <summary>A seeking kind (bolt, feather): its path depends on where its targets go, so a
    /// flying one is flown again in each run it seeks (<see cref="AddSeekingArrow"/>), a shot in
    /// each pair (<see cref="SeekingShot"/>), against that run's archer frame by frame.</summary>
    internal static bool Seeks(ArrowKind k) => k is ArrowKind.Bolt or ArrowKind.Feather;
    /// <summary>A trigger arrow's blast goes off once an archer other than its owner comes within
    /// this many pixels of it (the arena's Specials.TriggerReach: the owner detonates at its closest).</summary>
    internal const float TriggerReach = 30f;
    internal const int MaxTriggers = 8;
    /// <summary>A stuck trigger this far from an archer's start is out of its reach over the horizon (30 frames at up to 5 px).</summary>
    const float TriggerFarPx = TriggerReach + 150f;
    readonly float[] triggerNear = new float[MaxTriggers];
    /// <summary>The prism arrows among the flying ones (bit k; <see cref="MarkPrism"/>): one that hits
    /// an archer not dodging encases it, frozen for the rest of the horizon and out of reach of
    /// the other arrows (the arena's prism; ModelsSpecials with Prism), not a death.</summary>
    uint prismArrows;
    /// <summary>Frames each archer stays encased from the plan's start (SetFrozen; 0: free).</summary>
    int meFrozen;
    readonly int[] foeFrozen = new int[MaxFoes];
    // Trigger arrows on the board (AddTrigger): the flying arrow's index (its path) or -1 and where it stuck, whom it can blast.
    readonly int[] triggerArrow = new int[MaxTriggers];
    readonly Vector2[] triggerAt = new Vector2[MaxTriggers];
    readonly uint[] triggerWho = new uint[MaxTriggers];
    int triggerCount;
    /// <summary>The bot's own bolt or feather shot seeks in the search. Off: it flies straight at its
    /// speed (a lower bound). Its replies cannot react once it is in flight (they are fixed from
    /// frame 0), so a homing shot "kills" in most of them where the enemy would dodge and catch it:
    /// with it on, bolt duels scored 53 % / 46 %; off, 57 % / 56 % (BOLT-STATUS.md, 50 games a seed).
    /// The enemy's seeking shot still seeks the bot's run (the danger side).</summary>
    internal bool OwnShotsSeek;
    // Flying seeking arrows (AddSeekingArrow): their state at the plan's start, whom they seek (bit 0 the bot, 1 + f enemy f).
    readonly ArrowKind[] seekKind = new ArrowKind[MaxArrows];
    readonly Flight[] seek0 = new Flight[MaxArrows];
    readonly int[] seekAge0 = new int[MaxArrows];
    readonly uint[] seekWho = new uint[MaxArrows];
    /// <summary>The arrows flown again per run (bit k).</summary>
    uint seekingArrows;
    // A run's own flight of the seeking arrows (Simulate's scratch).
    readonly Flight[] seekCur = new Flight[MaxArrows];
    readonly Vector2[] seekTargets = new Vector2[MaxFoes + 1];
    /// <summary>Between two runs of the same archer a seeking arrow flies the same way until that archer comes near enough to turn it
    /// (BotSpecials.SeekReach): that way is flown once a plan, frame by frame as it is asked for, and a run flies the arrow itself only
    /// from where it turns. Off: each run flies it whole (the checks compare the two: the same plans, bit for bit).</summary>
    internal bool SharesFlights = true;
    /// <summary>A step already flown in this plan: the arrow before it and the archer it was flown at, then the arrow after it. Runs that
    /// begin alike ask for the same ones.</summary>
    struct Flown { public long For; public Vector2 Self; public Flight From, To; public bool Flies; }
    /// <summary>Steps kept for an arrow and a frame, by where the archer is.</summary>
    const int FlownWays = 4;
    readonly Flown[] flown = new Flown[MaxArrows * H * FlownWays];
    /// <summary>The same for the shots that home (<see cref="Track"/>): by frame, then by where the shot and the archer are.</summary>
    const int ShotWays = 32;
    readonly Flown[] shotFlown = new Flown[H * ShotWays];
    internal struct Flight { public Vector2 Pos, Speed; public float Counter; public int TurnCd, Bounces, Drill; }
    /// <summary>Arrow k after t frames without the archer <see cref="sharedFor"/>: k * (H + 1) + t; it sticks in its frame sharedEnd[k].</summary>
    readonly Flight[] shared = new Flight[MaxArrows * (H + 1)];
    readonly int[] sharedEnd = new int[MaxArrows];
    /// <summary>The same by frame: where arrow k is after frame t (k * H + t), and as bits those that fly on after it, those this archer may turn in it.</summary>
    readonly Vector2[] sharedAt = new Vector2[MaxArrows * H];
    readonly uint[] sharedLive = new uint[H], sharedTurns = new uint[H];
    /// <summary>Where every arrow is, side by side, to look at four at once: arrow k before frame t at t * MaxArrows + k, after it a row further;
    /// one that homes, on its shared way. And how far each looks for an archer, squared.</summary>
    readonly float[] laneX = new float[(H + 1) * MaxArrows], laneY = new float[(H + 1) * MaxArrows], laneReach = new float[MaxArrows];
    /// <summary>Four arrows at once (the tests also look at them one by one).</summary>
    internal bool Lanes = true;
    /// <summary>The archer the shared flights leave out (its bit in seekWho), 0: none flown yet.</summary>
    uint sharedFor;
    // A seeking shot flown against one reply (Interact's scratch).
    readonly Vector2[] pairShotMine = new Vector2[H], pairShotFoe = new Vector2[H];
    readonly bool[] pairAliveMine = new bool[H], pairAliveFoe = new bool[H];
    internal const int MaxBrambles = 32;
    readonly Vector2[] brambleCentre = new Vector2[MaxBrambles];
    /// <summary>A patch's shape: a diamond of brambleRadius (&gt; 0, the arena's), else a box of half
    /// sizes brambleHalf (a piece of the game's Brambles).</summary>
    readonly float[] brambleRadius = new float[MaxBrambles];
    readonly Vector2[] brambleHalf = new Vector2[MaxBrambles];
    readonly int[] brambleFrom = new int[MaxBrambles];
    int brambleCount;
    // Weights (death, kill, margin, worst reply, wasted shot...): BotParams.
    /// <summary>A wall shot (user, 10/12: "bots shoot too many arrows in walls in front of it"):
    /// the arrow sticks in a solid within this many pixels of where it left (2.4 tiles), before
    /// hitting or being caught, still in its straight flight (shooting counter running: an arrow
    /// shot up that falls back next to the archer is not one). Scored by BotParams.WallShot,
    /// counted by Bot.Arena.</summary>
    internal const float WallShotPx = 24f;
    internal static bool IsWallShot(Vector2 from, Vector2 stuck, float counter) => counter > 0f && ArrowPath.Distance(from, stuck) <= WallShotPx;
    /// <summary>A wall shot the bot can take back soon costs nothing (BotParams.WallShot): its
    /// arrow within this many path steps (BotPaths.StepsTo; a walked cell ~7 frames, a jump ~20:
    /// about a second) of where the bot shot, and the bot keeps an arrow at the horizon.</summary>
    internal const int WallShotReachSteps = 5;
    /// <summary>The level's path graph for the wall-shot check (null: every wall shot costs).</summary>
    internal BotPaths? Paths;
    internal readonly BotStrategy Strategy = new();
    internal const int MaxCand = 48, MaxFoes = 3, MaxArrows = 24, MaxPickups = 16, MaxAllies = 3;

    readonly BotRun[] mine = NewRuns(MaxCand), theirs = NewRuns(MaxCand), others = NewRuns(MaxFoes), allies = NewRuns(MaxAllies);
    /// <summary>Teammates the bot's arrows can hurt (docs/bot-coop.md: Quest, Dark World, team Versus
    /// without the no-friendly-fire variant), from <see cref="AddAlly"/>. Each keeps its motion (idle
    /// buttons) over the horizon; the bot's shot that would hit one stops there and scores as the
    /// bot's own death (BotParams.Death), so the search never plans to shoot a teammate. A dodging
    /// teammate catches it (the shot stops, no cost). None (Versus, the arena): the search as before.</summary>
    readonly SimArcher[] allyStart = new SimArcher[MaxAllies];
    /// <summary>Each teammate's running macro (AddAlly's plan; null: unknown) and the macro frame its
    /// archer runs now, at the lead's first frame (negative: frames of the macro before it, idle here).</summary>
    readonly BotMacro?[] allyPlan = new BotMacro?[MaxAllies];
    readonly int[] allyPlanFrom = new int[MaxAllies];
    int allyCount;
    /// <summary>Teammates taken in this search (AddAlly since Begin).</summary>
    internal int AllyCount => allyCount;
    static BotRun[] NewRuns(int n) { var r = new BotRun[n]; for (int i = 0; i < n; i++) r[i] = new BotRun(); return r; }

    // Flying arrows predicted once per search: position per frame, alive mask, which archers it can hurt.
    // Flat (arrow k at frame t: k * H + t) and as bit masks (bit k): the browser interprets every
    // two-dimensional index as a call.
    readonly Vector2[] arrowPos = new Vector2[MaxArrows * H];
    /// <summary>Per frame, the arrows still flying (bit k).</summary>
    readonly uint[] arrowAliveAt = new uint[H];
    /// <summary>The arrows that can hurt the bot (bit k), and each enemy.</summary>
    uint arrowHurtsMe;
    readonly uint[] arrowHurtsFoe = new uint[MaxFoes];
    int arrowCount;
    readonly Vector2[] pickups = new Vector2[MaxPickups];
    readonly bool[] pickupIsChest = new bool[MaxPickups];
    int pickupCount;

    public readonly BotMacro[] Cands = new BotMacro[MaxCand];
    public readonly int[] CandOffset = new int[MaxCand];
    public readonly float[] Score = new float[MaxCand];
    public readonly bool[] Searched = new bool[MaxCand];
    /// <summary>Replies in which the candidate dies (of those searched before a cut-off).</summary>
    public readonly int[] DeathReplies = new int[MaxCand];
    public int CandCount, Nodes;

    /// <summary>The learned leaf evaluation (docs/bot.md, "NNUE leaf evaluation"; Bot.Arena duel
    /// --nnue-a): null, the search as before (the mod). Set: a pair where nobody dies scores
    /// ValueWeight × ValueScale × the network's value + (1 - ValueWeight) × BotEval; a death or
    /// a kill inside the line keeps BotEval's exact score.</summary>
    internal BotValueNet? Value;
    /// <summary>The network, weight and scale of this plan: <see cref="Value"/> when set (Bot.Arena),
    /// else the shipped one when BotParams.LeafNet is on (the mod), else none.</summary>
    BotValueNet? leaf;
    float leafWeight, leafScale;
    internal float ValueWeight = 1f, ValueScale = 1000f;
    /// <summary>The first layer over the whole input every pair, without the accumulator split (cost measure only).</summary>
    internal bool ValueUnsplit;
    /// <summary>The network scores only the best this many candidates by BotEval (0: every pair).</summary>
    internal int ValueTopK = 6;
    /// <summary>Leaf work of the last plan: archer blocks through the first layer (mine and the
    /// enemy's), pairs evaluated (pair block and the rest of the network). Cost estimates only.</summary>
    internal int ValueArchers, ValuePairs;
    /// <summary>Archer blocks through the first layer incrementally (chess NNUE's update, BotValueNet.Update):
    /// my block from the last candidate's, the enemy's from the last reply's, adding only the inputs
    /// that changed (duel --nnue-inc). Off: each block from scratch, as shipped 11/12. ValueInputs: the
    /// archer-block inputs added in the last plan (cost measure).</summary>
    internal bool ValueIncremental;
    internal int ValueInputs;
    /// <summary>A long view beside <see cref="Value"/> (user, 22/12: strategies chosen by a network): a layout 2
    /// network of "who wins this round", learned on human matches. Once per rescored candidate, against
    /// the enemy standing still: AdviceWeight × its value in [-1, 1] is added to the score. Null: off.</summary>
    internal BotValueNet? Advice;
    internal float AdviceWeight;
    float[][] adviceAct = Array.Empty<float[]>();

    float Advise(BotRun me)
    {
        var net = Advice!; var layout = net.Layout; var foe = theirs[0];
        if (adviceAct.Length == 0 || adviceAct[0].Length != net.Net.Inputs) adviceAct = net.Net.NewActivations();
        int n = valueArrowCount, nb = valueBombCount, nr = valueBrambleCount;
        if (me.ShotAt >= 0 && me.ShotAlive[H - 1]) valueArrows[n++] = ShotArrow(me, H - 1 - me.ShotAt >= OwnShotSafeFrames, true);
        Span<float> x = stackalloc float[layout.Size];
        bool hm = NearestPickup(me.End.Pos, out var am), hf = NearestPickup(foe.End.Pos, out var af);
        ValueFeatures.Archer(x, world, me.End, H - 1, hm, am, layout.V2, NextKindAtEnd(me.End, meShotRaw));
        ValueFeatures.Archer(x.Slice(layout.ArcherSize), world, foe.End, H - 1, hf, af, layout.V2, NextKindAtEnd(foe.End, foeShotRaw[0]));
        ValueFeatures.Pair(valuePair, world, me.End, foe.End, valueArrows.AsSpan(0, n), valueBombs.AsSpan(0, nb), valueBrambles.AsSpan(0, nr), layout.V2);
        valuePair.AsSpan(0, layout.PairSize).CopyTo(x.Slice(2 * layout.ArcherSize));
        return net.Full(x, adviceAct);
    }

    readonly float[] valuePrevMe = new float[ValueFeatures.ArcherSize2], valuePrevFoe = new float[ValueFeatures.ArcherSize2];
    bool valueMeReady;
    int valueLastFoe;
    int[] valueOn = Array.Empty<int>();
    float[] valueAccMe = Array.Empty<float>(), valueAccFoe = Array.Empty<float>(), valueAcc = Array.Empty<float>();
    readonly float[] valueIn = new float[ValueFeatures.ArcherSize2], valuePair = new float[ValueFeatures.PairSize2];
    readonly bool[] valueFoeReady = new bool[MaxCand];
    /// <summary>A score already given in this plan to the same two archers and the same pair block, bit for bit, is given again (off: the tests
    /// compare). Archers alike share a number: the first candidate's, or the first reply's, whose accumulator is the same.</summary>
    internal bool SharesScores = true;
    /// <summary>A plan scores a candidate twice at most.</summary>
    float[] valueMeKept = Array.Empty<float>();
    int valueMeCount, valueMeId;
    readonly int[] valueFoeId = new int[MaxCand];
    const int ScoresKept = 128;
    readonly int[] scoreStamp = new int[ScoresKept], scoreWho = new int[ScoresKept];
    readonly float[] scoreValue = new float[ScoresKept], scorePair = new float[ScoresKept * ValueFeatures.PairSize2];
    static bool SameBits(ReadOnlySpan<float> a, ReadOnlySpan<float> b) =>
        System.Runtime.InteropServices.MemoryMarshal.AsBytes(a).SequenceEqual(System.Runtime.InteropServices.MemoryMarshal.AsBytes(b));
    readonly ValueArrow[] valueArrows = new ValueArrow[MaxArrows + 2];
    /// <summary>Layout 2's hazards at the horizon's last frame: lit bombs (those of the plan's
    /// start, then both shots'), bramble patches (likewise).</summary>
    readonly ValueHazard[] valueBombs = new ValueHazard[MaxBlasts + 2], valueBrambles = new ValueHazard[MaxBrambles + 2];
    float[][] valueAct = Array.Empty<float[]>();
    int valueArrowCount, valueBombCount, valueBrambleCount;

    const int ReplyShotsFrom = 9, MinScored = 3, ReplyCount = 17;
    /// <summary>Nodes kept back from the candidate loop when seeking arrows fly or an enemy's next
    /// shot seeks: its budget is checked before each candidate (one costs up to ~110 nodes there)
    /// and the value network's rescoring follows; without it such plans reached 5,300-5,500 nodes.</summary>
    internal const int SeekReserve = 300;
    /// <summary>The seeking work's cost cap (SeekReserve and the per-pair reuse below). Off: the search
    /// as on 99daeda (Bot.Arena duel --seek-uncapped-b measures against it).</summary>
    internal bool SeekCap = true;
    // Interact's outcome per candidate and reply in this plan (RescoreTopK reuses it instead of
    // flying every pair again): valid where pairStamp equals planStamp.
    readonly int[] pairStamp = new int[MaxCand * ReplyCount], pairDie = new int[MaxCand * ReplyCount], pairFoeDie = new int[MaxCand * ReplyCount];
    readonly float[] pairExtra = new float[MaxCand * ReplyCount], pairScore = new float[MaxCand * ReplyCount];
    readonly bool[] pairShotKilled = new bool[MaxCand * ReplyCount], pairShotEncased = new bool[MaxCand * ReplyCount];
    readonly int[] othersStamp = new int[MaxCand], othersDie = new int[MaxCand];
    readonly float[] othersScore = new float[MaxCand];
    int planStamp;
    static readonly BotMacro[] Replies =
    {
        new(BotMacro.Kind.Idle), new(BotMacro.Kind.Walk, -1), new(BotMacro.Kind.Walk, 1),
        new(BotMacro.Kind.JumpHeld, 0), new(BotMacro.Kind.JumpHeld, -1), new(BotMacro.Kind.JumpHeld, 1),
        new(BotMacro.Kind.Drop), new(BotMacro.Kind.Dodge, -1, 0), new(BotMacro.Kind.Dodge, 1, 0),
        new(BotMacro.Kind.Shoot, 1, 0), new(BotMacro.Kind.Shoot, -1, 0), new(BotMacro.Kind.Shoot, 0, -1), new(BotMacro.Kind.Shoot, 0, 1),
        new(BotMacro.Kind.Shoot, 1, -1), new(BotMacro.Kind.Shoot, -1, -1), new(BotMacro.Kind.Shoot, 1, 1), new(BotMacro.Kind.Shoot, -1, 1),
    };

    /// <summary>Team games: the extra value of a kill because the round drags (BotParams.HurryKill).</summary>
    public float Hurry;
    /// <summary>A round nothing ends any more: 0, then up to 1 (<see cref="Dragging"/>). The game's miasma passes once; two bots that both
    /// live through it kept out of each other's line for ever, their arrows in hand (seen in the game: 15 minutes, neither dead).
    /// A kill is worth more, a missed shot and a line of fire cost less, and coming closer pays. At 0 nothing changes.</summary>
    public float Drags;
    /// <summary>Frames of a level: the miasma comes at 1,500 of the round and is gone 1,620 later; the intro takes some more.</summary>
    internal const float DragsFrom = 3300f, DragsFully = 4500f;
    internal static float Dragging(float frames) => Math.Clamp((frames - DragsFrom) / (DragsFully - DragsFrom), 0f, 1f);
    /// <summary>The weights of the search and the evaluation (the mod: always the defaults).</summary>
    public BotParams P = BotParams.Default;
    /// <summary>The bot's candidate set (the mod: BotMacro.All; Bot.Arena's duel --aerial-a adds
    /// the aerial macros, BotMacro.WithAerial).</summary>
    public BotMacro[] Macros = BotMacro.All;
    /// <summary>The search's archers move with walls (SimArcher.Walls: wall slide, wall jump,
    /// ledge grab; docs/bot.md, "Walls and ledges (11/12)"). Off (the mod's default): BotSim as before.</summary>
    public bool ModelsWalls;
    /// <summary>Simulated frames per plan before the remaining candidates are skipped (Bot.Arena trains with less).</summary>
    public int NodeBudget = DefaultNodeBudget;

    /// <summary>The bot's buttons already sent but not yet applied (the bot ping; docs/bot.md, "Falls
    /// and stomps (12/12)"), oldest first: the bot's runs play them over their first frames, then the
    /// candidate's script, so every run starts from the archer as it is now, at the same frame as
    /// the enemies' replies and the flying arrows. Planning from where those buttons will have taken
    /// it instead (as before) set the bot's run `ping` frames ahead of every reply: 6 frames of an
    /// enemy's fall (17 px) out of step, and most stomps came from a move the search had seen safe.</summary>
    readonly SimInput[] pending = new SimInput[MaxPending];
    int pendingCount;
    internal const int MaxPending = 16;
    /// <summary>Nodes kept back from the candidate loop when pending buttons are played (see Run).</summary>
    internal const int PendingReserve = 200;

    /// <summary>The caller gives the pending buttons (<see cref="SetPending"/>) and the archer as it is
    /// now, instead of the archer where they will have taken it. Off: the search as before (Bot.Arena's
    /// duel --predict-self-b measures against it; its other users keep it off).</summary>
    public bool PlansFromNow;

    /// <summary>The pending buttons (see <see cref="pending"/>); call after Begin.</summary>
    internal void SetPending(ReadOnlySpan<SimInput> sent)
    {
        pendingCount = Math.Min(sent.Length, MaxPending);
        sent.Slice(0, pendingCount).CopyTo(pending);
    }

    BotWorld world = null!;
    /// <summary>The level's other dangers (filled after Begin), and the seats of the archers: some dangers spare one, one follows one.</summary>
    internal readonly BotHazards Hazards = new();
    internal int Seat = -1;
    readonly int[] foeSeat = new int[MaxFoes];
    bool leaving;
    BotEval.Context ctx;
    SimArcher meStart;
    readonly SimArcher[] foeStart = new SimArcher[MaxFoes];
    int foeCount;

    /// <summary>Searches from the state set before (the mod: <c>Search(Level, ...)</c>; Bot.Arena:
    /// <see cref="Begin"/>, <see cref="AddFoe"/>, <see cref="AddArrow"/>, <see cref="AddPickup"/>)
    /// and fills Cands/Score (Searched false for candidates the node budget cut off).
    /// <paramref name="running"/> with its clock is the macro the bot is executing ("keep going"
    /// candidate, listed first). <paramref name="goTo"/> is the BotPaths step toward the bot's
    /// goal, if any (a navigation bonus in the evaluation).</summary>
    public void Run(bool prevJump, bool prevDodge, BotMacro? running, int runningClock, BotMacro? goTo)
    {
        world.T = 0;
        miasma = SeesMiasma && world.HasMiasma;
        if (Value != null) { leaf = Value; leafWeight = ValueWeight; leafScale = ValueScale; }
        else if (P.LeafNet && !Legacy) { leaf = BotValueNet.Shipped; leafWeight = BotValueNet.ShippedWeight; leafScale = BotValueNet.ShippedScale; }
        else leaf = null;
        ctx = new BotEval.Context { P = P, WrapsX = !Legacy && world.WrapsX, World = miasma ? world : null, OtherFoes = Math.Max(0, foeCount - 1), Hurry = Hurry + DragsKill * Drags, Drags = Drags };
        if (P.Hole > 0f && foeCount > 0)
        {
            ctx.Below = BotWorld.Delta(foeStart[0].Pos.Y - meStart.Pos.Y, BotWorld.Height) < AbovePx;
            ctx.Holes = holes;
            // Open at the bottom and right under it at the top: 10 px columns.
            for (int c = 0; c < BotWorld.W; c++)
            {
                float x = c * 10f + 5f;
                if (!world.SolidAt(x, BotWorld.Height - 5f) && !world.SolidAt(x, 5f)) holes[ctx.HoleCount++] = x;
            }
        }
        if (P.Taunt > 0f && foeCount > 0)
        {
            float gap = ArrowPath.Distance(meStart.Pos, foeStart[0].Pos);
            if (gap < P.TauntNear) leaving = true; else if (gap > P.TauntFar) leaving = false;
            ctx.Leaving = leaving;
        }
        bool shoots = meStart.Arrows > 0 && P.NoShoot < 1f;
        ctx.HasPickup = NearestPickup(meStart.Pos, out ctx.Pickup);
        if (P.StratPull > 0f && Paths != null && allyCount == 0)
        {
            Strategy.Think(Paths, meStart, foeStart[0], foeCount > 0, pickups, pickupIsChest, pickupCount, P);
            ctx.Strategy = Strategy;
        }

        sharedFor = 0; CandCount = 0; pairFrames = 0; planStamp++; myFirstShot = foeFirstShot = null;
        if (running is BotMacro r && runningClock > 0) AddCand(r, runningClock);
        // The navigation's step next (scored before a budget cut-off), then the fixed order.
        bool navFirst = !Legacy && goTo is BotMacro nav && (nav.What != BotMacro.Kind.Shoot || shoots);
        if (navFirst) AddCand(goTo!.Value, 0);
        // In a hyperdash: the two shots across it that keep it going (first: a budget cut-off must not drop them).
        if (P.Across > 0f && shoots && InHyper(meStart))
        {
            int k = meStart.Speed.X > 0f ? 2 : 0;
            var (ax, ay) = AcrossOf(meStart.Speed);
            AddCand(new BotMacro(BotMacro.Kind.ShootOn, ax, ay, k), 0);
            AddCand(new BotMacro(BotMacro.Kind.ShootOn, -ax, -ay, k), 0);
        }
        foreach (var m in Macros)
            if ((m.What != BotMacro.Kind.Shoot || shoots) && !(navFirst && Same(m, goTo!.Value))) AddCand(m, 0);

        for (int c = 0; c < CandCount; c++)
            Simulate(meStart, prevJump, prevDodge, Cands[c], CandOffset[c], mine[c], true);
        // An enemy without arrows cannot shoot: its shot replies would be idle ones counted
        // again (9 of 17 replies, the mean leaning on standing still). Shots are listed last.
        int replyCount = foeCount == 0 ? 0 : foeStart[0].Arrows > 0 || Legacy ? Replies.Length : ReplyShotsFrom;
        for (int k = 0; k < replyCount; k++)
            Simulate(foeStart[0], false, false, Replies[k], 0, theirs[k], false, 0);
        for (int f = 1; f < foeCount; f++)
            Simulate(foeStart[f], false, false, new BotMacro(BotMacro.Kind.Idle), 0, others[f], false, f);
        if (allyCount > 0)
        {
            for (int a = 0; a < allyCount; a++) SimulateAlly(allyStart[a], allies[a], AllyPlan ? allyPlan[a] : null, allyPlanFrom[a]);
            for (int c = 0; c < CandCount; c++) StopAtAllies(mine[c]);
        }
        // The evaluation's lines of fire: the blocks where they are at the horizon.
        world.T = H - 1;
        if (leaf != null) ValueBegin(replyCount);

        float best = float.NegativeInfinity;
        // With the value network on the top K only (ValueTopK), the first pass ranks by BotEval.
        bool valueEverywhere = leaf != null && ValueTopK <= 0;
        bool seekWork = (seekingArrows & ~homingArrows) != 0;
        for (int f = 0; f < foeCount; f++) seekWork |= Seeks(foeShotKind[f]);
        int budget = seekWork && SeekCap ? NodeBudget - SeekReserve : NodeBudget;
        // Runs that start with the ping's pending buttons meet the replies more often (more pair
        // frames per candidate): without this reserve plans reached 5,055 nodes (4,900 is the cap).
        if (pendingCount > 0) budget -= PendingReserve;
        // Reply pruning (BotParams.AdaptiveReplies): a first pass against a few replies ranks the
        // candidates, then only the best ones meet every reply. The pair outcomes are cached per plan
        // (pairStamp), so the second pass computes just the replies the first pass did not.
        int shortCount = replyCount;
        if (P.AdaptiveReplies >= 1f && replyCount > (int)P.AdaptiveReplies) shortCount = (int)P.AdaptiveReplies;
        for (int c = 0; c < CandCount; c++)
        {
            Searched[c] = false; DeathReplies[c] = 0;
            // The running macro and the navigation's step are always scored (with many flying
            // arrows the runs alone can pass the budget: the bot would keep its old macro blind).
            if ((c >= MinScored || Legacy) && Nodes > budget) continue;
            if (mine[c].PlainDodge) continue;   // against this bot's rules
            float score = ScoreCandidate(c, goTo, shortCount, best, valueEverywhere);
            Score[c] = score; Searched[c] = true;
            if (score > best) best = score;
        }
        if (shortCount < replyCount)
        {
            int keepN = Math.Max(1, Math.Min(CandCount, (int)P.AdaptiveKeep));
            var keep = new List<int>(keepN);
            for (int c = 0; c < Math.Min(MinScored, CandCount); c++) if (Searched[c]) keep.Add(c);
            for (int c = 0; c < CandCount && keep.Count < keepN; c++) if (Searched[c] && !keep.Contains(c)) keep.Add(c);
            keep.Sort((x, y) => Score[y].CompareTo(Score[x]));
            while (keep.Count > keepN) keep.RemoveAt(keep.Count - 1);
            best = float.NegativeInfinity;
            for (int c = 0; c < CandCount; c++) if (Searched[c]) best = Math.Max(best, Score[c]);
            foreach (int c in keep) { Score[c] = ScoreCandidate(c, goTo, replyCount, best, valueEverywhere); if (Score[c] > best) best = Score[c]; }
        }
        if (leaf != null && ValueTopK > 0) RescoreTopK(goTo, replyCount);
    }

    /// <summary>Candidate <paramref name="c"/>'s score against the replies (alpha cut-off below
    /// <paramref name="best"/> - Margin); <paramref name="useValue"/>: pairs where nobody dies end
    /// with the value network.</summary>
    float ScoreCandidate(int c, BotMacro? goTo, int replyCount, float best, bool useValue)
    {
        var run = mine[c];
        float bonus = goTo is BotMacro g && Same(Cands[c], g) ? P.NavBonus : 0f;
        // Enemies that do not reply: they keep their motion (idle buttons).
        float baseScore = bonus;
        int meDie = run.DeathAt;
        if (SeekCap && othersStamp[c] == planStamp) { meDie = othersDie[c]; baseScore = othersScore[c]; }
        else
        {
            for (int f = 1; f < foeCount; f++)
                Interact(run, others[f], ref meDie, out _, ref baseScore);
            othersStamp[c] = planStamp; othersDie[c] = meDie; othersScore[c] = baseScore;
        }
        float score, own = BotEval.Own(run, ctx) + run.Tinks * P.Tink;
        if (useValue && meDie == H) ValueMine(run);
        float advice = useValue && Advice != null && meDie == H && replyCount > 0 ? AdviceWeight * Advise(run) : 0f;
        bool killsSometimes = false, shotKills = false, encasesSometimes = false;
        if (replyCount == 0)
        {
            score = BotEval.Score(world, run, meDie, null, H, ctx) + baseScore;
        }
        else
        {
            float worst = float.PositiveInfinity, sum = 0f;
            bool cut = false;
            score = 0f;
            // The cut-off's terms once per candidate (BotParams.MaxPairScore is a computed property).
            float worstWeight = P.WorstWeight, maxPair = P.MaxPairScore, floor = best - P.Margin - advice;
            for (int k = 0; k < replyCount; k++)
            {
                int die = meDie, foeDie; float extra = baseScore, s;
                int at = c * ReplyCount + k;
                if (SeekCap && pairStamp[at] == planStamp) { die = pairDie[at]; foeDie = pairFoeDie[at]; extra = pairExtra[at]; s = pairScore[at]; myShotKilled = pairShotKilled[at]; myShotEncased = pairShotEncased[at]; }
                else
                {
                    Interact(run, theirs[k], ref die, out foeDie, ref extra);
                    s = pairScore[at] = BotEval.Score(world, run, die, theirs[k], foeDie, ctx, own);
                    pairStamp[at] = planStamp; pairDie[at] = die; pairFoeDie[at] = foeDie; pairExtra[at] = extra; pairShotKilled[at] = myShotKilled; pairShotEncased[at] = myShotEncased;
                }
                if (foeDie < H && foeDie <= die) { killsSometimes = true; shotKills |= myShotKilled; }
                // A prism shot that encases the enemy is not an arrow given away.
                encasesSometimes |= myShotEncased;
                if (die < H) DeathReplies[c]++;
                // The learned value only where BotEval has no death or kill (those stay exact).
                if (useValue && die >= H && foeDie >= H) s = leafWeight * leafScale * ValuePair(run, theirs[k], k) + (1f - leafWeight) * s;
                s += extra;
                sum += s;
                if (s < worst) worst = s;
                // Alpha cut-off: even if every remaining reply scored the maximum, the move
                // stays out of the pick pool (best - Margin); its bound is its score.
                float bound = worstWeight * worst + (1f - worstWeight) * (sum + (replyCount - k - 1) * maxPair) / replyCount;
                if (bound < floor) { cut = true; score = bound; break; }
            }
            if (!cut) score = worstWeight * worst + (1f - worstWeight) * sum / replyCount;
        }
        score += advice;
        // A shot into a teammate (AddAlly): P.AllyHitFrac of the bot's own death (1.0 before 13/12: a
        // teammate in the line made the whole team passive; see BotParams.AllyHitFrac).
        if (run.AllyHitAt < H) score += P.Death * P.AllyHitFrac;
        if (run.Across && killsSometimes) score += P.Across;
        // A shot that kills in no reply is an arrow given away (the enemy can pick it up).
        if (run.ShotAt >= 0 && !killsSometimes && !encasesSometimes) score -= P.WastedShot * (1f - Drags);
        // Into a wall right in front of the bot (docs/bot.md, "Wall shots (10/12)"): unless
        // the shot itself kills in some reply (killsSometimes also counts the enemy dying of
        // arrows already flying, which let a wall shot go free).
        if (run.WallShot && P.WallShot > 0f && !shotKills && !Legacy && !Recoverable(run)) score -= P.WallShot;
        return score;
    }

    const float DragsKill = 2f;
    internal const float OutsideTopK = -1e9f;
    readonly int[] topOrder = new int[MaxCand];
    readonly bool[] inTop = new bool[MaxCand];

    /// <summary>The value network on the ValueTopK candidates BotEval ranked best (and the running
    /// macro, so KeepRunning can keep it): they are scored again with it. Every other candidate
    /// stays searched (its DeathReplies hold) but scores <see cref="OutsideTopK"/>, below any
    /// rescored move: it never enters the pick (its score is on BotEval's scale, not the network's).</summary>
    void RescoreTopK(BotMacro? goTo, int replyCount)
    {
        int n = 0;
        for (int c = 0; c < CandCount; c++) if (Searched[c]) topOrder[n++] = c;
        // Insertion sort, best first; ties keep the candidate order.
        for (int i = 1; i < n; i++)
        {
            int v = topOrder[i], j = i - 1;
            while (j >= 0 && Score[topOrder[j]] < Score[v]) { topOrder[j + 1] = topOrder[j]; j--; }
            topOrder[j + 1] = v;
        }
        Array.Clear(inTop);
        for (int i = 0; i < n && i < ValueTopK; i++) inTop[topOrder[i]] = true;
        if (CandCount > 0 && CandOffset[0] > 0 && Searched[0]) inTop[0] = true;
        float best = float.NegativeInfinity;
        for (int c = 0; c < CandCount; c++)
        {
            if (!inTop[c]) { if (Searched[c]) Score[c] = OutsideTopK; continue; }
            DeathReplies[c] = 0;
            Score[c] = ScoreCandidate(c, goTo, replyCount, best, true);
            if (Score[c] > best) best = Score[c];
        }
    }

    /// <summary>Kill chances of <paramref name="moves"/> (Bot.Arena's network analysis features;
    /// the mod never calls it): from the state set by Begin/AddFoe/AddArrow, each move's run
    /// against the nearest enemy's replies: it kills in some reply, in every reply, and the
    /// earliest frame the bot dies over the replies (H: never). Without an enemy: no kill, deaths
    /// by the flying arrows only. Reuses Run's buffers (Run simulates them anew).</summary>
    internal void KillChances(BotMacro[] moves, bool prevJump, bool prevDodge, bool[] killsSome, bool[] killsAll, int[] worstDeath)
    {
        int replyCount = foeCount > 0 ? Replies.Length : 0;
        foeFirstShot = null; sharedFor = 0; planStamp++;
        for (int k = 0; k < replyCount; k++)
            Simulate(foeStart[0], false, false, Replies[k], 0, theirs[k], false, 0);
        float unused = 0f;
        for (int c = 0; c < moves.Length && c < MaxCand; c++)
        {
            var run = mine[c];
            myFirstShot = null;
            Simulate(meStart, prevJump, prevDodge, moves[c], 0, run, true);
            bool some = false, all = replyCount > 0;
            int worst = run.DeathAt;
            for (int k = 0; k < replyCount; k++)
            {
                int die = run.DeathAt;
                Interact(run, theirs[k], ref die, out int foeDie, ref unused);
                bool kill = foeDie < H && foeDie <= die;
                some |= kill; all &= kill;
                if (die < worst) worst = die;
            }
            killsSome[c] = some; killsAll[c] = all; worstDeath[c] = worst;
        }
    }

    internal BotRun RunOf(int c) => mine[c];

    /// <summary>Per plan: buffers, the flying arrows' leaf entries (frame H - 1), layout 2's lit
    /// bombs and bramble patches at that frame, no enemy accumulator yet.</summary>
    void ValueBegin(int replyCount)
    {
        int hidden = leaf!.Hidden;
        if (valueAcc.Length != hidden || valueAct.Length == 0 || valueAct[0].Length != leaf.Net.Inputs)
        {
            valueMeKept = new float[2 * MaxCand * hidden]; valueAccMe = new float[hidden]; valueAccFoe = new float[MaxCand * hidden]; valueAcc = new float[hidden]; valueOn = new int[hidden];
            valueAct = leaf.Net.NewActivations();
        }
        Array.Clear(valueFoeReady);
        valueArrowCount = 0; valueBombCount = 0; valueBrambleCount = 0; ValueArchers = 0; ValuePairs = 0; ValueInputs = 0;
        valueMeReady = false; valueLastFoe = -1; valueMeCount = 0;
        bool v2 = leaf.Layout.V2;
        for (int k = 0; k < arrowCount; k++)
        {
            uint bit = 1u << k;
            if ((arrowAliveAt[H - 1] & bit) == 0) continue;
            var at = arrowPos[k * H + H - 1];
            int fuse = -1;
            if (v2) for (int j = 0; j < blastCount; j++) if (blastArrow[j] == k) fuse = blastFrame[j] - (H - 1);
            valueArrows[valueArrowCount++] = new ValueArrow { Pos = at, Vel = (arrowAliveAt[H - 2] & bit) != 0 ? at - arrowPos[k * H + H - 2] : default, HurtsMe = (arrowHurtsMe & bit) != 0, HurtsFoe = (arrowHurtsFoe[0] & bit) != 0,
                Kind = arrowKind[k], Fuse = fuse };
        }
        if (!v2) return;
        // A bomb still flying at the horizon is where it flies (as Bot.Arena's positions), else where it blasts.
        for (int j = 0; j < blastCount; j++)
        {
            if (blastFrame[j] < H - 1) continue;
            int k = blastArrow[j];
            var at = k >= 0 && (arrowAliveAt[H - 1] & (1u << k)) != 0 ? arrowPos[k * H + H - 1] : blastCentre[j];
            valueBombs[valueBombCount++] = new ValueHazard { Pos = at, Frames = blastFrame[j] - (H - 1) };
        }
        for (int j = 0; j < brambleCount; j++)
            valueBrambles[valueBrambleCount++] = new ValueHazard { Pos = brambleCentre[j], Frames = Math.Max(0, brambleFrom[j] - (H - 1)) };
    }

    /// <summary>The kind of the archer's next arrow at the horizon: the one it starts with (a run
    /// that shot keeps the kind: specials come in groups and are shot first).</summary>
    static ArrowKind NextKindAtEnd(in SimArcher end, ArrowKind start) => end.Arrows > 0 ? start : ArrowKind.Normal;

    void ValueMine(BotRun run)
    {
        ValueMineBlock(run);
        if (!SharesScores) return;
        int hidden = leaf!.Hidden;
        for (valueMeId = 0; valueMeId < valueMeCount; valueMeId++) if (SameBits(valueAccMe, valueMeKept.AsSpan(valueMeId * hidden, hidden))) return;
        Array.Copy(valueAccMe, 0, valueMeKept, valueMeCount++ * hidden, hidden);
    }

    /// <summary>My archer's block through the first layer, once per candidate (the accumulator split).</summary>
    void ValueMineBlock(BotRun run)
    {
        var p = run.End.Pos;
        bool has = NearestPickup(p, out var at);
        var layout = leaf!.Layout;
        ValueFeatures.Archer(valueIn, world, run.End, H - 1, has, at, layout.V2, NextKindAtEnd(run.End, meShotRaw));
        ValueArchers++;
        if (ValueIncremental && valueMeReady) { ValueInputs += leaf.Update(valueIn, valuePrevMe, layout.ArcherSize, 0, valueAccMe, 0); return; }
        leaf.Bias(valueAccMe);
        leaf.Block(valueIn, layout.ArcherSize, 0, valueAccMe, 0);
        ValueInputs += NonZero(valueIn, layout.ArcherSize);
        if (ValueIncremental) { Array.Copy(valueIn, valuePrevMe, layout.ArcherSize); valueMeReady = true; }
    }

    static int NonZero(float[] x, int count) { int n = 0; for (int i = 0; i < count; i++) if (x[i] != 0f) n++; return n; }

    /// <summary>A run's shot as a flying arrow at the horizon's last frame.</summary>
    ValueArrow ShotArrow(BotRun run, bool hurtsMe, bool hurtsFoe) => new()
    {
        Pos = run.Shot[H - 1], Vel = run.Shot[H - 1] - run.Shot[H - 2], HurtsMe = hurtsMe, HurtsFoe = hurtsFoe,
        Kind = run.ValueKind, Fuse = run.ShotBlast != BlastKind.None ? run.ShotAt + BotBlast.BombFuse - (H - 1) : -1,
    };

    /// <summary>The network's value in [-1, 1] of my run against reply <paramref name="k"/>: the
    /// enemy's block once per reply (cached), the pair block (relative position, lines of fire,
    /// the arrows flying at the horizon: those already flying and both shots; layout 2: the lit
    /// bombs and bramble patches, both shots' among them) per pair.</summary>
    float ValuePair(BotRun me, BotRun foe, int k)
    {
        var v = leaf!;
        var layout = v.Layout;
        int hidden = v.Hidden;
        int foeAt = k * hidden;
        var accFoe = valueAccFoe;
        if (!valueFoeReady[k])
        {
            bool has = NearestPickup(foe.End.Pos, out var at);
            ValueFeatures.Archer(valueIn, world, foe.End, H - 1, has, at, layout.V2, NextKindAtEnd(foe.End, foeShotRaw[0]));
            ValueArchers++;
            if (ValueIncremental && valueLastFoe >= 0)
            {
                // From the last reply's accumulator (valuePrevFoe holds its inputs).
                Array.Copy(accFoe, valueLastFoe * hidden, accFoe, foeAt, hidden);
                ValueInputs += v.Update(valueIn, valuePrevFoe, layout.ArcherSize, layout.ArcherSize, accFoe, foeAt);
            }
            else
            {
                Array.Clear(accFoe, foeAt, hidden);
                v.Block(valueIn, layout.ArcherSize, layout.ArcherSize, accFoe, foeAt);
                ValueInputs += NonZero(valueIn, layout.ArcherSize);
                if (ValueIncremental) Array.Copy(valueIn, valuePrevFoe, layout.ArcherSize);
            }
            valueLastFoe = k;
            valueFoeReady[k] = true; valueFoeId[k] = k;
            if (SharesScores)
                for (int j = 0; j < MaxCand; j++)
                    if (j != k && valueFoeReady[j] && SameBits(accFoe.AsSpan(j * hidden, hidden), accFoe.AsSpan(foeAt, hidden))) { valueFoeId[k] = valueFoeId[j]; break; }
        }
        int n = valueArrowCount;
        ValuePairs++;
        if (me.ShotAt >= 0 && me.ShotAlive[H - 1]) valueArrows[n++] = ShotArrow(me, H - 1 - me.ShotAt >= OwnShotSafeFrames, true);
        if (foe.ShotAt >= 0 && foe.ShotAlive[H - 1]) valueArrows[n++] = ShotArrow(foe, true, H - 1 - foe.ShotAt >= OwnShotSafeFrames);
        int nb = valueBombCount, nr = valueBrambleCount;
        if (layout.V2)
        {
            // Both shots' bombs (lit, not yet gone off) and bramble patches.
            if (me.ShotAt >= 0 && me.ShotBlast != BlastKind.None && me.BlastAt >= H - 1) valueBombs[nb++] = new ValueHazard { Pos = me.ShotAlive[H - 1] ? me.Shot[H - 1] : me.BlastCentre, Frames = me.BlastAt - (H - 1) };
            if (foe.ShotAt >= 0 && foe.ShotBlast != BlastKind.None && foe.BlastAt >= H - 1) valueBombs[nb++] = new ValueHazard { Pos = foe.ShotAlive[H - 1] ? foe.Shot[H - 1] : foe.BlastCentre, Frames = foe.BlastAt - (H - 1) };
            if (me.BrambleAt < H) valueBrambles[nr++] = new ValueHazard { Pos = me.BrambleCentre, Frames = Math.Max(0, me.BrambleAt - (H - 1)) };
            if (foe.BrambleAt < H) valueBrambles[nr++] = new ValueHazard { Pos = foe.BrambleCentre, Frames = Math.Max(0, foe.BrambleAt - (H - 1)) };
        }
        var pair = valuePair;
        ValueFeatures.Pair(pair, world, me.End, foe.End, valueArrows.AsSpan(0, n), valueBombs.AsSpan(0, nb), valueBrambles.AsSpan(0, nr), layout.V2);
        if (ValueUnsplit)
        {
            // The whole vector through the first layer every pair (Bot.Arena measures the split's gain).
            Span<float> x = stackalloc float[layout.Size];
            bool hm = NearestPickup(me.End.Pos, out var am), hf = NearestPickup(foe.End.Pos, out var af);
            ValueFeatures.Archer(x, world, me.End, H - 1, hm, am, layout.V2, NextKindAtEnd(me.End, meShotRaw));
            ValueFeatures.Archer(x.Slice(layout.ArcherSize), world, foe.End, H - 1, hf, af, layout.V2, NextKindAtEnd(foe.End, foeShotRaw[0]));
            pair.AsSpan(0, layout.PairSize).CopyTo(x.Slice(2 * layout.ArcherSize));
            return v.Full(x, valueAct);
        }
        int who = valueMeId * MaxCand + valueFoeId[k], slot = 0;
        if (SharesScores)
        {
            // The first arrow of the pair (either shot, most often) tells apart the pairs of the same two archers.
            int arrow = 10 + (layout.V2 ? ValueFeatures.PairHazards : 0) + 1;
            slot = (int)((uint)((who * 31 + BitConverter.SingleToInt32Bits(pair[arrow])) * 31 + BitConverter.SingleToInt32Bits(pair[arrow + 1])) * 2654435769u >> 25);
            if (scoreStamp[slot] == planStamp && scoreWho[slot] == who && SameBits(pair.AsSpan(0, layout.PairSize), scorePair.AsSpan(slot * ValueFeatures.PairSize2, layout.PairSize))) return scoreValue[slot];
        }
        float[] acc = valueAcc, accMe = valueAccMe;
        v.Sum(accMe, accFoe, foeAt, acc);
        v.Block(pair, layout.PairSize, 2 * layout.ArcherSize, acc, 0);
        float value = v.Finish(acc, valueAct, valueOn);
        if (SharesScores)
        {
            scoreStamp[slot] = planStamp; scoreWho[slot] = who; scoreValue[slot] = value;
            Array.Copy(pair, 0, scorePair, slot * ValueFeatures.PairSize2, layout.PairSize);
        }
        return value;
    }

    /// <summary>A shot cannot hit its own archer for this many frames (the game's arrow leaves the body; Bot.Arena's OwnerSafeFrames).</summary>
    const int OwnShotSafeFrames = 10;

    /// <summary>A wall shot whose arrow the bot can pick up again soon (WallShotReachSteps from
    /// where it shot) while it keeps another arrow (none left at the horizon: it is disarmed until then).</summary>
    bool Recoverable(BotRun run)
    {
        if (Paths == null || run.Arrows == 0) return false;
        int steps = Paths.StepsTo(run.Pos[run.ShotAt], run.WallAt, WallShotReachSteps, out int visited);
        Nodes += visited / PairFramesPerNode + 1;
        return steps >= 0;
    }

    /// <summary>Over the enemy by this much, the bot needs no way up (BotParams.Hole).</summary>
    const float AbovePx = 16f;
    readonly float[] holes = new float[BotWorld.W];

    /// <summary>Off the ground and faster sideways than any run or jump: a hyperdash's speed.</summary>
    static bool InHyper(in SimArcher a) => !a.OnGround && !a.Dodging && Math.Abs(a.Speed.X) > BotEval.HyperPx;

    /// <summary>The direction (of eight) nearest to a right angle with <paramref name="v"/>.</summary>
    static (int dx, int dy) AcrossOf(Vector2 v) =>
        // Steeper than 22.5 degrees off sideways: along a diagonal, the other diagonal is across.
        Math.Abs(v.Y) > 0.41421357f * Math.Abs(v.X) ? (v.X > 0f) == (v.Y > 0f) ? (1, -1) : (1, 1) : (0, -1);

    /// <summary>Two arrows over one frame (from, to) come within Arrow's otherArrowHitbox of each other, head on. The game
    /// moves one, tests, moves the other, tests.</summary>
    static bool ArrowsMeet(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1)
    {
        float ax = BotWorld.Delta(a1.X - a0.X, BotWorld.Width), ay = BotWorld.Delta(a1.Y - a0.Y, BotWorld.Height);
        float bx = BotWorld.Delta(b1.X - b0.X, BotWorld.Width), by = BotWorld.Delta(b1.Y - b0.Y, BotWorld.Height);
        if (ax * bx + ay * by > -0.4f) return false;
        return Near(a1, b1) || Near(a1, b0) || Near(a0, b1);
        static bool Near(Vector2 p, Vector2 q) => Math.Abs(BotWorld.Delta(p.X - q.X, BotWorld.Width)) < 3f && Math.Abs(BotWorld.Delta(p.Y - q.Y, BotWorld.Height)) < 3f;
    }

    static bool Same(BotMacro a, BotMacro b) => a.What == b.What && a.Dx == b.Dx && a.Dy == b.Dy && a.K == b.K;

    /// <summary>BotParams.NoJump: this move presses JUMP for a jump. The drop does too, but where a jump-through lets the archer fall.</summary>
    bool Jumps(BotMacro m) => m.What switch
    {
        BotMacro.Kind.JumpHeld or BotMacro.Kind.Hop or BotMacro.Kind.Hyper or BotMacro.Kind.HyperLong or BotMacro.Kind.JumpDodge or BotMacro.Kind.WallJump or BotMacro.Kind.WallHyper => true,
        BotMacro.Kind.Drop => !(meStart.OnGround && world.OnThru(meStart.Pos.X - 4f, meStart.Pos.X + 4f, meStart.Pos.Y + 8f) && !world.SolidBox(meStart.Pos.X - 4f, meStart.Pos.Y - 3f, meStart.Pos.X + 4f, meStart.Pos.Y + 11f)),
        _ => false,
    };

    /// <summary>A dodge becomes a hyperdash within this many frames, or it is none (BotParams.NoPlainDodge).</summary>
    internal const int HyperWithin = 12;

    /// <summary>BotParams.HyperOnly: the moves a bot that only hyperdashes may start from where it stands.</summary>
    bool Allowed(BotMacro m)
    {
        if (P.NoJump >= 1f && Jumps(m)) return false;
        if (P.HyperOnly < 1f) return true;
        // Any other dodge is kept for a miracle grab: only while an arrow that can hurt it flies.
        if (arrowHurtsMe == 0 && (m.What is BotMacro.Kind.Dodge or BotMacro.Kind.DodgeChain or BotMacro.Kind.JumpDodge)) return false;
        if (!meStart.OnGround) return true;
        if (m.What is BotMacro.Kind.JumpHeld or BotMacro.Kind.Hop or BotMacro.Kind.JumpDodge or BotMacro.Kind.WallJump) return false;
        return meStart.DodgeCooldown || meStart.Dodging || !(m.What is BotMacro.Kind.Idle or BotMacro.Kind.Walk);
    }

    void AddCand(BotMacro m, int offset)
    {
        if (CandCount >= MaxCand || (offset == 0 && !Allowed(m))) return;
        // The same macro with the same offset is the same run: a second copy would simulate the same
        // 30 frames and score the same. The running macro and the navigation's step are added on top
        // of the fixed list, so this fires when they repeat one of it (provably identical, so the
        // plan and every result stay exactly the same).
        for (int i = 0; i < CandCount; i++)
            if (CandOffset[i] == offset && Same(Cands[i], m)) return;
        Cands[CandCount] = m; CandOffset[CandCount] = offset; CandCount++;
    }

    /// <summary>Kills between the bot's run and one enemy's run, frame by frame: shots (only if
    /// released before the shooter died), stomps. Returns the frames each dies (H = alive).</summary>
    void Interact(BotRun mine, BotRun foe, ref int meDie, out int foeDie, ref float score)
    {
        foeDie = foe.DeathAt; myShotKilled = false; myShotEncased = false;
        // Shots only over the frames they fly (a shot released after its archer died never
        // leaves); stomps over every frame both live, most frames stopping at the 8 px test.
        int myFrom = mine.ShotAt >= 0 && mine.ShotAt < meDie ? mine.ShotAt : H, myTo = myFrom < H ? mine.ShotEnd : 0;
        int foeFrom = foe.ShotAt >= 0 && foe.ShotAt < foeDie ? foe.ShotAt : H, foeTo = foeFrom < H ? foe.ShotEnd : 0;
        Vector2[] myShot = mine.Shot, foeShot = foe.Shot;
        bool[] myAlive = mine.ShotAlive, foeAlive = foe.ShotAlive;
        // A seeking shot (bolt, feather) turns toward where the other archer of this pair goes.
        if (myFrom < H && OwnShotsSeek && Seeks(mine.ShotKind) && Nodes <= NodeBudget) { myTo = SeekingShot(mine, foe, pairShotMine, pairAliveMine); myShot = pairShotMine; myAlive = pairAliveMine; }
        // Past the node budget (the candidates always scored, the top-K rescoring) the shot keeps
        // its path seeking the bot's start (its run's), as before.
        if (foeFrom < H && Seeks(foe.ShotKind) && Nodes <= NodeBudget) { foeTo = SeekingShot(foe, mine, pairShotFoe, pairAliveFoe); foeShot = pairShotFoe; foeAlive = pairAliveFoe; }
        // Stomps need the bodies within 8 px across at the same frame: not when the runs' x
        // ranges (wrapped) stay 8 px apart; then only the shots' frames matter.
        bool stomps = XRangesMeet(mine, foe);
        int from = stomps ? 0 : Math.Min(myFrom, foeFrom), to = stomps ? H : Math.Max(myTo, foeTo);
        // A shot caught by a dodging archer leaves flight (counted once, harmless afterwards).
        bool myShotGone = false, foeShotGone = false;
        int t = from;
        // The runs' arrays in locals and BotSim.ArrowCaught / ArrowHits / Stomps inline (calls and
        // field loads cost most in the browser's interpreter).
        Vector2[] myPos = mine.Pos, foePos = foe.Pos;
        bool[] myDodging = mine.Dodging, foeDodging = foe.Dodging;
        const float HalfW = BotWorld.Width / 2f, HalfH = BotWorld.Height / 2f;
        bool ended = false, tinks = P.Tink > 0f && myFrom < H && foeFrom < H;
        // Only the frames where something can happen are visited, in order
        // (NearFrames: a shot in flight within reach of the other body, the bodies within 8 px
        // across for stomps); every other frame of the loop below changed nothing. meDie and
        // foeDie only move at a death, which ends the loop: the frames run up to `end`, and `t`
        // ends where the frame-by-frame loop ended (the same pair frames counted).
        int end = Math.Min(to, Math.Min(meDie, foeDie));
        uint visit = 0;
        if (myFrom < H) visit |= NearFrames(myShot, foePos, false) & FrameBits(myFrom, myTo);
        if (foeFrom < H) visit |= NearFrames(foeShot, myPos, false) & FrameBits(foeFrom, foeTo);
        if (stomps) visit |= NearFrames(myPos, foePos, true);
        if (tinks) for (int f = Math.Max(myFrom, foeFrom) + 1; f < end; f++) if (myAlive[f] && foeAlive[f] && ArrowsMeet(myShot[f - 1], myShot[f], foeShot[f - 1], foeShot[f])) visit |= 1u << f;
        visit &= FrameBits(from, end);
        for (; visit != 0; visit &= visit - 1)
        {
            t = System.Numerics.BitOperations.TrailingZeroCount(visit);
            // The two shots meet: both fall.
            if (tinks && t > myFrom && t > foeFrom && !myShotGone && !foeShotGone && myAlive[t] && foeAlive[t] && ArrowsMeet(myShot[t - 1], myShot[t], foeShot[t - 1], foeShot[t])) { myShotGone = foeShotGone = true; score += P.Tink; }
            if (t >= myFrom && t < myTo && !myShotGone && myAlive[t] && !foe.Frozen(t))
            {
                float bx = foePos[t].X, by = foePos[t].Y, sx = myShot[t].X - bx;
                if (sx > HalfW) sx -= BotWorld.Width; else if (sx < -HalfW) sx += BotWorld.Width;
                if (foeDodging[t])
                {
                    float sy = myShot[t].Y - by;
                    if (sy > HalfH) sy -= BotWorld.Height; else if (sy < -HalfH) sy += BotWorld.Height;
                    if (Math.Abs(sx) <= 7f && Math.Abs(sy) <= 9f) myShotGone = true;
                }
                else
                {
                    bool duck = foe.Ducking[t];
                    float sy = myShot[t].Y - (by + (duck ? 5f : 1f));
                    if (sy > HalfH) sy -= BotWorld.Height; else if (sy < -HalfH) sy += BotWorld.Height;
                    // A prism encases (BotRun.FrozenFrom): neither a kill nor a death in the pair.
                    if (Math.Abs(sx) <= 5f && Math.Abs(sy) <= (duck ? 4f : 8f)) { if (mine.ShotKind == ArrowKind.Prism && !PrismKills) myShotGone = myShotEncased = true; else { foeDie = t; myShotKilled = true; } }
                }
            }
            if (t < foeDie && t >= foeFrom && t < foeTo && !foeShotGone && foeAlive[t] && !mine.Frozen(t))
            {
                float bx = myPos[t].X, by = myPos[t].Y, sx = foeShot[t].X - bx;
                if (sx > HalfW) sx -= BotWorld.Width; else if (sx < -HalfW) sx += BotWorld.Width;
                if (myDodging[t])
                {
                    float sy = foeShot[t].Y - by;
                    if (sy > HalfH) sy -= BotWorld.Height; else if (sy < -HalfH) sy += BotWorld.Height;
                    if (Math.Abs(sx) <= 7f && Math.Abs(sy) <= 9f) { score += P.CatchBonus; foeShotGone = true; }
                }
                else
                {
                    bool duck = mine.Ducking[t];
                    float sy = foeShot[t].Y - (by + (duck ? 5f : 1f));
                    if (sy > HalfH) sy -= BotWorld.Height; else if (sy < -HalfH) sy += BotWorld.Height;
                    if (Math.Abs(sx) <= 5f && Math.Abs(sy) <= (duck ? 4f : 8f)) { if (foe.ShotKind == ArrowKind.Prism && !PrismKills) foeShotGone = true; else meDie = t; }
                }
            }
            // A death ends the pair (a stomp needs both alive; the bot's hit is checked first, as before).
            if (meDie == t || foeDie == t) { t++; ended = true; break; }
            // Stomps need the bodies within 8 px across (wrap: 312 px apart is 8).
            if (!stomps || mine.Frozen(t) || foe.Frozen(t)) continue;
            float mx = myPos[t].X, fx = foePos[t].X, adx = Math.Abs(mx - fx);
            if (adx < 8f || adx > BotWorld.Width - 8f)
            {
                float myVy = mine.Vy[t], foeVy = foe.Vy[t], my = myPos[t].Y, fy = foePos[t].Y;
                if (BotSim.Stomps(mx, my, myVy, fx, fy, foeVy)) { foeDie = t; ended = true; break; }
                if (BotSim.Stomps(fx, fy, foeVy, mx, my, myVy)) { meDie = t; ended = true; break; }
            }
        }
        if (!ended) t = Math.Max(from, end);
        if (ModelsBlasts) ShotBlasts(mine, foe, ref meDie, ref foeDie, myShotGone, foeShotGone);
        if (mine.BrambleAt < H || foe.BrambleAt < H) ShotBrambles(mine, foe, ref meDie, ref foeDie, myShotGone, foeShotGone);
        if (foe.ShotKind == ArrowKind.Trigger) ShotTriggers(mine, foe, ref meDie, ref foeDie, foeShotGone);
        pairFrames += Math.Max(1, t - from);
        if (Legacy) { Nodes += H; pairFrames = 0; }
        Nodes += pairFrames / PairFramesPerNode; pairFrames %= PairFramesPerNode;
    }

    /// <summary>Frames <paramref name="lo"/>..<paramref name="hi"/> - 1 of the horizon as bits (none when empty).</summary>
    static uint FrameBits(int lo, int hi)
    {
        if (lo < 0) lo = 0;
        if (hi > H) hi = H;
        return lo < hi ? (uint)((1ul << hi) - (1ul << lo)) : 0u;
    }

    const float NearW = BotWorld.Width, NearH = BotWorld.Height;
    static readonly Vector256<float> NearSize = Vector256.Create(NearW, NearH, NearW, NearH, NearW, NearH, NearW, NearH);
    static readonly Vector256<float> NearHalf = NearSize * 0.5f;
    /// <summary>Interact's reach a frame: a shot within 7 px across (the widest test, a dodge's catch:
    /// the same wrapped difference as Interact's) and 14 px up or down (every test's band, -9..13
    /// from the body, whichever way the difference wraps).</summary>
    static readonly Vector256<float> NearShot = Vector256.Create(7f, 14f, 7f, 14f, 7f, 14f, 7f, 14f);

    /// <summary>The frames (bit t) where <paramref name="a"/> comes within Interact's reach of
    /// <paramref name="b"/>: with <paramref name="stomp"/> the bodies within 8 px across (Interact's
    /// own test: |dx| &lt; 8 or &gt; Width - 8), else a shot at <paramref name="a"/> near the body at
    /// <paramref name="b"/> (NearShot). Four frames a step: Vector2 is (X, Y) in memory.</summary>
    static uint NearFrames(Vector2[] a, Vector2[] b, bool stomp)
    {
        ref float ar = ref Unsafe.As<Vector2, float>(ref a[0]), br = ref Unsafe.As<Vector2, float>(ref b[0]);
        uint bits = 0;
        int t = 0;
        if (Vector256.IsHardwareAccelerated)
            for (; t + 4 <= H; t += 4)
            {
                var d = Vector256.LoadUnsafe(ref ar, (nuint)(2 * t)) - Vector256.LoadUnsafe(ref br, (nuint)(2 * t));
                uint m;
                if (stomp)
                {
                    var ad = Vector256.Abs(d);
                    m = (Vector256.LessThan(ad, Vector256.Create(8f)) | Vector256.GreaterThan(ad, Vector256.Create(NearW - 8f))).ExtractMostSignificantBits();
                    m &= 0x55u; // the X lanes
                }
                else
                {
                    d = Vector256.ConditionalSelect(Vector256.GreaterThan(d, NearHalf), d - NearSize,
                        Vector256.ConditionalSelect(Vector256.LessThan(d, -NearHalf), d + NearSize, d));
                    m = Vector256.LessThanOrEqual(Vector256.Abs(d), NearShot).ExtractMostSignificantBits();
                    m &= m >> 1; // X and Y both near
                }
                bits |= ((m & 1u) | ((m >> 1) & 2u) | ((m >> 2) & 4u) | ((m >> 3) & 8u)) << t;
            }
        else if (Vector128.IsHardwareAccelerated)
        {
            // The browser: two frames a step.
            Vector128<float> size = Vector128.Create(NearW, NearH, NearW, NearH), half = Vector128.Create(NearW / 2f, NearH / 2f, NearW / 2f, NearH / 2f), reach = Vector128.Create(7f, 14f, 7f, 14f);
            Vector128<float> eight = Vector128.Create(8f), across = Vector128.Create(NearW - 8f);
            for (; t + 2 <= H; t += 2)
            {
                var d = Vector128.Abs(Vector128.LoadUnsafe(ref ar, (nuint)(2 * t)) - Vector128.LoadUnsafe(ref br, (nuint)(2 * t)));
                uint m;
                if (stomp) m = (Vector128.LessThan(d, eight) | Vector128.GreaterThan(d, across)).ExtractMostSignificantBits();
                else
                {
                    // |d| wrapped: past half the arena, what is left of it.
                    d = Vector128.ConditionalSelect(Vector128.GreaterThan(d, half), Vector128.Abs(d - size), d);
                    m = Vector128.LessThanOrEqual(d, reach).ExtractMostSignificantBits();
                    m &= m >> 1;
                }
                bits |= ((m & 1u) | ((m >> 1) & 2u)) << t;
            }
        }
        for (; t < H; t++)
        {
            float dx = a[t].X - b[t].X;
            bool near;
            if (stomp) { float adx = Math.Abs(dx); near = adx < 8f || adx > BotWorld.Width - 8f; }
            else
            {
                float dy = a[t].Y - b[t].Y;
                if (dx > BotWorld.Width / 2f) dx -= BotWorld.Width; else if (dx < -BotWorld.Width / 2f) dx += BotWorld.Width;
                if (dy > BotWorld.Height / 2f) dy -= BotWorld.Height; else if (dy < -BotWorld.Height / 2f) dy += BotWorld.Height;
                near = Math.Abs(dx) <= 7f && Math.Abs(dy) <= 14f;
            }
            if (near) bits |= 1u << t;
        }
        return bits;
    }

    /// <summary>A seeking shot of <paramref name="shooter"/>'s run flown again toward
    /// <paramref name="target"/>'s archer frame by frame (where it is after its move, as the arena
    /// flies arrows after the archers), into <paramref name="into"/>/<paramref name="alive"/> from
    /// the shot's frame on; it ends where its archer caught it back. Returns the frame after its
    /// last frame in flight (BotRun.ShotEnd's meaning).</summary>
    internal int SeekingShot(BotRun shooter, BotRun target, Vector2[] into, bool[] alive)
    {
        int at = shooter.ShotAt, last = Math.Min(H, shooter.ShotCaughtAt);
        int n = last > at + 1 ? last - at - 1 : 0;
        int flew = SharesFlights ? Track(shooter, target.Pos.AsSpan(at + 1, n), into.AsSpan(at + 1, n))
            : BotSpecials.Track(world, shooter.ShotKind, shooter.ShotFrom, shooter.ShotSpeed0, 25f, 0, FirstTurn(shooter.ShotKind), target.Pos.AsSpan(at + 1, n), into.AsSpan(at + 1, n), at + 1);
        pairFrames += flew + 1;
        into[at] = shooter.ShotFrom; alive[at] = false;
        for (int t = at + 1; t < H; t++)
        {
            bool flying = t - at - 1 < flew;
            if (!flying) into[t] = t > at + 1 ? into[t - 1] : shooter.ShotFrom;
            alive[t] = flying;
        }
        return at + 1 + flew;
    }

    /// <summary>BotSpecials.Track of a run's shot, its way until <paramref name="track"/>'s archer turns it flown once for every run it meets.</summary>
    int Track(BotRun shooter, ReadOnlySpan<Vector2> track, Span<Vector2> into)
    {
        var kind = shooter.ShotKind; var way = shooter.Way ??= new Flight[H + 1];
        if (shooter.WayTo < 0)
        {
            way[0] = new Flight { Pos = shooter.ShotFrom, Speed = shooter.ShotSpeed0, Counter = 25f, TurnCd = FirstTurn(kind) };
            shooter.WayTo = 0; shooter.WayEnd = H;
        }
        int keep = world.T, first = shooter.ShotAt + 1, flew = 0; bool common = true; var own = default(Flight);
        for (; flew < track.Length; flew++)
        {
            if (common)
            {
                if (shooter.WayTo <= flew && shooter.WayEnd > flew)
                {
                    world.T = first + flew;
                    way[flew + 1] = way[flew];
                    if (Fly(kind, ref way[flew + 1], flew + 1, default)) shooter.WayTo = flew + 1; else shooter.WayEnd = flew;
                }
                if (!MayTurn(way[flew], kind, track[flew]))
                {
                    if (shooter.WayEnd == flew) break;
                    into[flew] = way[flew + 1].Pos;
                    continue;
                }
                own = way[flew];
            }
            world.T = first + flew;
            var self = track[flew];
            int mix = ((BitConverter.SingleToInt32Bits(self.X) * 31 + BitConverter.SingleToInt32Bits(self.Y)) * 31 + BitConverter.SingleToInt32Bits(own.Pos.X)) * 31 + BitConverter.SingleToInt32Bits(own.Pos.Y);
            ref var kept = ref shotFlown[(first + flew) * ShotWays + (mix * -1640531527 >>> 16) % ShotWays];
            long wanted = (long)planStamp << 16 | (long)(flew + 1) << 8 | (long)kind;
            if (kept.For != wanted || !Same(kept.Self, self) || !Same(kept.From, own))
            {
                kept.For = wanted; kept.Self = self; kept.From = kept.To = own;
                kept.Flies = Fly(kind, ref kept.To, flew + 1, track.Slice(flew, 1));
            }
            own = kept.To;
            if (!kept.Flies) break;
            into[flew] = own.Pos;
            if (common) common = shooter.WayEnd != flew && Same(own, way[flew + 1]);
        }
        world.T = keep;
        return flew;
    }

    bool Fly(ArrowKind kind, ref Flight f, int age, ReadOnlySpan<Vector2> targets) =>
        BotSpecials.Fly(world, kind, ref f.Pos, ref f.Speed, ref f.Counter, ref f.Bounces, ref f.Drill, age, targets, ref f.TurnCd);

    /// <summary>A reply's run (Bot.Arena's tests).</summary>
    internal BotRun ReplyOf(int k) => theirs[k];

    /// <summary>The shots' blasts between two runs (ModelsBlasts): the enemy's bomb kills the bot
    /// in reach when it goes off (unless the bot caught it); the bot's own kills the enemy
    /// (ScoresBlastKills, unless the enemy caught it). Each one's own blast is in its run.</summary>
    void ShotBlasts(BotRun mine, BotRun foe, ref int meDie, ref int foeDie, bool myShotGone, bool foeShotGone)
    {
        // A shot released before its archer died still goes off; a blast after the horizon only
        // matters to an archer alive at its end.
        if (foe.ShotBlast != BlastKind.None && !foeShotGone && foe.ShotAt >= 0 && foe.ShotAt < foeDie && (meDie == H || foe.BlastAt < meDie)
            && BlastCatches(foe.BlastCentre, foe.BlastAt, foe.ShotBlast == BlastKind.Super, mine))
            meDie = Math.Min(foe.BlastAt, H - 1);
        if (ScoresBlastKills && mine.ShotBlast != BlastKind.None && !myShotGone && mine.ShotAt >= 0 && mine.ShotAt < meDie && (foeDie == H || mine.BlastAt < foeDie)
            && BlastCatches(mine.BlastCentre, mine.BlastAt, mine.ShotBlast == BlastKind.Super, foe))
        { foeDie = Math.Min(mine.BlastAt, H - 1); myShotKilled = true; }
    }

    /// <summary>The shots' bramble patches between two runs (ModelsSpecials): the enemy's patch kills
    /// the bot when not dodging in it, the bot's kills the enemy (a shot caught never sticks). Each
    /// one's own patch is in its run.</summary>
    void ShotBrambles(BotRun mine, BotRun foe, ref int meDie, ref int foeDie, bool myShotGone, bool foeShotGone)
    {
        if (foe.BrambleAt < H && !foeShotGone && foe.ShotAt < foeDie)
            for (int t = foe.BrambleAt; t < meDie; t++)
            {
                pairFrames++;
                if (!mine.Dodging[t] && BotSpecials.InBrambles(foe.BrambleCentre, mine.Pos[t])) { meDie = t; break; }
            }
        if (mine.BrambleAt < H && !myShotGone && mine.ShotAt < meDie)
            for (int t = mine.BrambleAt; t < foeDie; t++)
            {
                pairFrames++;
                if (!foe.Dodging[t] && BotSpecials.InBrambles(mine.BrambleCentre, foe.Pos[t])) { foeDie = t; myShotKilled = true; break; }
            }
    }

    /// <summary>Patch <paramref name="j"/> (<see cref="AddBramble"/>) holds an archer at
    /// <paramref name="archer"/>: its centre in the diamond, or its body (8 × 14 from -4, -6) in the box.</summary>
    bool InBramble(int j, Vector2 archer)
    {
        if (brambleRadius[j] > 0f) return BotSpecials.InBrambles(brambleCentre[j], archer, brambleRadius[j]);
        float dx = BotWorld.Delta(archer.X - brambleCentre[j].X, BotWorld.Width), dy = BotWorld.Delta(archer.Y + 1f - brambleCentre[j].Y, BotWorld.Height);
        return Math.Abs(dx) < brambleHalf[j].X + 4f && Math.Abs(dy) < brambleHalf[j].Y + 7f;
    }

    /// <summary>A blast at <paramref name="centre"/>, frame <paramref name="at"/> (H or later: after
    /// the horizon, the archer getting away from it meanwhile), kills <paramref name="run"/>'s archer.</summary>
    bool BlastCatches(Vector2 centre, int at, bool super, BotRun run)
    {
        if (at >= H + LateBlastFrames) return false;
        // Out of reach by distance (a pair frame), else the corners' lines of sight (a node).
        int t = at < H ? at : H - 1;
        if (!BotBlast.Near(centre, run.Pos[t], super)) { pairFrames++; return false; }
        pairFrames += PairFramesPerNode;
        int keep = world.T; world.T = t;
        bool kills = at < H ? BotBlast.Kills(world, centre, run.Pos[at], super, run.Ducking[at])
            : BotBlast.KillsLate(world, centre, run.Pos[H - 1], super, run.Ducking[H - 1], at - (H - 1));
        world.T = keep;
        return kills;
    }

    /// <summary>The two runs' x ranges come within 8 px of each other (across the wrap too).</summary>
    static bool XRangesMeet(BotRun a, BotRun b)
    {
        if (a.MaxX - a.MinX >= BotWorld.Width - 16f || b.MaxX - b.MinX >= BotWorld.Width - 16f) return true;
        // Shift b by whole screens to the copy nearest to a's range.
        float shift = (float)Math.Round(((a.MinX + a.MaxX) - (b.MinX + b.MaxX)) / 2f / BotWorld.Width) * BotWorld.Width;
        for (int k = -1; k <= 1; k++)
        {
            float lo = b.MinX + shift + k * BotWorld.Width, hi = b.MaxX + shift + k * BotWorld.Width;
            if (lo < a.MaxX + 8f && hi > a.MinX - 8f) return true;
        }
        return false;
    }

    /// <summary>One candidate's run over the horizon: the archer, its shot (if any), deaths by
    /// already flying arrows, pickups. <paramref name="foe"/> is the enemy's slot (arrows it can be hurt by).</summary>
    void Simulate(SimArcher a, bool prevJump, bool prevDodge, BotMacro m, int offset, BotRun run, bool isMe, int foe = 0)
    {
        // Shots differ by their aim alone: the first one's archer serves the others, only their arrow is flown (not with
        // brambles: SpecialHazards then lets an archer meet its own arrow).
        bool aims = m.What == BotMacro.Kind.Shoot && offset == 0 && foe == 0 && brambleCount == 0 && !Legacy && (isMe ? meShotKind == ArrowKind.Normal && P.Tink <= 0f && P.Across <= 0f : foeShotKind[0] == ArrowKind.Normal);
        if (aims)
        {
            ref BotRun? first = ref (isMe ? ref myFirstShot : ref foeFirstShot);
            if (first != null) { AimedAgain(first, m, run, isMe); return; }
            first = run;
        }
        int nodes0 = Nodes, pairFrames0 = pairFrames, shotNodes = 0, shotPairFrames = 0;
        run.WayTo = -1; run.ShotAt = -1; run.DeathAt = H; run.Gain = 0; run.OpenedChest = false; run.WallShot = false; run.ShotBlast = BlastKind.None; run.BrambleAt = H; run.ShotCaughtAt = H; run.ShotKind = ArrowKind.Normal; run.AllyHitAt = H; run.Tinks = 0; run.Across = false;
        var shotBlast = !ModelsBlasts ? BlastKind.None : isMe ? meShot : foeShot[foe];
        Vector2 shotPos = default, shotSpeed = default, shotStart = default; float shotCounter = 0f; bool shotFlying = false;
        // A special shot (ModelsSpecials): its kind, a laser's bounces, a drill's state, a bolt's turn cooldown, whom it seeks.
        var shotKind = isMe ? meShotKind : foeShotKind[foe];
        int shotBounces = 0, shotDrill = 0, shotTurnCd = FirstTurn(shotKind);
        // The bot's own bolt or feather flies straight (no seeking): see OwnShotsSeek.
        ReadOnlySpan<Vector2> seek = !Seeks(shotKind) ? default : isMe ? (OwnShotsSeek ? seekFoes.AsSpan(0, foeCount) : default) : seekMe;
        uint taken = 0;
        // Arrows this archer caught: gone from flight in the game (CatchArrow drops it), counted once.
        uint caught = 0; // MaxArrows (24) fits
        uint hurts = isMe ? arrowHurtsMe : arrowHurtsFoe[foe];
        // Seeking arrows flying (AddSeekingArrow) that can hurt this archer: flown again here, at it frame by frame.
        uint seekLive = seekingArrows & hurts;
        uint selfBit = isMe ? 1u : 2u << foe;
        // An archer encased at the start: its arrows wait for it (StepSeeking is not called), a time of their own.
        uint seekShared = SharesFlights && (isMe ? meFrozen : foeFrozen[foe]) <= 0 ? seekLive : 0u;
        if (seekShared != 0 && sharedFor != selfBit) ShareFlights(selfBit, seekLive);
        for (uint sm = seekLive & ~seekShared; sm != 0; sm &= sm - 1)
        {
            int k = System.Numerics.BitOperations.TrailingZeroCount(sm);
            seekCur[k] = seek0[k];
        }
        // Triggers that can blast this archer and that it may reach within the horizon (a stuck one
        // more than TriggerFarPx from its start cannot be).
        uint triggerLive = 0;
        for (int j = 0; j < triggerCount; j++)
        {
            if ((triggerWho[j] & selfBit) == 0) continue;
            if (triggerArrow[j] < 0 && ArrowPath.Distance(a.Pos, triggerAt[j]) > TriggerFarPx) continue;
            triggerLive |= 1u << j; triggerNear[j] = float.MaxValue;
        }
        bool movers = world.HasMovers, dangers = Hazards.Any || Hazards.GhostTarget >= 0;
        int seat = isMe ? Seat : foeSeat[foe];
        // BotParams.NoPlainDodge: each dodge this move starts must lead to a hyperdash or catch an arrow.
        bool rule = isMe && P.NoPlainDodge >= 1f, was = a.Dodging, plain = false; int since = -1; run.PlainDodge = false;
        var met = Hazards.Start();
        // The run's arrays in locals (field loads are interpreted in the browser).
        Vector2[] runPos = run.Pos, runShot = run.Shot;
        float[] runVy = run.Vy;
        bool[] runDodging = run.Dodging, runDucking = run.Ducking, runShotAlive = run.ShotAlive;
        int pickupsToCheck = isMe ? pickupCount : 0;
        // Encased: already at the start (SetFrozen) or by a prism arrow hitting it (prismArrows), for the rest of the horizon.
        int frozenLeft = isMe ? meFrozen : foeFrozen[foe];
        run.FrozenFrom = frozenLeft > 0 ? 0 : H; run.FrozenTo = frozenLeft > 0 ? Math.Min(H, frozenLeft) : H;
        for (int t = 0; t < H; t++)
        {
            if (run.Frozen(t))
            {
                world.T = t;
                // Frozen: no move and no shot; its own shot flies on.
                if (shotFlying) { pairFrames++; shotPairFrames++; shotFlying = shotKind == ArrowKind.Normal ? BotSim.ArrowStep(world, ref shotPos, ref shotSpeed, ref shotCounter) : BotSpecials.Fly(world, shotKind, ref shotPos, ref shotSpeed, ref shotCounter, ref shotBounces, ref shotDrill, t - run.ShotAt, seek, ref shotTurnCd); }
                runShot[t] = shotPos; runShotAlive[t] = shotFlying;
                runPos[t] = a.Pos; runVy[t] = 0f; runDodging[t] = false; runDucking[t] = false;
                if (run.DeathAt == H && miasma && world.InMiasma(a.Pos.X, t)) run.DeathAt = t;
                continue;
            }
            Nodes++;
            var input = !isMe ? m.Input(offset + t) : t < pendingCount ? pending[t] : m.Input(offset + t - pendingCount);
            input.JumpPressed = input.Jump && !prevJump; input.DodgePressed = input.DodgeCheck && !prevDodge;
            prevJump = input.Jump; prevDodge = input.DodgeCheck;
            // The arrow already shot moves first; a shot released this frame leaves from where the
            // archer was before its move (the game shoots before moving) and flies from the next
            // update on (a new entity does not update the frame it is added).
            world.T = t;
            if (shotFlying)
            {
                // A special shot's step: one or two tile lookups, a pair frame's cost (as a bomb shot
                // followed past the horizon); it flies on where a normal arrow sticks (a laser bounces
                // 8 times), so counted as a node it took a fifth more nodes a plan.
                if (shotKind == ArrowKind.Normal) { Nodes++; shotNodes++; shotFlying = BotSim.ArrowStep(world, ref shotPos, ref shotSpeed, ref shotCounter); }
                else { pairFrames++; shotFlying = BotSpecials.Fly(world, shotKind, ref shotPos, ref shotSpeed, ref shotCounter, ref shotBounces, ref shotDrill, t - run.ShotAt, seek, ref shotTurnCd); }
                if (!shotFlying && IsWallShot(shotStart, shotPos, shotCounter)) { run.WallShot = true; run.WallAt = shotPos; }
                if (!shotFlying && shotKind == ArrowKind.Bramble) { run.BrambleAt = t + BotSpecials.BrambleDelay; run.BrambleCentre = shotPos; }
            }
            bool shotAlive = shotFlying;
            // Moving blocks (user, 09/12): standing on one carries the archer; a block that would
            // overlap the archer once moved crushes it (the game squishes an archer pushed into a
            // wall; seen here as a death, the bot keeps out of their way).
            if (movers)
            {
                if (world.RiddenBy(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f, t, out var carried) >= 0) a.Pos += carried;
                world.T = t + 1;
                if (run.DeathAt == H && world.MoverBox(a.Pos.X - 3f, a.Pos.Y - 5f, a.Pos.X + 3f, a.Pos.Y + 7f, t + 1)) run.DeathAt = t;
            }
            bool released = BotSim.Step(world, ref a, input, out Vector2 shotFrom);
            if (released && run.ShotAt < 0)
            {
                run.ShotAt = t;
                var dir = Locked(input.Aim == Vector2.Zero ? new Vector2(a.Facing, 0f) : BotSim.EightWay(input.Aim), shotFrom + new Vector2(0f, -1f), isMe, t);
                shotPos = shotStart = shotFrom + new Vector2(0f, -1f); shotSpeed = shotKind == ArrowKind.Normal ? dir * 4f : BotSpecials.ShotSpeed(shotKind, dir); shotCounter = 25f; shotFlying = true;
                run.ShotBlast = shotBlast; run.ShotKind = shotKind; run.ShotFrom = shotStart; run.ShotSpeed0 = shotSpeed; run.ShotFacing = a.Facing;
                if (isMe && P.Across > 0f) run.Across = InHyper(a) && Math.Abs(a.Speed.X * dir.X + a.Speed.Y * dir.Y) <= 0.5f * (float)Math.Sqrt(a.Speed.X * a.Speed.X + a.Speed.Y * a.Speed.Y);
                run.ValueKind = shotBlast == BlastKind.Bomb ? ArrowKind.Bomb : shotBlast == BlastKind.Super ? ArrowKind.SuperBomb : isMe ? meShotRaw : foeShotRaw[foe];
            }
            // Its shot against the arrows flying at it: both fall (Arrow.Update).
            if (isMe && P.Tink > 0f && shotAlive && run.ShotAt < t && arrowCount > 0)
            {
                pairFrames += arrowCount;
                for (uint live = arrowAliveAt[t] & ~(seekingArrows & ~homingArrows) & hurts & ~caught; live != 0; live &= live - 1)
                {
                    int k = System.Numerics.BitOperations.TrailingZeroCount(live);
                    if (!ArrowsMeet(runShot[t - 1], shotPos, arrowPos[k * H + t - 1], arrowPos[k * H + t])) continue;
                    caught |= 1u << k; run.Tinks++; shotFlying = shotAlive = false;
                    break;
                }
            }
            if (dangers) { pairFrames++; if (Hazards.Meet(ref a, t, seat, input.MoveX, ref met) && run.DeathAt == H) run.DeathAt = t; }
            if (rule)
            {
                if (a.Dodging && !was && t >= pendingCount) { plain |= since >= 0; since = t; }
                else if (since >= 0 && input.Jump && a.Speed.Y < 0f && t - since <= HyperWithin && InHyper(a)) since = -1;
                was = a.Dodging;
            }
            runShot[t] = shotPos; runShotAlive[t] = shotAlive;
            runPos[t] = a.Pos; runVy[t] = a.Speed.Y; runDodging[t] = a.Dodging; runDucking[t] = a.Ducking;

            // The miasma (docs/bot.md, "Miasma"): a non-dodging archer in it at this frame dies
            // (its edges move over the horizon: BotWorld holds them frame by frame).
            if (run.DeathAt == H && miasma && !a.Dodging && world.InMiasma(a.Pos.X, t)) run.DeathAt = t;
            if (run.DeathAt == H && (shotKind != ArrowKind.Normal || brambleCount > 0)) SpecialHazards(run, ref a, t, ref shotFlying, shotPos, shotKind);
            if (run.DeathAt == H)
            {
                if (Legacy) Nodes += arrowCount; else pairFrames += arrowCount;
                if (seekLive != 0) seekLive = StepSeeking(seekLive & ~caught, ref seekShared, selfBit, a.Pos, t);
                // BotSim.ArrowCaught / ArrowHits inline, over the live arrows that can hurt it (lowest first).
                uint live = ((arrowAliveAt[t] & ~seekingArrows) | seekLive) & hurts & ~caught;
                // Only those that may be on it; the ones turned in this run are not in the lanes.
                if (live != 0) live &= NearLanes(t + 1, a.Pos, false) | (seekingArrows & ~seekShared);
                float ax = a.Pos.X, ay = a.Pos.Y, hy = a.Ducking ? ay + 5f : ay + 1f, hh = a.Ducking ? 4f : 8f;
                for (; live != 0; live &= live - 1)
                {
                    int k = System.Numerics.BitOperations.TrailingZeroCount(live);
                    ref readonly var ap = ref (seekShared >> k & 1u) != 0 ? ref sharedAt[k * H + t] : ref (seekingArrows >> k & 1u) != 0 ? ref seekCur[k].Pos : ref arrowPos[k * H + t];
                    if (a.Dodging)
                    {
                        float cx = ap.X - ax, cy = ap.Y - ay;
                        if (cx > BotWorld.Width / 2f) cx -= BotWorld.Width; else if (cx < -BotWorld.Width / 2f) cx += BotWorld.Width;
                        if (cy > BotWorld.Height / 2f) cy -= BotWorld.Height; else if (cy < -BotWorld.Height / 2f) cy += BotWorld.Height;
                        if (Math.Abs(cx) <= 7f && Math.Abs(cy) <= 9f) 
                        {
                            caught |= 1u << k;
                            if (PrismKills && (prismArrows & (1u << k)) != 0) BotSim.Cage(ref a); else { a.Arrows++; run.Gain++; }
                            if (!world.AsLearnt) a.Held = BotSim.CatchHold;
                            since = -1;
                        }
                    }
                    else
                    {
                        float hx = ap.X - ax, hyd = ap.Y - hy;
                        if (hx > BotWorld.Width / 2f) hx -= BotWorld.Width; else if (hx < -BotWorld.Width / 2f) hx += BotWorld.Width;
                        if (hyd > BotWorld.Height / 2f) hyd -= BotWorld.Height; else if (hyd < -BotWorld.Height / 2f) hyd += BotWorld.Height;
                        if (Math.Abs(hx) <= 5f && Math.Abs(hyd) <= hh)
                        {
                            if (!PrismKills && (prismArrows & (1u << k)) != 0) { if (t + 1 < H) { run.FrozenFrom = t + 1; run.FrozenTo = H; } a.Speed = default; caught |= 1u << k; break; }
                            run.DeathAt = t; break;
                        }
                    }
                }
            }
            if (run.DeathAt == H && triggerLive != 0) triggerLive = TriggerHazards(run, a, t, triggerLive, caught, triggerNear);
            for (int k = 0; k < pickupsToCheck; k++)
            {
                if ((taken & (1u << k)) != 0) continue;
                // The game's pickup box: 22 × 30 from (-11, -16), widened by the arrow's 1 px.
                float px = pickups[k].X - a.Pos.X, py = pickups[k].Y - a.Pos.Y;
                if (px > BotWorld.Width / 2f) px -= BotWorld.Width; else if (px < -BotWorld.Width / 2f) px += BotWorld.Width;
                if (py > BotWorld.Height / 2f) py -= BotWorld.Height; else if (py < -BotWorld.Height / 2f) py += BotWorld.Height;
                if (Math.Abs(px) <= 12f && py >= -17f && py <= 15f)
                {
                    taken |= 1u << k;
                    if (pickupIsChest[k]) run.OpenedChest = true; else { a.Arrows++; run.Gain++; }
                }
            }
        }
        run.Arrows = a.Arrows; run.Cooldown = a.DodgeCooldown; run.End = a; run.PlainDodge = plain || since >= 0;
        // The exploding orb it dropped.
        if (met.BlastAt > 0 && run.DeathAt == H && BlastCatches(met.Blast, met.BlastAt, false, run)) run.DeathAt = Math.Min(met.BlastAt, H - 1);
        run.BodyDeathAt = run.DeathAt; run.Caught = caught; run.BodyNodes = Nodes - nodes0 - shotNodes; run.BodyPairFrames = pairFrames - pairFrames0 - shotPairFrames;
        if (ModelsBlasts) RunBlasts(run, caught, shotPos, shotSpeed, shotCounter, shotFlying);
        // A laser still flying at the horizon may come back at its archer soon after (it bounces 8
        // times at 5 px a frame): followed LateLaserFrames more, through the archer's last place
        // (not dodging there), it is a death at the horizon's last frame.
        if (shotKind == ArrowKind.Laser && shotFlying && run.DeathAt == H && !a.Dodging)
            for (int t = H; t < H + LateLaserFrames; t++)
            {
                pairFrames++;
                if (!BotSpecials.Fly(world, shotKind, ref shotPos, ref shotSpeed, ref shotCounter, ref shotBounces, ref shotDrill, t - run.ShotAt, seek, ref shotTurnCd)) break;
                if (BotSim.ArrowHits(a.Pos, shotPos, a.Ducking)) { run.DeathAt = H - 1; break; }
            }
        run.ShotEnd = run.ShotAt + 1;
        // The x range over the horizon, followed across the wrap from the first frame.
        float prev = runPos[0].X, x = prev, lo = x, hi = x;
        for (int t = 1; t < H; t++)
        {
            float cur = runPos[t].X, d = cur - prev;
            if (d > BotWorld.Width / 2f) d -= BotWorld.Width; else if (d < -BotWorld.Width / 2f) d += BotWorld.Width;
            x += d; prev = cur;
            if (x < lo) lo = x; else if (x > hi) hi = x;
        }
        run.MinX = lo; run.MaxX = hi;
        if (run.ShotAt >= 0) for (int t = H - 1; t >= run.ShotAt; t--) if (runShotAlive[t]) { run.ShotEnd = t + 1; break; }
        Nodes += pairFrames / PairFramesPerNode; pairFrames %= PairFramesPerNode;
    }

    /// <summary>This plan's first shot of the bot's and of the nearest enemy's (null: none simulated yet).</summary>
    BotRun? myFirstShot, foeFirstShot;

    /// <summary>The shot <paramref name="m"/> from the start of <paramref name="first"/>, another shot of a normal arrow (or a
    /// bomb, which flies like one): the same archer frame by frame, as aiming only turns the arrow, so that arrow alone is
    /// flown. The same run and the same nodes as <see cref="Simulate"/>'s.</summary>
    void AimedAgain(BotRun first, BotMacro m, BotRun run, bool isMe)
    {
        Array.Copy(first.Pos, run.Pos, H); Array.Copy(first.Vy, run.Vy, H); Array.Copy(first.Dodging, run.Dodging, H); Array.Copy(first.Ducking, run.Ducking, H);
        run.ShotAt = first.ShotAt; run.DeathAt = first.BodyDeathAt; run.Gain = first.Gain; run.OpenedChest = first.OpenedChest; run.WallShot = false; run.BrambleAt = H; run.ShotCaughtAt = H;
        run.ShotKind = ArrowKind.Normal; run.AllyHitAt = H; run.Tinks = 0; run.Across = false; run.PlainDodge = first.PlainDodge; run.FrozenFrom = first.FrozenFrom; run.FrozenTo = first.FrozenTo;
        run.ShotBlast = first.ShotBlast; run.ValueKind = first.ValueKind; run.ShotFrom = first.ShotFrom;
        run.Arrows = first.Arrows; run.Cooldown = first.Cooldown; run.End = first.End; run.MinX = first.MinX; run.MaxX = first.MaxX;
        Nodes += first.BodyNodes; pairFrames += first.BodyPairFrames;
        Vector2 pos = default, speed = default; float counter = 0f; bool flying = false;
        int at = run.ShotAt;
        run.ShotEnd = at + 1;
        if (at >= 0)
        {
            // The release is this macro's, or one of the buttons already sent (the same for every shot).
            var aim = !isMe ? m.Input(at).Aim : at < pendingCount ? pending[at].Aim : m.Input(at - pendingCount).Aim;
            var dir = Locked(aim == Vector2.Zero ? new Vector2(first.ShotFacing, 0f) : BotSim.EightWay(aim), run.ShotFrom, isMe, at);
            pos = run.ShotFrom; speed = dir * 4f; counter = 25f; flying = true; run.ShotSpeed0 = speed;
            Vector2[] shot = run.Shot; bool[] alive = run.ShotAlive;
            for (int t = 0; t < at; t++) { shot[t] = default; alive[t] = false; }
            shot[at] = pos; alive[at] = false;
            for (int t = at + 1; t < H; t++)
            {
                if (flying)
                {
                    bool frozen = run.Frozen(t);
                    world.T = t;
                    if (frozen) pairFrames++; else Nodes++;
                    flying = BotSim.ArrowStep(world, ref pos, ref speed, ref counter);
                    if (flying) run.ShotEnd = t + 1;
                    else if (!frozen && IsWallShot(run.ShotFrom, pos, counter)) { run.WallShot = true; run.WallAt = pos; }
                }
                shot[t] = pos; alive[t] = flying;
            }
        }
        if (ModelsBlasts) RunBlasts(run, first.Caught, pos, speed, counter, flying);
        Nodes += pairFrames / PairFramesPerNode; pairFrames %= PairFramesPerNode;
    }

    /// <summary>The special arrows' dangers to a run's archer at frame <paramref name="t"/>
    /// (ModelsSpecials): its own special shot coming back once it may hurt it (a dodge catches it),
    /// the bramble patches (those added and its own shot's), deadly to an archer not dodging.</summary>
    void SpecialHazards(BotRun run, ref SimArcher a, int t, ref bool shotFlying, Vector2 shotPos, ArrowKind shotKind)
    {
        if (shotFlying && run.ShotAt >= 0 && t - run.ShotAt >= OwnShotSafeFrames)
        {
            pairFrames++;
            if (a.Dodging) { if (BotSim.ArrowCaught(a.Pos, shotPos)) { shotFlying = false; run.ShotAlive[t] = false; run.ShotCaughtAt = t; a.Arrows++; a.Held = BotSim.CatchHold; } }
            // Its own prism encases rather than kills (seen as no harm).
            else if (BotSim.ArrowHits(a.Pos, shotPos, a.Ducking) && (shotKind != ArrowKind.Prism || PrismKills)) { run.DeathAt = t; return; }
        }
        if (a.Dodging) return;
        if (run.BrambleAt <= t && BotSpecials.InBrambles(run.BrambleCentre, a.Pos)) { run.DeathAt = t; return; }
        pairFrames += brambleCount;
        for (int j = 0; j < brambleCount; j++)
            if (brambleFrom[j] <= t && InBramble(j, a.Pos)) { run.DeathAt = t; return; }
    }

    /// <summary>The trigger arrows on the board (ModelsSpecials) at frame <paramref name="t"/>, the
    /// arena's rule (Specials.TriggerReach): one that can blast this run's archer (a flying one it
    /// caught is defused) goes off when the archer, within TriggerReach of it, comes no closer than
    /// the frame before (<paramref name="near"/>: the last distances), killing it in the blast's
    /// reach; a stuck one the archer reaches with its pickup box first is taken. Returns the
    /// triggers still live (bit j).</summary>
    uint TriggerHazards(BotRun run, in SimArcher a, int t, uint live, uint caught, Span<float> near)
    {
        for (uint m = live; m != 0; m &= m - 1)
        {
            int j = System.Numerics.BitOperations.TrailingZeroCount(m);
            int k = triggerArrow[j];
            Vector2 at;
            bool stuck = k < 0;
            if (stuck) at = triggerAt[j];
            else
            {
                if ((caught & (1u << k)) != 0) { live &= ~(1u << j); continue; }
                // Flying: where its path is; stuck within the horizon: its path's last point.
                int last = t;
                while (last >= 0 && (arrowAliveAt[last] & (1u << k)) == 0) last--;
                stuck = last < t;
                at = last >= 0 ? arrowPos[k * H + last] : triggerAt[j];
            }
            pairFrames++;
            float dx = BotWorld.Delta(a.Pos.X - at.X, BotWorld.Width), dy = BotWorld.Delta(a.Pos.Y - at.Y, BotWorld.Height);
            // The game's pickup box (as AddPickup's): a stuck trigger is taken before it goes off.
            if (stuck && !a.Dodging && Math.Abs(dx) <= 12f && -dy >= -17f && -dy <= 15f) { live &= ~(1u << j); continue; }
            float d = MathF.Sqrt(dx * dx + dy * dy), before = near[j];
            near[j] = d;
            if (d > TriggerReach || d < before) continue;
            live &= ~(1u << j);
            pairFrames += PairFramesPerNode;
            if (BotBlast.Kills(world, at, a.Pos, false, a.Ducking)) { run.DeathAt = t; return live; }
        }
        return live;
    }

    /// <summary>The enemy's trigger shot between two runs (ModelsSpecials): not caught, it goes off
    /// as TriggerHazards' (the bot within TriggerReach, coming no closer), killing the bot (and its
    /// own archer) in the blast's reach. The bot's own trigger shots score no blast kill: the mod's
    /// bot never presses the detonate button (BOLT-STATUS.md).</summary>
    void ShotTriggers(BotRun mine, BotRun foe, ref int meDie, ref int foeDie, bool foeShotGone)
    {
        if (foeShotGone || foe.ShotAt < 0 || foe.ShotAt >= foeDie) return;
        float before = float.MaxValue;
        for (int t = foe.ShotAt + 1; t < meDie && t < H && t < foe.ShotCaughtAt; t++)
        {
            pairFrames++;
            var at = foe.Shot[t];
            float dx = BotWorld.Delta(mine.Pos[t].X - at.X, BotWorld.Width), dy = BotWorld.Delta(mine.Pos[t].Y - at.Y, BotWorld.Height);
            float d = MathF.Sqrt(dx * dx + dy * dy), last = before;
            before = d;
            if (d > TriggerReach || d < last) continue;
            pairFrames += PairFramesPerNode;
            if (BotBlast.Kills(world, at, mine.Pos[t], false, mine.Ducking[t]))
            {
                meDie = t;
                if (t < foeDie && BotBlast.Kills(world, at, foe.Pos[t], false, foe.Ducking[t])) foeDie = t;
            }
            break;
        }
    }

    /// <summary>One frame (<paramref name="t"/>) of the seeking arrows <paramref name="live"/> in a run:
    /// each turns toward that run's archer at <paramref name="self"/> (bit <paramref name="selfBit"/>)
    /// and the other archers it seeks where they stand at the plan's start. <paramref name="common"/>: those no
    /// archer of this run turned yet, still on the way all runs share. Returns those still flying.</summary>
    uint StepSeeking(uint live, ref uint common, uint selfBit, Vector2 self, int t)
    {
        pairFrames += System.Numerics.BitOperations.PopCount(live);
        // On the shared way, and nothing this archer does turns them in this frame.
        uint turns = live & common & sharedTurns[t];
        if (turns != 0) turns &= NearLanes(t, self, true);
        uint own = live & (~common | turns);
        live &= ~common | turns | sharedLive[t];
        for (uint m = own; m != 0; m &= m - 1)
        {
            int k = System.Numerics.BitOperations.TrailingZeroCount(m);
            bool was = (common >> k & 1u) != 0;
            if (was)
            {
                ref readonly var now = ref shared[k * (H + 1) + t];
                if (!MayTurn(now, seekKind[k], self))
                {
                    if (sharedEnd[k] == t) live &= ~(1u << k);
                    continue;
                }
                seekCur[k] = now;
            }
            // Gravity has it: it turns no more, whoever is near.
            if (!was && Falls(seekCur[k], seekKind[k]))
            {
                ref var f = ref seekCur[k];
                if (!BotSim.ArrowStep(world, ref f.Pos, ref f.Speed, ref f.Counter)) live &= ~(1u << k);
                continue;
            }
            bool flies;
            if (SharesFlights)
            {
                int way = (BitConverter.SingleToInt32Bits(self.X) * 31 + BitConverter.SingleToInt32Bits(self.Y)) * -1640531527 >>> 16;
                ref var kept = ref flown[(k * H + t) * FlownWays + way % FlownWays];
                long wanted = (long)planStamp << 8 | selfBit;
                if (kept.For != wanted || !Same(kept.Self, self) || !Same(kept.From, seekCur[k]))
                {
                    kept.For = wanted; kept.Self = self; kept.From = kept.To = seekCur[k];
                    int n = SeekTargets(seekWho[k], selfBit, self);
                    kept.Flies = Fly(seekKind[k], ref kept.To, seekAge0[k] + t + 1, seekTargets.AsSpan(0, n));
                }
                seekCur[k] = kept.To; flies = kept.Flies;
            }
            else flies = Fly(seekKind[k], ref seekCur[k], seekAge0[k] + t + 1, seekTargets.AsSpan(0, SeekTargets(seekWho[k], selfBit, self)));
            if (!flies) live &= ~(1u << k);
            // Near, and not turned (behind it, or out of its sight): still where every run has it.
            if (was && ((live >> k & 1u) == 0 || sharedEnd[k] == t || !Same(seekCur[k], shared[k * (H + 1) + t + 1]))) common &= ~(1u << k);
        }
        return live;
    }

    /// <summary>The arrows of lane row <paramref name="row"/> near enough to an archer at <paramref name="at"/> to touch it, or
    /// (<paramref name="turn"/>) to look at it: never one too few, sometimes one too many. Every bit where the machine has no lanes.</summary>
    uint NearLanes(int row, Vector2 at, bool turn)
    {
        if (!Vector128.IsHardwareAccelerated || !Lanes) return ~0u;
        ref float x = ref laneX[row * MaxArrows], y = ref laneY[row * MaxArrows], far = ref laneReach[0];
        var ax = Vector128.Create(at.X); var ay = Vector128.Create(at.Y); var w = Vector128.Create((float)BotWorld.Width); var h = Vector128.Create((float)BotWorld.Height);
        var boxX = Vector128.Create(7.5f); var boxY = Vector128.Create(10f); uint near = 0;
        for (int k = 0; k < arrowCount; k += 4)
        {
            var dx = Vector128.Abs(Vector128.LoadUnsafe(ref x, (nuint)k) - ax); var dy = Vector128.Abs(Vector128.LoadUnsafe(ref y, (nuint)k) - ay);
            // The short way round the arena.
            dx = Vector128.Min(dx, Vector128.Abs(w - dx)); dy = Vector128.Min(dy, Vector128.Abs(h - dy));
            var hit = turn ? Vector128.LessThanOrEqual(dx * dx + dy * dy, Vector128.LoadUnsafe(ref far, (nuint)k)) : Vector128.LessThanOrEqual(dx, boxX) & Vector128.LessThanOrEqual(dy, boxY);
            near |= hit.ExtractMostSignificantBits() << k;
        }
        return near;
    }

    /// <summary>The archers of <paramref name="who"/> into seekTargets: the one of <paramref name="selfBit"/> at
    /// <paramref name="self"/>, the others where they stand at the plan's start.</summary>
    int SeekTargets(uint who, uint selfBit, Vector2 self)
    {
        int n = 0;
        for (; who != 0; who &= who - 1)
        {
            uint b = who & (~who + 1);
            seekTargets[n++] = b == selfBit ? self : b == 1u ? meStart.Pos : foeStart[System.Numerics.BitOperations.TrailingZeroCount(b) - 1].Pos;
        }
        return n;
    }

    /// <summary>An archer at <paramref name="self"/> is near enough to turn this arrow: a little more than its reach, never less.</summary>
    static bool MayTurn(in Flight now, ArrowKind kind, Vector2 self)
    {
        if (!Turns(now, kind)) return false;
        float reach = BotSpecials.SeekReach(kind), dx = BotWorld.Delta(self.X - now.Pos.X, BotWorld.Width), dy = BotWorld.Delta(self.Y - now.Pos.Y, BotWorld.Height);
        float far = dx * dx + dy * dy;
        if (far > reach * reach + 1f) return false;
        // Nor out of the angles it looks at, a little wider: 40 degrees ahead; for a bolt 30, or 24 either way of its sides.
        float ahead = now.Speed.X * dx + now.Speed.Y * dy, all = far * (now.Speed.X * now.Speed.X + now.Speed.Y * now.Speed.Y);
        if (kind != ArrowKind.Bolt) return ahead >= 0f && ahead * ahead >= 0.58f * all;
        float aside = now.Speed.X * dy - now.Speed.Y * dx;
        return (ahead >= 0f && ahead * ahead >= 0.74f * all) || (now.TurnCd <= 0 && aside * aside >= 0.82f * all);
    }

    /// <summary>Until gravity has it; a laser, a bolt, a feather and a drill in a wall still turn then.</summary>
    static bool Turns(in Flight now, ArrowKind kind) => now.Counter > 0f || kind is ArrowKind.Laser or ArrowKind.Bolt or ArrowKind.Feather || now.Drill == 1;

    /// <summary>A kind that flies as a plain arrow (BotSpecials.Fly's last case), once gravity has it.</summary>
    static bool Falls(in Flight now, ArrowKind kind) => now.Counter <= 0f && kind is not (ArrowKind.Laser or ArrowKind.Bolt or ArrowKind.Feather or ArrowKind.Drill);

    static bool Same(in Flight a, in Flight b) =>
        Same(a.Pos, b.Pos) && Same(a.Speed, b.Speed) && Same(a.Counter, b.Counter) && a.TurnCd == b.TurnCd && a.Bounces == b.Bounces && a.Drill == b.Drill;
    static bool Same(float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);
    static bool Same(Vector2 a, Vector2 b) => Same(a.X, b.X) && Same(a.Y, b.Y);

    /// <summary>The shared flights start again, for the runs of the archer <paramref name="selfBit"/>: of the arrows <paramref name="hurting"/> it alone.</summary>
    void ShareFlights(uint selfBit, uint hurting)
    {
        sharedFor = selfBit;
        Array.Clear(sharedLive); Array.Clear(sharedTurns);
        // The blocks where Simulate has them when it steps these arrows.
        int keep = world.T, moved = world.HasMovers ? 1 : 0;
        for (uint m = hurting; m != 0; m &= m - 1)
        {
            int k = System.Numerics.BitOperations.TrailingZeroCount(m);
            shared[k * (H + 1)] = seek0[k];
            sharedEnd[k] = H;
            laneX[k] = seek0[k].Pos.X; laneY[k] = seek0[k].Pos.Y; float reach = BotSpecials.SeekReach(seekKind[k]); laneReach[k] = reach * reach + 2f;
            for (int t = 0; t < H && sharedEnd[k] == H; t++)
            {
                world.T = t + moved;
                FlyShared(k, t);
                ref readonly var now = ref shared[k * (H + 1) + t];
                if ((seekWho[k] & selfBit) != 0 && Turns(now, seekKind[k])) sharedTurns[t] |= 1u << k;
                if (sharedEnd[k] == t) break;
                sharedLive[t] |= 1u << k; var at = sharedAt[k * H + t] = shared[k * (H + 1) + t + 1].Pos;
                laneX[(t + 1) * MaxArrows + k] = at.X; laneY[(t + 1) * MaxArrows + k] = at.Y;
            }
        }
        world.T = keep;
    }

    /// <summary>Arrow <paramref name="k"/>'s frame <paramref name="t"/> on its shared way, the frame before it being known: the
    /// blocks where they are at that frame (BotWorld.T, the same in every run).</summary>
    void FlyShared(int k, int t)
    {
        ref var next = ref shared[k * (H + 1) + t + 1];
        next = shared[k * (H + 1) + t];
        int n = SeekTargets(seekWho[k] & ~sharedFor, 0u, default);
        if (!Fly(seekKind[k], ref next, seekAge0[k] + t + 1, seekTargets.AsSpan(0, n))) sharedEnd[k] = t;
    }

    /// <summary>The blasts that catch a run's archer (ModelsBlasts): the lit bombs' (AddBlast) and
    /// its own shot's, which it follows to its blast (on in flight after the horizon if need be;
    /// <paramref name="shotPos"/>.. its flight's state at the horizon's last frame).</summary>
    void RunBlasts(BotRun run, uint caught, Vector2 shotPos, Vector2 shotSpeed, float shotCounter, bool shotFlying)
    {
        for (int j = 0; j < blastCount; j++)
        {
            // A lit bomb this archer caught by a dodge is defused.
            if (blastArrow[j] >= 0 && (caught & (1u << blastArrow[j])) != 0) continue;
            int at = blastFrame[j];
            if (run.DeathAt < H && at >= run.DeathAt) continue;
            if (BlastCatches(blastCentre[j], at, blastSuper[j], run)) run.DeathAt = Math.Min(at, H - 1);
        }
        if (run.ShotBlast == BlastKind.None) return;
        // The fuse runs from the shot (the arena: Fuse 50 counted down from the shot's frame).
        int blastAt = run.ShotAt + BotBlast.BombFuse;
        var heading = shotSpeed;
        if (blastAt < H) { shotPos = run.Shot[blastAt]; if (blastAt + 1 < H && run.ShotAlive[blastAt + 1]) heading = run.Shot[blastAt + 1] - run.Shot[blastAt]; }
        else
            for (int t = H; t <= blastAt && shotFlying && t < H + LateBlastFrames; t++)
            {
                // One tile lookup a frame: a pair frame's cost, not an archer's.
                pairFrames++;
                var keep = shotSpeed;
                shotFlying = BotSim.ArrowStep(world, ref shotPos, ref shotSpeed, ref shotCounter);
                if (!shotFlying) shotSpeed = keep;
                heading = shotSpeed;
            }
        run.BlastAt = blastAt; run.BlastCentre = BotBlast.Centre(world, shotPos, heading, BlastBackPx);
        if ((run.DeathAt == H || blastAt < run.DeathAt) && BlastCatches(run.BlastCentre, blastAt, run.ShotBlast == BlastKind.Super, run))
            run.DeathAt = Math.Min(blastAt, H - 1);
    }

    /// <summary>A teammate's run over the horizon (its body only: where the bot's shot could meet
    /// it; one node a frame): <see cref="InputDelay"/> frames ahead first with AllyLead, then idle
    /// buttons, or on its course with AllyHeld (<see cref="AllyCourse"/>, no new press). With
    /// <paramref name="plan"/> (AllyPlan): that macro's buttons from frame <paramref name="planFrom"/>
    /// on (frames before the macro's start: as without a plan).</summary>
    void SimulateAlly(SimArcher a, BotRun run, BotMacro? plan = null, int planFrom = 0)
    {
        int lead = AllyLead ? Math.Max(0, InputDelay) : 0;
        // PlansFromNow (the ping fix): the bot's run starts at the archers now, its sent buttons first,
        // so the teammate starts now too and its own sent buttons fill the first `lead` frames.
        // Else the bot's run starts `lead` frames ahead (its predicted self): the teammate is led there.
        int skip = PlansFromNow ? 0 : lead;
        bool prevJump = false, prevDodge = false;
        for (int t = -skip; t < H; t++)
        {
            Nodes++;
            world.T = Math.Max(0, t);
            int at = planFrom + skip + t;
            SimInput input;
            if (plan is BotMacro m && at >= 0 && (AllyPlanSpan == PlanSpan.Horizon || (AllyPlanSpan == PlanSpan.Script ? at < m.Length : t < lead - skip)))
            {
                input = m.Input(at);
                input.JumpPressed = input.Jump && !prevJump; input.DodgePressed = input.DodgeCheck && !prevDodge;
            }
            else input = AllyHeld ? AllyCourse(a) : default;
            prevJump = input.Jump; prevDodge = input.DodgeCheck;
            BotSim.Step(world, ref a, input, out _);
            if (t >= 0) { run.Pos[t] = a.Pos; run.Dodging[t] = a.Dodging; run.Ducking[t] = a.Ducking; }
        }
    }

    /// <summary>The running shot <paramref name="shot"/> at macro frame <paramref name="clock"/> (its
    /// release next) from the state set (Begin, AddAlly, the arrows): it meets a teammate, as the
    /// search sees it (led, margin, plan). False without teammates. One run and the teammates'.</summary>
    internal bool ReleaseMeetsAlly(BotMacro shot, int clock, bool prevJump, bool prevDodge)
    {
        if (allyCount == 0) return false;
        var run = mine[0];
        myFirstShot = null; sharedFor = 0; planStamp++;
        Simulate(meStart, prevJump, prevDodge, shot, clock, run, true);
        for (int a = 0; a < allyCount; a++) SimulateAlly(allyStart[a], allies[a], AllyPlan ? allyPlan[a] : null, allyPlanFrom[a]);
        StopAtAllies(run);
        return run.AllyHitAt < H;
    }

    /// <summary>Buttons that keep an archer on its course: toward its sideways speed when it moves
    /// (over 0.5 px a frame), the jump held while it rises; never a new press.</summary>
    internal static SimInput AllyCourse(in SimArcher a) => new()
    {
        MoveX = a.Speed.X > 0.5f ? 1 : a.Speed.X < -0.5f ? -1 : 0,
        Jump = a.Speed.Y < 0f,
    };

    /// <summary>The bot's shot in <paramref name="run"/> against the teammates' runs: the first
    /// teammate it meets stops it (a dodging one catches it, else AllyHitAt), so it kills no enemy
    /// from that frame on.</summary>
    void StopAtAllies(BotRun run)
    {
        if (run.ShotAt < 0) return;
        for (int t = run.ShotAt; t < run.ShotEnd && t < H; t++)
        {
            if (!run.ShotAlive[t]) continue;
            pairFrames += allyCount;
            for (int a = 0; a < allyCount; a++)
            {
                var ally = allies[a];
                bool stop = ally.Dodging[t] ? BotSim.ArrowCaught(ally.Pos[t], run.Shot[t]) : AllyHit(ally.Pos[t], run.Shot[t], ally.Ducking[t]);
                if (!stop) continue;
                if (!ally.Dodging[t]) run.AllyHitAt = t;
                for (int k = t; k < H; k++) run.ShotAlive[k] = false;
                run.ShotEnd = t;
                return;
            }
        }
    }

    /// <summary>BotSim.ArrowHits on a teammate's hitbox <see cref="AllyMarginPx"/> wider each way.</summary>
    bool AllyHit(Vector2 archer, Vector2 arrow, bool ducking)
    {
        float m = AllyMarginPx;
        if (m <= 0f) return BotSim.ArrowHits(archer, arrow, ducking);
        float dx = BotWorld.Delta(arrow.X - archer.X, BotWorld.Width);
        float dy = BotWorld.Delta(arrow.Y - (archer.Y + (ducking ? 5f : 1f)), BotWorld.Height);
        return Math.Abs(dx) <= 5f + m && Math.Abs(dy) <= (ducking ? 4f : 8f) + m;
    }

    /// <summary>A teammate the bot's arrows can hurt (see <see cref="allyStart"/>); call after Begin.
    /// <paramref name="plan"/>: its running macro when known (a bot teammate), its archer at macro frame
    /// <paramref name="planFrom"/> now (the brain's clock less its input delay; see <see cref="AllyPlan"/>).</summary>
    internal void AddAlly(in SimArcher ally, BotMacro? plan = null, int planFrom = 0)
    {
        if (!ModelsAllies || allyCount >= MaxAllies) return;
        allyStart[allyCount] = ally; allyStart[allyCount].Walls = ModelsWalls;
        allyPlan[allyCount] = plan; allyPlanFrom[allyCount] = planFrom;
        allyCount++;
    }

    /// <summary>Clears the state for a new search from the bot's own archer.</summary>
    internal void Begin(BotWorld world, in SimArcher me)
    {
        Hazards.Clear(); Seat = -1;
        this.world = world; meStart = me; meStart.Walls = ModelsWalls; Nodes = 0; miasma = SeesMiasma && world.HasMiasma;
        foeCount = 0; allyCount = 0; arrowCount = 0; pendingCount = 0; pickupCount = 0; blastCount = 0; meShot = BlastKind.None; Array.Clear(foeShot);
        brambleCount = 0; meShotKind = ArrowKind.Normal; Array.Clear(foeShotKind); seekMe[0] = me.Pos;
        meShotRaw = ArrowKind.Normal; Array.Clear(foeShotRaw);
        Array.Clear(arrowAliveAt); arrowHurtsMe = 0; Array.Clear(arrowHurtsFoe); seekingArrows = homingArrows = 0; triggerCount = 0; prismArrows = 0; meFrozen = 0; Array.Clear(foeFrozen);
    }

    /// <summary>The next enemy, nearest first (the first one replies); <paramref name="shotKind"/>:
    /// the kind of its next arrow (kept when in ModelsSpecials).</summary>
    internal void AddFoe(in SimArcher foe, BlastKind shot = BlastKind.None, ArrowKind shotKind = ArrowKind.Normal, int seat = -1)
    {
        if (foeCount >= MaxFoes) return;
        foeStart[foeCount] = foe; foeStart[foeCount].Walls = ModelsWalls; foeShot[foeCount] = shot; foeSeat[foeCount] = seat;
        foeShotKind[foeCount] = Modelled(shotKind); foeShotRaw[foeCount] = shotKind; seekFoes[foeCount] = foe.Pos;
        // Worst case for the bot is an enemy that may dodge again almost at once.
        if (foeStart[foeCount].DodgeCooldown && !foeStart[foeCount].NoDodge) foeStart[foeCount].CooldownLeft = 1;
        foeCount++;
    }

    /// <summary>A flying arrow's predicted centres for frames 1..H (fewer: it stops), and which
    /// archers it can hurt (bit 0 the bot, bit 1 + f enemy f). Call after the enemies. Returns
    /// its index (<see cref="AddBlast"/>'s <c>arrow</c>), -1 when the search holds MaxArrows already.</summary>
    internal int AddArrow(System.Collections.Generic.IReadOnlyList<Vector2> path, uint hurts, ArrowKind kind = ArrowKind.Normal)
    {
        if (arrowCount >= MaxArrows) return -1;
        Nodes += H;
        int k = arrowCount++;
        arrowKind[k] = kind;
        uint bit = 1u << k;
        for (int t = 0; t < H; t++)
        {
            if (t < path.Count) arrowAliveAt[t] |= bit; else arrowAliveAt[t] &= ~bit;
            var at = arrowPos[k * H + t] = t < path.Count ? path[t] : default;
            laneX[(t + 1) * MaxArrows + k] = at.X; laneY[(t + 1) * MaxArrows + k] = at.Y;
        }
        if ((hurts & 1u) != 0) arrowHurtsMe |= bit; else arrowHurtsMe &= ~bit;
        for (int f = 0; f < MaxFoes; f++)
            if (f < foeCount && (hurts & (2u << f)) != 0) arrowHurtsFoe[f] |= bit; else arrowHurtsFoe[f] &= ~bit;
        return k;
    }

    /// <summary>The last arrow added (<see cref="AddArrow"/>, index <paramref name="k"/>) is a seeking
    /// one of a modelled kind (bolt, feather; ModelsSpecials): its state now, <paramref name="age"/>
    /// frames flown, and whom it seeks (<paramref name="who"/>: bit 0 the bot, 1 + f enemy f). Each
    /// run it can hurt flies it again toward that run's archer (its added path stays for the rest).</summary>
    internal void AddSeekingArrow(int k, ArrowKind kind, Vector2 pos, Vector2 speed, float counter, int age, int turnCd, uint who, int bounces = 0, int drill = 0)
    {
        if (k < 0) return;
        if (!Seeks(Modelled(kind)))
        {
            if (!Homing || !Reaches(k, counter, who, kind)) return;
            homingArrows |= 1u << k; kind = Modelled(kind);
        }
        seekKind[k] = kind; seekAge0[k] = age;
        seek0[k] = new Flight { Pos = pos, Speed = speed, Counter = counter, TurnCd = turnCd, Bounces = bounces, Drill = drill };
        seekWho[k] = who & ((2u << foeCount) - 1u);
        seekingArrows |= 1u << k;
    }

    static int FirstTurn(ArrowKind kind) => kind == ArrowKind.Bolt ? BotSpecials.BoltFirstTurn : 0;

    /// <summary>Whether arrow <paramref name="k"/> may turn to one of <paramref name="who"/> before gravity takes it.</summary>
    bool Reaches(int k, float counter, uint who, ArrowKind kind)
    {
        int frames = Modelled(kind) is ArrowKind.Laser or ArrowKind.Drill ? H : Math.Min(H, (int)Math.Ceiling(counter));
        for (int t = 0; t < frames && (arrowAliveAt[t] >> k & 1u) != 0; t++)
        {
            var at = arrowPos[k * H + t]; var way = t > 0 ? at - arrowPos[k * H + t - 1] : default; float fast = way.Length();
            for (int a = 0; a <= foeCount; a++)
            {
                if ((who >> a & 1u) == 0) continue;
                var to = a == 0 ? meStart.Pos : foeStart[a - 1].Pos; var d = new Vector2(BotWorld.Delta(to.X - at.X, BotWorld.Width), BotWorld.Delta(to.Y - at.Y, BotWorld.Height)); float far = d.Length();
                if (far >= BotSpecials.HomeRadius + HomeRun * t) continue;
                // Ahead of it, with room for what the archer does meanwhile.
                if (fast <= 0f || fast > 10f || far < 30f || way.X * d.X + way.Y * d.Y > HomeAhead * fast * far) return true;
            }
        }
        return false;
    }
    /// <summary>What an archer runs in a frame, and the cosine of 65 degrees: 40 of homing, 25 for where it goes.</summary>
    const float HomeRun = 1.5f, HomeAhead = 0.42f;

    /// <summary>Player.FindAutoLockAngle: an enemy within 36 px of the bow, 65 degrees of the aim and in sight is shot at whatever the
    /// aim. The other archer <paramref name="t"/> frames from now: on its course.</summary>
    Vector2 Locked(Vector2 dir, Vector2 from, bool isMe, int t)
    {
        if (!Homing) return dir;
        float best = LockReach * LockReach; var to = dir;
        for (int f = 0; f < (isMe ? foeCount : 1); f++)
        {
            ref readonly var it = ref (isMe ? ref foeStart[f] : ref meStart);
            var d = new Vector2(BotWorld.Delta(it.Pos.X + it.Speed.X * t - from.X, BotWorld.Width), BotWorld.Delta(it.Pos.Y + (it.OnGround ? 0f : it.Speed.Y * t) - from.Y, BotWorld.Height));
            float far = d.LengthSquared();
            if (far >= best || far <= 0f || !Locks(world, dir, from, d, far)) continue;
            best = far; to = d / MathF.Sqrt(far);
        }
        return to;
    }

    /// <summary>An enemy <paramref name="d"/> from the bow is within 65 degrees of the aim and in sight.</summary>
    static bool Locks(BotWorld world, Vector2 dir, Vector2 from, Vector2 d, float far)
    {
        float l = MathF.Sqrt(far);
        if ((d.X * dir.X + d.Y * dir.Y) / l < LockCone) return false;
        for (float s = 5f; s < l; s += 5f) if (world.SolidAt(BotWorld.WrapX(from.X + d.X * s / l), BotWorld.WrapY(from.Y + d.Y * s / l))) return false;
        return true;
    }

    /// <summary>The way an arrow leaves the bow at <paramref name="from"/> when an enemy stands at <paramref name="at"/>.</summary>
    internal static Vector2 LockOn(BotWorld world, Vector2 dir, Vector2 from, Vector2 at)
    {
        var d = new Vector2(BotWorld.Delta(at.X - from.X, BotWorld.Width), BotWorld.Delta(at.Y - from.Y, BotWorld.Height)); float far = d.LengthSquared();
        return far < LockReach * LockReach && far > 0f && Locks(world, dir, from, d, far) ? d / MathF.Sqrt(far) : dir;
    }

    /// <summary>An archer encased in a prism for <paramref name="frames"/> more frames (ModelsSpecials
    /// with Prism): <paramref name="who"/> -1 the bot, else enemy f (after AddFoe).</summary>
    internal void SetFrozen(int who, int frames)
    {
        if (Modelled(ArrowKind.Prism) != ArrowKind.Prism || frames <= 0) return;
        if (who < 0) meFrozen = frames; else if (who < foeCount) foeFrozen[who] = frames;
    }

    /// <summary>The flying arrow <paramref name="k"/> (AddArrow's index) is a prism (ModelsSpecials with Prism).</summary>
    internal void MarkPrism(int k)
    {
        if (k >= 0 && Modelled(ArrowKind.Prism) == ArrowKind.Prism) prismArrows |= 1u << k;
    }

    /// <summary>A trigger arrow shot by a live archer (ModelsSpecials with Trigger): its AddArrow
    /// index <paramref name="arrow"/> while flying (-1 when stuck) and where it is (stuck:
    /// <paramref name="at"/>); <paramref name="who"/>: the archers it can blast (bit 0 the bot, 1 + f
    /// enemy f; not its owner).</summary>
    internal void AddTrigger(int arrow, Vector2 at, uint who)
    {
        if (triggerCount >= MaxTriggers || Modelled(ArrowKind.Trigger) != ArrowKind.Trigger) return;
        triggerArrow[triggerCount] = arrow; triggerAt[triggerCount] = at; triggerWho[triggerCount] = who & ((2u << foeCount) - 1u);
        triggerCount++;
    }

    /// <summary>The bot's next shot fires a bomb's blast (its quiver's first arrow; ModelsBlasts).</summary>
    internal void SetShotBlast(BlastKind shot) => meShot = shot;

    /// <summary>The kind of the bot's next arrow (its quiver's first), kept when in ModelsSpecials.</summary>
    internal void SetShotKind(ArrowKind kind) { meShotKind = Modelled(kind); meShotRaw = kind; }

    /// <summary>A bramble patch deadly from frame <paramref name="from"/> of the horizon on
    /// (ModelsSpecials): a diamond of <paramref name="radius"/> around <paramref name="centre"/> (the
    /// arena's), or with radius 0 a box of half sizes <paramref name="half"/> (a piece of the game's Brambles).</summary>
    internal void AddBramble(Vector2 centre, int from, float radius, Vector2 half = default)
    {
        if (brambleCount >= MaxBrambles || from >= H) return;
        brambleCentre[brambleCount] = centre; brambleFrom[brambleCount] = Math.Max(0, from); brambleRadius[brambleCount] = radius; brambleHalf[brambleCount] = half;
        brambleCount++;
    }

    /// <summary>A lit bomb that goes off at frame <paramref name="frame"/> of the horizon (its
    /// archers' positions after that many + 1 steps; H or later: after the horizon) at
    /// <paramref name="centre"/>. Read only when ModelsBlasts is on.
    /// <paramref name="arrow"/>: the flying bomb's AddArrow index (a dodge that catches it defuses
    /// it), -1 for a stuck one.</summary>
    internal void AddBlast(Vector2 centre, int frame, BlastKind kind, int arrow = -1)
    {
        if (blastCount >= MaxBlasts || kind == BlastKind.None || frame < 0 || frame >= H + LateBlastFrames) return;
        blastCentre[blastCount] = centre; blastFrame[blastCount] = frame; blastSuper[blastCount] = kind == BlastKind.Super;
        blastArrow[blastCount] = arrow; blastCount++;
    }

    internal void AddPickup(Vector2 at, bool chest)
    {
        if (pickupCount >= MaxPickups) return;
        pickups[pickupCount] = at; pickupIsChest[pickupCount] = chest; pickupCount++;
    }

    /// <summary>Nearest arrow or chest to pick up (for the evaluation when the quiver is low).</summary>
    public bool NearestPickup(Vector2 from, out Vector2 at)
    {
        at = default; float best = float.MaxValue;
        for (int k = 0; k < pickupCount; k++)
        {
            float d = ArrowPath.Distance(from, pickups[k]);
            if (d < best) { best = d; at = pickups[k]; }
        }
        return best < float.MaxValue;
    }
}
