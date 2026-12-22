using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>A bot's reaction time (user, 22/12): what another player does is known to the bot only that long after
/// it was applied in the game (not after it came over the network). The bot then sees the others as they were, and
/// carries that view forward to now by itself: an arrow already seen flies on, a dodge already seen goes on, a
/// runner keeps running. What a player did since stays hidden. Its own archer and its own shots are known at once.
/// 0 ms: nothing here is used.</summary>
internal static class BotEyes
{
    internal const int MaxMs = 500, MaxFrames = 30;

    /// <summary>Game frames (60 a second) of a reaction time: 50 ms are 3, 100 ms are 6.</summary>
    internal static int Frames(int ms) => Math.Clamp((int)Math.Round(ms * 60 / 1000.0, MidpointRounding.AwayFromZero), 0, MaxFrames);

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

    /// <summary>The same arrow, carried forward and as it is now (a seeking one may differ a little).</summary>
    internal static bool Same(in Arrow a, in Arrow b) => a.Kind == b.Kind && a.Owner == b.Owner && ArrowPath.Distance(a.Pos, b.Pos) < 8f;

    /// <summary>Something that vanished this near to the bot's own archer: the bot took it, it knows.</summary>
    internal static bool Mine(Vector2 me, Vector2 at) => ArrowPath.Distance(me, at) < 30f;
}
