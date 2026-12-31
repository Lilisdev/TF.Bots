using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>A bot's reaction time (user, 22/12): what another player does is known to the bot only that long after
/// it was applied in the game (not after it came over the network). The whole time holds for another player's dash and shots only; everything else is known
/// in half of it (user, 31/12: "Reaction time is only about other player dash inputs or shoot inputs, it is halved for everything else"). The time chosen is an average: how late the bot sees is
/// drawn within 5 ms of it, again and again (user, 31/12), then played to the nearest frame, 16.7 ms. The bot knows that it sees late, never how late; it may
/// anticipate, carrying what it sees some frames forward, by its own guess: an arrow flies on, a dodge goes on, a
/// runner keeps running. Its own archer and its own shots are known at once. 0 ms: nothing here is used.</summary>
internal static class BotEyes
{
    internal const int MaxMs = 500, Spread = 5, MaxFrames = 32;
    /// <summary>Frames before the delay is drawn again.</summary>
    internal const int Lasts = 15;
    /// <summary>The frames a bot anticipates when nothing says otherwise (BotParams.Anticipate; the networks have no say).</summary>
    internal const int Guess = 3;

    /// <summary>The delays an average stands for, in milliseconds: 50 is 45 to 55, 10 is 5 to 15, 0 is 0.</summary>
    internal static (int Least, int Most) Range(int ms) { int half = Math.Clamp(ms, 0, Spread); return (Math.Max(0, ms - half), Math.Max(0, ms) + half); }

    /// <summary>How late, in frames, a bot of that average sees at this frame. From the match and the seat, no Random: the same match gives the same.</summary>
    internal static int Draw(int ms, int match, int seat, int frame) => Frames(DrawMs(ms, match, seat, frame));

    /// <summary>How late, in frames, the same bot sees everything but another player's dash and shots: half as late.</summary>
    internal static int DrawHalf(int ms, int match, int seat, int frame) => Frames(DrawMs(ms, match, seat, frame) / 2);

    /// <summary>The delay drawn, in milliseconds.</summary>
    internal static double DrawMs(int ms, int match, int seat, int frame)
    {
        if (ms <= 0) return 0;
        uint h = 2166136261u;
        foreach (int v in stackalloc[] { match, seat, frame / Lasts }) { h = (h ^ (uint)v) * 16777619u; h ^= h >> 15; h *= 0x2c1b3c6du; h ^= h >> 13; }
        var (least, most) = Range(ms);
        return least + (most - least) * (h / 4294967296.0);
    }

    /// <summary>Game frames (60 a second) of a reaction time: 50 ms are 3, 100 ms are 6.</summary>
    internal static int Frames(double ms) => Math.Clamp((int)Math.Round(ms * 60 / 1000.0, MidpointRounding.AwayFromZero), 0, MaxFrames);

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
