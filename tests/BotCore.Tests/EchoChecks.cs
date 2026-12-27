using System;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>ECHO's choices on the buttons, without the game: a bow that is drawn on a press only.</summary>
static class EchoChecks
{
    internal static void Run(Action<bool, string> check)
    {
        // SHOOT pressed in a dodge of three decisions: the press is lost. A network that sees it held holds on, one that sees it free presses.
        var h = new EchoHands(); bool held = false, aiming = false; int drawn = -1;
        for (int t = 0; t < 10 && drawn < 0; t++)
        {
            bool now = h.Shoot(true, held, aiming, 0.99);
            if (now && !held && t >= 3) { aiming = true; drawn = t; }
            held = now;
        }
        check(drawn is >= 3 and <= 6, $"ECHO: a SHOOT lost in a dodge is let go and pressed again (drawn at {drawn})");
        h = default; bool kept = true; for (int t = 0; t < 20; t++) kept &= h.Shoot(true, t > 0, t > 0, EchoHands.LetGo);
        check(kept, "ECHO: a drawn bow stays drawn as long as it is chosen");
        check(!h.Shoot(false, true, true, 0.99), "ECHO: letting go shoots at once");
        // A network that always answers "held": the aims last as the recorded player's did (half of them 2 frames, nine in ten 4 at most).
        var r = new Random(1); int aims = 4000, decisions = 0; h = default;
        for (int n = 0; n < aims; n++) { h.Shoot(true, false, false, r.NextDouble()); do decisions++; while (h.Shoot(true, true, true, r.NextDouble()) && decisions < 10 * aims); }   // never let go: the check fails, it does not run for ever
        check(h.Shoot(true, false, false, 0) && decisions / (double)aims is > 2.1 and < 2.4, $"ECHO: a drawn bow is let go as often as the player's ({decisions / (double)aims:0.00} decisions an aim)");
        // The recorded player's usual dodge: pressed, pressed again two frames later, held ten frames in all.
        h = default; bool one = h.Dodge(true, 2, out bool first), two = h.Dodge(true, 2, out bool second); int rows = 2; bool more = false;
        while (h.Dodge(false, 2, out bool again)) { rows++; more |= again; }
        // The same still scene, round after round (25/12: the same draws came back at each round's start).
        var mind = new EchoMind(AnyMap.EchoNet(2)); var w = new BotWorld(new bool[768], new bool[768]); var a = new SimArcher { Pos = new Vector2(100, 100), Arrows = 3 };
        string Round()
        {
            mind.Begin(7919); mind.Reset(); var s = new System.Text.StringBuilder(); var scene = new NeuralScene { World = w, Me = a };
            for (int k = 0; k < 40; k++) { mind.See(w, a, ArrowKind.Normal, null, a, ArrowKind.Normal, null); var b = mind.Decide(scene, false, out _); s.Append(b.MoveX).Append(b.MoveY).Append(b.Jump).Append(b.Shoot); }
            return s.ToString();
        }
        check(Round() != Round(), "ECHO: a new round has draws of its own");
        check(one && two && !first && second && !more && rows == EchoHands.DodgeHold / 2, $"ECHO: a second dodge press cuts the first short, the button held {rows * 2} frames");
    }
}
