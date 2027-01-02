using System;
using System.Linq;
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

    /// <summary>The room for the device's own icon (user, 2/1: « 30x20 max »): the game's are 26x18.</summary>
    internal const int Width = 30, Height = 20;

    /// <summary>The icon the game itself shows for the device used last, in the middle of its room (user, 2/1: « why controller icon is so different from the one in the game ? »).</summary>
    internal static void Icon(float x, float y)
    {
        if (last?.Icon is not { } icon) return;
        float scale = Math.Min(1f, Math.Min(Width / (float)icon.Width, Height / (float)icon.Height));
        Draw.Texture(icon, new Vector2(x + (int)((Width - icon.Width * scale) / 2f), y + (int)((Height - icon.Height * scale) / 2f)), Color.White, scale);
    }

    // For a person on a touch pad, seen from a device without one: ours, 9x7. '#' body, k dark, w white, r red.
    static readonly string[] TouchArt = [".#######.", "##kkkkk##", "#kwkkkkk#", "#wwwkkrk#", "#kwkkkkk#", "##kkkkk##", ".#######."];
    internal const int SmallWidth = 13;

    /// <summary>In a line of a list, 9 pixels high: the game's icon of that kind of device at half its size; another word: nothing.</summary>
    internal static void Small(string kind, float x, float y)
    {
        var icon = kind switch
        {
            "keyboard" => TFGame.MenuAtlas["controls/keyboard/icon"],
            "controller" => TFGame.MenuAtlas["controls/xb360/player1"],
            "touch" => MenuInput.MenuInputs.FirstOrDefault(i => i?.Name?.ToUpperInvariant().Contains("TOUCH") == true)?.Icon,
            _ => null,
        };
        // A quarter of a pixel back: one source pixel in two is then taken at its middle, the same ones everywhere.
        if (icon != null) { Draw.Texture(icon, new Vector2((int)x - 0.25f + (SmallWidth - icon.Width / 2) / 2, (int)y - 1.25f + (9 - icon.Height / 2) / 2), Color.White, 0.5f); return; }
        if (kind != "touch") return;
        for (int r = 0; r < TouchArt.Length; r++)
            for (int c = 0; c < TouchArt[r].Length; c++)
                if (TouchArt[r][c] != '.') Draw.Rect((int)x + 2 + c, (int)y + r, 1f, 1f, TouchArt[r][c] switch { 'k' => new Color(40, 44, 62), 'w' => Color.White, 'r' => new Color(220, 60, 60), _ => new Color(190, 196, 210) });
    }
}
