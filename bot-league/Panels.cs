using BotRating;
using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>What the page of the league and the sheet of a bot are drawn with: the game's stone panels, its font, the bots' cards.</summary>
static class Panels
{
    /// <summary>A small crown: this bot was beaten.</summary>
    internal static void Crown(int x, int y)
    {
        Draw.Rect(x - 1, y - 1, 9f, 7f, Color.Black);
        foreach (int k in new[] { 0, 3, 6 }) Draw.Rect(x + k, y, 1f, 3f, Gold);
        Draw.Rect(x + 1, y + 1, 1f, 2f, Gold); Draw.Rect(x + 5, y + 1, 1f, 2f, Gold);
        Draw.Rect(x, y + 3, 7f, 2f, Gold);
    }

    internal static readonly Color Gold = Calc.HexToColor("FFDC6B"), Grey = Calc.HexToColor("A8A8B8"), Behind = new(12, 10, 20);

    /// <summary>The colour of what is selected: it blinks, slowly.</summary>
    internal static Color Selected(int ticks) => ticks / 12 % 2 == 0 ? Gold : Color.White;

    /// <summary>The game's panel, its title over the top edge. The game draws it by tens of pixels, 60 at least.</summary>
    /// <param name="atLeft">The title at the panel's left, not centred: the site's settings button covers the screen's top right corner (Hyperfold, 1/1).</param>
    internal static void Panel(int x, int y, int width, int height, string title = "", bool atLeft = false)
    {
        MenuPanel.DrawPanel(x, y, width, height);
        if (title.Length == 0) return;
        int w = (int)TFGame.Font.MeasureString(title).X, from = atLeft ? x + 6 : x + (width - w) / 2;
        Draw.Rect(from - 4, y, w + 8, 9f, Color.Black);
        Text(title, from, y + 1, Gold);
    }

    internal static void Text(string text, float x, float y, Color color, float scale = 1f) => Draw.OutlineTextJustify(TFGame.Font, text, new Vector2(x, y), color, Color.Black, Vector2.Zero, scale);
    internal static void Right(string text, float x, float y, Color color) => Text(text, x - (int)TFGame.Font.MeasureString(text).X, y, color);
    internal static void Centred(string text, float x, float y, Color color, float scale = 1f) => Text(text, (int)(x - TFGame.Font.MeasureString(text).X * scale / 2f), y, color, scale);

    /// <summary>As much of the text as the width takes.</summary>
    internal static string Fit(string text, float width, float scale = 1f)
    {
        while (text.Length > 0 && TFGame.Font.MeasureString(text).X * scale > width) text = text[..^1];
        return text.TrimEnd();
    }

    internal static void Help(string text)
    {
        Draw.Rect(0f, 226f, 320f, 14f, new Color(28, 22, 44));
        Centred(text, 160f, 229f, Gold);
    }

    /// <summary>The head on a bot's card (60x120), in the middle of the place (user, 1/1: « les miniatures ne sont toujours pas centrées sur les têtes »).
    /// Where it is comes from the bot's file. <paramref name="covered"/>: the rows at the bottom of the place under the bot's name, the head is above them.
    /// Beyond the card's edge, the card's own dark.</summary>
    internal static void Head(Subtexture? card, (int X, int Y) head, int x, int y, int width, int height, int covered = 0)
    {
        Draw.Rect(x, y, width, height, card == null ? new Color(38, 34, 52) : new Color(24, 23, 33));
        if (card == null) return;
        int left = head.X - width / 2, top = Math.Max(0, head.Y - (height - covered) / 2);
        int from = Math.Max(0, left), to = Math.Min(card.Width, left + width);
        Draw.Texture(card, new Rectangle(from, top, to - from, Math.Min(height, card.Height - top)), new Vector2(x + from - left, y), Color.White);
    }

    /// <summary>A small stopwatch, the sign of a reaction time (user, 1/1: "find a small icon for reaction time and place the number of frames in front of it").</summary>
    static readonly string[] Watch = ["..###..", "...#...", ".#####.", "#..#..#", "#..##.#", "#.....#", "#.....#", ".#####."];
    internal const int WatchWidth = 7;
    internal static void Stopwatch(float x, float y, Color color, bool outline = true)
    {
        int left = (int)x, top = (int)y;
        for (int pass = outline ? 0 : 1; pass < 2; pass++)
            for (int r = 0; r < Watch.Length; r++)
                for (int c = 0; c < WatchWidth; c++)
                    if (Watch[r][c] == '#')
                    {
                        if (pass == 0) Draw.Rect(left + c - 1, top + r - 1, 3, 3, Color.Black);
                        else Draw.Rect(left + c, top + r, 1, 1, color);
                    }
    }
    /// <summary>A reaction time: its number of frames, then the stopwatch. Its width.</summary>
    internal static float ReactionWidth(int ms) => TFGame.Font.MeasureString(Ladder.FramesOf(ms).ToString()).X + 2 + WatchWidth;
    internal static void Reaction(int ms, float x, float y, Color color)
    {
        string n = Ladder.FramesOf(ms).ToString();
        Text(n, x, y, color);
        Stopwatch(x + (int)TFGame.Font.MeasureString(n).X + 2, y - 1, color);
    }
    internal static void ReactionRight(int ms, float right, float y, Color color) => Reaction(ms, right - ReactionWidth(ms), y, color);

    internal static void Frame(int x, int y, int width, int height, Color color, bool thick = false)
    {
        Draw.HollowRect(x, y, width, height, color);
        if (thick) Draw.HollowRect(x + 1, y + 1, width - 2, height - 2, color);
    }

    /// <summary>What a bot's file says, in the letters the game's font has: a file may say anything (QUIVER's has "·"), and a letter the font lacks
    /// stops the drawing. Accents are taken off, anything else the font lacks becomes a space.</summary>
    internal static string Printable(string text)
    {
        // Drawn each frame for the same few texts: made once (critique 1/1).
        if (printed.TryGetValue(text, out var done)) return done;
        if (printed.Count > 512) printed.Clear();
        return printed[text] = MakePrintable(text);
    }
    static readonly System.Collections.Generic.Dictionary<string, string> printed = new();

    static string MakePrintable(string text)
    {
        var plain = new System.Text.StringBuilder();
        foreach (char c in text.Normalize(System.Text.NormalizationForm.FormD))
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                plain.Append(TFGame.Font.Characters.Contains(c) ? c : ' ');
        return System.Text.RegularExpressions.Regex.Replace(plain.ToString(), " {2,}", " ").Trim();
    }
}
