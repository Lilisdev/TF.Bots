namespace TF.Bots.Core;

/// <summary>Quest: an archer out of lives may take one of another's, with a button. A bot that never pressed it stayed dead for the rest
/// of the game.</summary>
internal static class BotLives
{
    /// <summary>It takes one, but never the other's last. The game takes it from the first seat that has any, so that is the one that counts.</summary>
    internal static bool Takes(bool may, int[] lives)
    {
        if (!may) return false;
        foreach (int left in lives) if (left > 0) return left > 1;
        return false;
    }
}
