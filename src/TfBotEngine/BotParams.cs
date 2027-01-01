using System;

namespace TF.Bots.Core;

/// <summary>Range a trained value may take (Bot.Arena's mutations stay inside it).</summary>
[AttributeUsage(AttributeTargets.Field)]
internal sealed class BotParamRangeAttribute : Attribute
{
    public readonly float Min, Max;
    public BotParamRangeAttribute(float min, float max) { Min = min; Max = max; }
}

/// <summary>Every tunable weight and constant of the search (BotSearch, BotBrain) and the
/// evaluation (BotEval) in one vector. The defaults are v0238 of a 60-generation Bot.Arena run on
/// the search of the movement review (10/12, docs/bot.md, "Movement review 10/12"; Versus levels,
/// seed 31), which replaces v2388; the mod always plays <see cref="Default"/>. Bot.Arena trains
/// copies of it (Bot.Arena/params.default.json is this vector as JSON).</summary>
internal sealed class BotParams
{
    public static readonly BotParams Default = new();

    // ---------------------------------------------------------------- search (BotSearch, BotBrain)
    /// <summary>A death at the end of the horizon (an earlier one is worse by DeathFrame a frame).</summary>
    [BotParamRange(-20000f, -3000f)] public float Death = -13464.565f;
    [BotParamRange(0f, 100f)] public float DeathFrame = 64.03473f;
    /// <summary>A kill now (a later one is worth KillFrame less a frame). 2500 since 12/12 (the league's
    /// "cautious" archetype, taken apart: the cheaper kill alone beat 4691.78: won 234 of 400 (seed 7) and 230 of 400 (seed 11) against it, 200 games a seed).</summary>
    [BotParamRange(500f, 5000f)] public float Kill = 2500f;
    /// <summary>A shot that hits a teammate, as a share of a death (0: free). In a team game a teammate
    /// is often in the line, so counting it as its own death (1.0, the behaviour before 13/12) made the
    /// bot stop shooting: 2v2 had half its games drawn, 0.08 kills a round. User 13/12: the team games
    /// should attack. duel --teams 2v2 --a <frac 0.3> vs 1.0 (200 games a seed) decides it.</summary>
    [BotParamRange(0f, 1f)] public float AllyHitFrac = 1f;
    /// <summary>In a team game, how much a kill gains per enemy left besides it: a kill in 2v2 (two
    /// enemies) is worth Kill × (1 + this), one in 1v1 Kill. User 13/12: the team games stood still
    /// (they chose to shoot in 0,2 % of their frames, half the matches drawn) because a kill in a
    /// 4-archer round ends nothing; this makes it worth what it flips. 0 = as a duel (the old
    /// behaviour), 1 = a 2v2 kill counts double.</summary>
    [BotParamRange(0f, 3f)] public float TeamKill = 0f;
    /// <summary>Team games: a round that drags makes the bots attack. After HurryFrames (a round's
    /// frames, 1,200 = 20 s) a kill is worth Kill × (1 + up to HurryKill), stepping up until
    /// HurryFrames × 2. 0 = off. A TowerFall round has no time limit, so without it a 2v2 round can
    /// go on for ever: without the miasma 232 of 240 rounds were drawn and the bots shot 1.9 times a
    /// round (docs/bot-coop.md). Only team games (ModelsAllies) use it, so 1v1 games do not change.</summary>
    [BotParamRange(0f, 3f)] public float HurryKill = 0f;
    [BotParamRange(0f, 10000f)] public float HurryFrames = 1200f;
    [BotParamRange(0f, 100f)] public float KillFrame = 100.0f;
    /// <summary>Pick pool: moves within Margin of the best.</summary>
    [BotParamRange(0f, 200f)] public float Margin = 112.78973f;
    /// <summary>Weight of the worst reply (the rest goes to the mean over replies).</summary>
    [BotParamRange(0f, 1f)] public float WorstWeight = 0.49826998f;
    /// <summary>A shot that kills in no reply (the arrow is given away).</summary>
    [BotParamRange(0f, 200f)] public float WastedShot = 200.0f;
    /// <summary>On top of WastedShot: the shot sticks in a wall within BotSearch.WallShotPx of
    /// the bot, unless the shot itself kills in some reply (docs/bot.md, "Wall shots (10/12)").
    /// Default 0: 30 to 3000 cut wall shots ~20× but scored 47.3 % against 0 on Versus seed 11
    /// (320 games), under the 48 % bar; train it or set it in a params file.</summary>
    [BotParamRange(0f, 2000f)] public float WallShot = 0f;
    /// <summary>Search cost: reply pruning. Candidates are first scored against the first
    /// AdaptiveReplies replies, and only the best AdaptiveKeep of them are scored against every
    /// reply. The pair results are cached per plan (pairStamp), so the second pass computes only the
    /// replies the first lacks. 0 = off (every candidate against every reply).
    /// Measured 13/12 (hf-ar, 96 matches, seeds 7/11): 10 % faster and 46 % against the live search
    /// head to head, so it is not a win: the per-candidate runs, not the reply pairs, are the cost.
    /// Kept as a tunable, off.</summary>
    [BotParamRange(0f, 17f)] public float AdaptiveReplies = 0f;
    /// <summary>Candidates kept for the full reply set when AdaptiveReplies is on.</summary>
    [BotParamRange(0f, 48f)] public float AdaptiveKeep = 6f;
    /// <summary>An enemy arrow caught by a dodge.</summary>
    [BotParamRange(0f, 200f)] public float CatchBonus = 5.770341f;
    /// <summary>The navigation's move toward the bot's goal (a bonus, not an order).</summary>
    [BotParamRange(0f, 200f)] public float NavBonus = 0.0f;

