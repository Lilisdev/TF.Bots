using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>What the player plays on: touch pad, keyboard or controller; the one used last. The touch pad has its own rating; keyboard and controller have one
/// together, with the picture of the one used last (user, 1/1: « keyboard and controller is the same line, it is the last used which shows », « touchpad is a separate rating »).</summary>
static class Device
{
    static PlayerInput? last;

    /// <summary>Each update of the league's button and pages: who has just pressed something?</summary>
    internal static void Track()
    {
        PlayerInput? first = null, used = null;
        foreach (var i in MenuInput.MenuInputs)
        {
            if (i is not { Attached: true }) continue;
            first ??= i;
            if (i.MenuUp || i.MenuDown || i.MenuLeft || i.MenuRight || i.MenuConfirm || i.MenuStart || i.MenuBack || i.MenuAlt || i.MenuAlt2) used = i;
        }
        last = used ?? (last is { Attached: true } ? last : first);
    }

    /// <summary>"touch", "keyboard" or "controller", by the name the game gives the device (Hyperfold's touch pad is TOUCH GAMEPAD).</summary>
    internal static string Kind => last is KeyboardInput || Named("KEYBOARD") ? "keyboard" : Named("TOUCH") ? "touch" : "controller";
    static bool Named(string word) => last?.Name?.ToUpperInvariant().Contains(word) == true;

    /// <summary>The touch pad has a rating of its own; keyboard and controller share one (user, 1/1: « touchpad is a separate rating »).</summary>
    internal static bool Touch => Kind == "touch";
    /// <summary>A match is played on this one, whatever was pressed before.</summary>
    internal static void Hold(PlayerInput? device) { if (device != null) last = device; }

    // Ours, 9x7. '#' body, k dark, w white, r red: a phone held flat with its stick and button, keys, a controller.
    static readonly string[] TouchArt = [".#######.", "##kkkkk##", "#kwkkkkk#", "#wwwkkrk#", "#kwkkkkk#", "##kkkkk##", ".#######."],
        KeyboardArt = [".........", "#########", "#k#k#k#k#", "#########", "##kkkkk##", "#########", "........."],
        ControllerArt = [".........", ".##...##.", "#########", "#k#####r#", "#########", "##.....##", "#.......#"];
    internal const int Width = 9;

    /// <summary>The small picture of a device, by its kind; another word: nothing.</summary>
    internal static void Picture(string kind, float x, float y)
    {
        var art = kind switch { "keyboard" => KeyboardArt, "touch" => TouchArt, "controller" => ControllerArt, _ => [] };
        for (int r = 0; r < art.Length; r++)
            for (int c = 0; c < art[r].Length; c++)
                if (art[r][c] != '.') Draw.Rect((int)x + c, (int)y + r, 1f, 1f, art[r][c] switch { 'k' => new Color(40, 44, 62), 'w' => Color.White, 'r' => new Color(220, 60, 60), _ => new Color(190, 196, 206) });
    }
}
