using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>A bot's reaction time, in game frames (user, 22/12, then 31/12: "lets make reaction time in frames rather"). Another player's dash and shots
/// are known to the bot only that many frames after they were applied in the game (not after they came over the network); everything else in half of
/// them (user, 31/12: "Reaction time is only about other player dash inputs or shoot inputs, it is halved for everything else"): an odd number of
/// frames gives a half that is one frame shorter and one frame longer in turn. Nothing is drawn: a frame is the finest step the game has. The bot knows
/// that it sees late, never how late; it may anticipate, carrying what it sees some frames forward, by its own guess: an arrow flies on, a dodge goes on,
/// a runner keeps running. Its own archer and its own shots are known at once. 0: nothing here is used. Other mods and the files still say milliseconds.</summary>
internal static class BotEyes
{
    internal const int MaxMs = 500, MaxFrames = 32;
    /// <summary>The frames a bot anticipates when nothing says otherwise (BotParams.Anticipate; the networks have no say).</summary>
    internal const int Guess = 3;

    /// <summary>Game frames (60 a second) of a reaction time: 50 ms are 3, 100 ms are 6.</summary>
    internal static int Frames(double ms) => Math.Clamp((int)Math.Round(ms * 60 / 1000.0, MidpointRounding.AwayFromZero), 0, MaxFrames);
    /// <summary>The milliseconds a number of frames is written as: 1 is 17, 3 is 50.</summary>
    internal static int Ms(int frames) => (int)Math.Round(frames * 1000 / 60.0, MidpointRounding.AwayFromZero);

    /// <summary>How late, in frames, a bot of that reaction time sees another player's dash and shots: always an even number of frames, so that its
    /// half is whole (user, 31/12: « reaction time is always 2 multiple, as it is halved for most information full for dash and shooting »).
    /// An odd number goes up to the next even one: 50 ms (3 frames) is 4, 17 ms is 2.</summary>
    internal static int Draw(int ms) => ms <= 0 ? 0 : Even(Frames(ms));
    /// <summary>The next even number of frames, or the same.</summary>
    internal static int Even(int frames) => Math.Min(frames + (frames & 1), MaxFrames);

    /// <summary>How late, in frames, the same bot sees everything else: half as late. The frame no longer matters (kept for the callers).</summary>
    internal static int DrawHalf(int ms, int frame) => Draw(ms) / 2;

    internal struct Arrow
    {
        public Vector2 Pos, Speed; public float Counter; public ArrowKind Kind; public bool Flying;
        /// <summary>Owner: a seat (below 0: nobody). Fuse: frames to its blast (-1: none).</summary>
        public int Owner, Age, Fuse, Bounces, Drill, TurnCd;
    }

    /// <summary>One frame of an archer nobody tells us more about: it goes on with what it was visibly doing.</summary>
    internal static void Carry(BotWorld w, ref SimArcher a)
    {
        var i = new SimInput { MoveX = Math.Abs(a.Speed.X) > 0.5f ? Math.Sign(a.Speed.X) : 0, Shoot = a.Aiming, Jump = a.Speed.Y < 0f && a.CanVarJump };
        if (a.Ledge) i.MoveX = a.Facing;
        else if (a.Ducking) { i.MoveX = 0; i.MoveY = 1; }
        BotSim.Step(w, ref a, i, out _);
    }

    /// <summary>One frame of an arrow. <paramref name="stuck"/>: it stopped in this frame. False: its fuse ended
    /// (it is gone). <paramref name="targets"/>: the archers it may seek.</summary>
    internal static bool Carry(BotWorld w, ref Arrow a, ReadOnlySpan<Vector2> targets, out bool stuck)
    {
        stuck = false;
        if (a.Flying)
        {
            a.Age++;
            if (a.Age > 0 && !BotSpecials.Fly(w, a.Kind, ref a.Pos, ref a.Speed, ref a.Counter, ref a.Bounces, ref a.Drill, a.Age, targets, ref a.TurnCd)) { a.Flying = false; stuck = true; }
        }
        return a.Fuse < 0 || --a.Fuse >= 0;
    }

    /// <summary>Something that vanished this near to the bot's own archer: the bot took it, it knows.</summary>
    internal static bool Mine(Vector2 me, Vector2 at) => ArrowPath.Distance(me, at) < 30f;
}
