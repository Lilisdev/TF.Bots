namespace TF.Bots.Core;

/// <summary>What ECHO's choices become on the buttons, where the recorded player had more buttons than a bot: two for the dodge, so
/// that a second press cuts a dodge short while the first is still held. One call a decision.</summary>
internal struct EchoHands
{
    /// <summary>The choice "dodge" is a press; the recorded players then hold the button (half of them 10 frames or more), and the
    /// network learned with that button seen held.</summary>
    internal const int DodgeHold = 10;
    /// <summary>Decisions SHOOT may stay held while the bow is not drawn.</summary>
    internal const int Undrawn = 2;

    int left, undrawn;
    /// <summary>Frames the dodge button is still held.</summary>
    internal readonly int DodgeLeft => left;

    /// <summary>The dodge button. <paramref name="again"/>: chosen while held, so pressed anew: the game then ends the dodge.</summary>
    internal bool Dodge(bool chosen, int frames, out bool again)
    {
        again = chosen && left > 0;
        if (left > 0) { left -= frames; return true; }
        if (chosen) left = DodgeHold - frames;
        return chosen;
    }

    /// <summary>The SHOOT button. The game draws the bow on a press only, and not in a dodge: a press lost there, held on by a network
    /// that sees it held, would never shoot. It is let go, for the network to press again.</summary>
    internal bool Shoot(bool chosen, bool heldBefore, bool aiming)
    {
        if (!chosen || !heldBefore || aiming) { undrawn = 0; return chosen; }
        if (++undrawn < Undrawn) return true;
        undrawn = 0; return false;
    }
}