    // ---------------------------------------------------------------- evaluation (BotEval)
    /// <summary>Quiver value of 1, 2, 3 arrows, and of each arrow over 3.</summary>
    [BotParamRange(0f, 400f)] public float Quiver1 = 118.79295f;
    [BotParamRange(0f, 400f)] public float Quiver2 = 186.81795f;
    [BotParamRange(0f, 400f)] public float Quiver3 = 148.06894f;
    [BotParamRange(0f, 100f)] public float QuiverMore = 13.3050375f;
    /// <summary>Each arrow gained (picked up or caught) over the horizon.</summary>
    [BotParamRange(0f, 100f)] public float Gain = 100.0f;
    [BotParamRange(0f, 300f)] public float Chest = 55.26217f;
    /// <summary>A dodge spent (cooldown running at the end of the horizon).</summary>
    [BotParamRange(0f, 100f)] public float Cooldown = 95.499146f;
    /// <summary>Per pixel to the nearest pickup with 0 / 1 arrows.</summary>
    [BotParamRange(0f, 3f)] public float PickupDist0 = 1.6937164f;
    [BotParamRange(0f, 3f)] public float PickupDist1 = 0.4033907f;
    /// <summary>Per pixel from the arena's middle column (arenas whose side borders are closed only: BotWorld.WrapsX).</summary>
    [BotParamRange(0f, 0.5f)] public float Centre = 0.24015804f;
    /// <summary>On an enemy's clear line of fire while it has arrows (×LineFar beyond LineNear px).</summary>
    [BotParamRange(0f, 300f)] public float LineThreat = 278.806f;
    [BotParamRange(0f, 1f)] public float LineFar = 0.16008043f;
    [BotParamRange(20f, 320f)] public float LineNear = 290.67062f;
    /// <summary>On a clear line to the enemy while the bot has arrows.</summary>
    [BotParamRange(0f, 300f)] public float LineChance = 0.0f;
    /// <summary>Height over a close enemy (within StompDx px), per pixel, clamped to ±StompClamp.</summary>
    [BotParamRange(0f, 3f)] public float StompHeight = 2.5084295f;
    [BotParamRange(0f, 100f)] public float StompClamp = 58.275143f;
    [BotParamRange(0f, 100f)] public float StompDx = 0.0f;
    /// <summary>Per pixel to the enemy while armed (approach).</summary>
    [BotParamRange(0f, 1f)] public float Approach = 0.0f;
    /// <summary>Per pixel from an armed enemy while unarmed, up to KeepAwayCap px.</summary>
    [BotParamRange(0f, 1f)] public float KeepAway = 0.72277015f;
    [BotParamRange(0f, 320f)] public float KeepAwayCap = 190.27039f;
    /// <summary>Per pixel of room short of BotEval.MiasmaRoomPx between the archer and the
    /// miasma's nearest edge, BotEval.MiasmaLook frames after the horizon (docs/bot.md, "Miasma").
    /// Hand-set (not trained): up to 400 at the edge, under a death by far.</summary>
    [BotParamRange(0f, 30f)] public float MiasmaRoom = 10f;
    /// <summary>BotStrategy: points per frame of travel left to the chosen goal (0: no strategy), and the
    /// value of each strategy against the others.</summary>
    [BotParamRange(0f, 6f)] public float StratPull = 0f;
    [BotParamRange(0f, 1f)] public float StratChest = 0.6f;
    [BotParamRange(0f, 1f)] public float StratArrow = 1f;
    [BotParamRange(0f, 1f)] public float StratCentre = 0.1f;
    [BotParamRange(0f, 1f)] public float StratTop = 0.2f;
    [BotParamRange(0f, 1f)] public float StratSurvive = 0.6f;
    [BotParamRange(0f, 1f)] public float StratAttack = 0.4f;
    /// <summary>For going round the level, one stop after the other, always the same way (user, 28/12: DRIFT).</summary>
    [BotParamRange(0f, 1f)] public float StratTour = 0f;
    /// <summary>At 1 the search also tries Acrobat's moves (fewer jump dodges), the cancelled slide along the floor and the wall hyperdash.</summary>
    [BotParamRange(0f, 1f)] public float Skate = 0f;
    /// <summary>Rules of a constrained bot (user, 22/12), all off by default. NoShoot at 1: it never shoots,
    /// neither from the search nor as a reflex, and comes close whatever its quiver.</summary>
    [BotParamRange(0f, 1f)] public float NoShoot = 0f;
    /// <summary>At 1 it never jumps (user, 30/12: DRIFT): no jump, wall jump, climb or hyperdash. It goes up by dodges only, and still
    /// drops through a jump-through.</summary>
    [BotParamRange(0f, 1f)] public float NoJump = 0f;
    /// <summary>At 1 it dodges only into a hyperdash, or to catch an arrow (user, 30/12: SWIRL).</summary>
    [BotParamRange(0f, 1f)] public float NoPlainDodge = 0f;
    /// <summary>With a reaction time, never told how long: the frames by which the bot carries what it sees forward before it plans. 0: it plans on what it sees.</summary>
    [BotParamRange(0f, 12f)] public float Anticipate = 3f;
    /// <summary>At 1 the search also tries the long hyperdashes, dodge chains and jump dodges.</summary>
    [BotParamRange(0f, 1f)] public float Acrobat = 0f;
    /// <summary>Per pixel travelled over the horizon.</summary>
    [BotParamRange(0f, 10f)] public float Speed = 0f;
    /// <summary>At 1 it leaves the ground by a hyperdash or a dodge only: no plain jump, and no standing or
    /// walking either while its dodge is ready.</summary>
    [BotParamRange(0f, 1f)] public float HyperOnly = 0f;
    /// <summary>For a hyperdash (out of a dodge into a fast jump) over the horizon.</summary>
    [BotParamRange(0f, 2000f)] public float Hyper = 0f;
    /// <summary>Against each frame of the horizon where the archer hardly moves.</summary>
    [BotParamRange(0f, 100f)] public float Still = 0f;
    /// <summary>For falling out of the bottom of the arena (back in at the top) over the horizon; going back out of the top takes it back.</summary>
    [BotParamRange(0f, 2000f)] public float WrapDown = 0f;
    /// <summary>Per pixel: comes to the enemy until TauntNear px, then goes away until TauntFar px, and again.</summary>
    [BotParamRange(0f, 10f)] public float Taunt = 0f;
    [BotParamRange(10f, 100f)] public float TauntNear = 36f;
    [BotParamRange(40f, 200f)] public float TauntFar = 120f;
    /// <summary>Styles of 24/12 (user: RUMBLE takes height or rushes through the bottom to jump on heads; SWIRL makes long
    /// hyperdashes, shoots across them and shoots arrows down), all off by default. Per pixel over the nearest enemy, up to BotEval.HighPx.</summary>
    [BotParamRange(0f, 3f)] public float High = 0f;
    /// <summary>Not above the enemy: per pixel to the nearest place where the arena's bottom is open (back in at the top), up to BotEval.HolePx.</summary>
    [BotParamRange(0f, 3f)] public float Hole = 0f;
    /// <summary>Per pixel to an enemy without arrows: the time to go for its head.</summary>
    [BotParamRange(0f, 3f)] public float Hunt = 0f;
    /// <summary>Per pixel travelled sideways at a hyperdash's speed (over BotEval.HyperPx a frame) over the horizon.</summary>
    [BotParamRange(0f, 10f)] public float HyperFar = 0f;
    /// <summary>For a shot across the bot's own hyperdash that kills in some reply. Over 0 the search also tries the two shots
    /// across it that keep it going (BotMacro.Kind.ShootOn).</summary>
    [BotParamRange(0f, 600f)] public float Across = 0f;
    /// <summary>For each enemy arrow the bot's own shot meets head on (both fall). Over 0 the search models these meetings.</summary>
    [BotParamRange(0f, 600f)] public float Tink = 0f;
    /// <summary>The search ends its lines where nobody dies with the shipped value network
    /// (BotValueNet.Shipped, docs/bot.md, "NNUE leaf evaluation"), blended with BotEval. Not a
    /// trained weight (Bot.Arena's JSON holds floats only). On since 11/12 (61.5 % / 59.5 % against
    /// the search without it, 200 games on seeds 7 and 11).</summary>
    public bool LeafNet = true;

    public BotParams Clone() => (BotParams)MemberwiseClone();

    /// <summary>Upper bound of any pair's score for the search's cut-off: not trained, it follows
    /// Kill (6 000 with the default kill of 3 000, as before).</summary>
    public float MaxPairScore => Math.Max(6000f, 2f * Kill);
}
