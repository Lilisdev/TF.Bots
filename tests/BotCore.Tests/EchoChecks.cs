using System;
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
            bool now = h.Shoot(true, held, aiming);
            if (now && !held && t >= 3) { aiming = true; drawn = t; }
            held = now;
        }
        check(drawn is >= 3 and <= 6, $"ECHO: a SHOOT lost in a dodge is let go and pressed again (drawn at {drawn})");
        h = default; bool kept = true; for (int t = 0; t < 20; t++) kept &= h.Shoot(true, t > 0, t > 0);
        check(kept, "ECHO: a drawn bow stays drawn as long as it is chosen");
        check(!h.Shoot(false, true, true), "ECHO: letting go shoots at once");
        // The recorded player's usual dodge: pressed, pressed again two frames later, held ten frames in all.
        h = default; bool one = h.Dodge(true, 2, out bool first), two = h.Dodge(true, 2, out bool second); int rows = 2; bool more = false;
        while (h.Dodge(false, 2, out bool again)) { rows++; more |= again; }
        check(one && two && !first && second && !more && rows == EchoHands.DodgeHold / 2, $"ECHO: a second dodge press cuts the first short, the button held {rows * 2} frames");
    }
}
