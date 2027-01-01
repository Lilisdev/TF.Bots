using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>When a bot sets off the trigger arrows it shot: the button sets off all of them at once, so it is worth it when an
/// enemy is in a blast and neither the bot nor a teammate is. Whatever its brain: no brain has an output for that button.</summary>
internal static class BotTriggers
{
    /// <summary>The explosion hurts from the update after the press: who is in it must be there now and a frame later.</summary>
    static bool Caught(BotWorld w, Vector2 blast, in SimArcher a, bool push)
    {
        var next = new Vector2(BotWorld.WrapX(a.Pos.X + a.Speed.X), BotWorld.WrapY(a.Pos.Y + a.Speed.Y));
        // Sure of an enemy: in it at both. Safe for a friend: out of even the push at both.
        return push
            ? BotBlast.Pushes(w, blast, a.Pos, false, a.Ducking) || BotBlast.Pushes(w, blast, next, false, a.Ducking)
            : BotBlast.Kills(w, blast, a.Pos, false, a.Ducking) && BotBlast.Kills(w, blast, next, false, a.Ducking);
    }

    /// <summary>One of <paramref name="friends"/> (the bot among them) is in or beside a blast.</summary>
    public static bool Hurts(BotWorld w, ReadOnlySpan<Vector2> blasts, ReadOnlySpan<SimArcher> friends)
    {
        foreach (var b in blasts) foreach (var f in friends) if (Caught(w, b, f, true)) return true;
        return false;
    }

    public static bool Worth(BotWorld w, ReadOnlySpan<Vector2> blasts, ReadOnlySpan<SimArcher> friends, ReadOnlySpan<SimArcher> foes)
    {
        foreach (var b in blasts) foreach (var f in foes) if (Caught(w, b, f, false)) return !Hurts(w, blasts, friends);
        return false;
    }
}
