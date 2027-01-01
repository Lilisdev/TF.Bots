using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>What the page of the league and the sheet of a bot are drawn with: the game's stone panels, its font, the bots' cards.</summary>
static class Panels
{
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

    /// <summary>The head on a bot's card (60x120), as large as the place, centred on the head itself (user, 1/1: « les miniatures des bots ne sont pas
    /// toutes centrés sur les têtes »); a bot without a look of its own has its place in grey.</summary>
    internal static void Head(Subtexture? card, int x, int y, int width, int height)
    {
        Draw.Rect(x, y, width, height, new Color(38, 34, 52));
        if (card == null) return;
        var (cx, middle) = HeadOf(card);
        // A little above the middle: the bot's name is written over the bottom of the place.
        int left = Math.Clamp(cx - width / 2, 0, Math.Max(0, card.Width - width)), from = Math.Clamp(middle - height / 2 + 3, 0, Math.Max(0, card.Height - height));
        Draw.Texture(card, new Rectangle(left, from, Math.Min(width, card.Width), Math.Min(height, card.Height - from)), new Vector2(x, y), Color.White);
    }

    static readonly System.Collections.Generic.Dictionary<Subtexture, (int X, int Middle)> heads = new();

    /// <summary>Where the head is on a card: the middle of what differs from the card's background in the 24 rows below the first such row, and that
    /// row. Read once from the picture's pixels; the card's middle and row 11 (as before) when they cannot be read.</summary>
    internal static (int X, int Middle) HeadOf(Subtexture card)
    {
        if (heads.TryGetValue(card, out var known)) return known;
        var head = (card.Width / 2, 11 + 20);
        try
        {
            var r = card.Rect; var px = new Color[r.Width * r.Height];
            card.Texture.Texture2D.GetData(0, r, px, 0, px.Length);
            head = HeadIn(px, r.Width, r.Height) ?? head;
        }
        catch (Exception e) { LeagueMod.Say("bot card not read: " + e.GetType().Name); }
        return heads[card] = head;
    }

    /// <summary>The same, on the pixels themselves (row after row): the head runs from the first row with ink down to where the shoulders widen it
    /// (half again as wide as its top, or 60 rows); its middle row and column are given, and the place is centred on them (1/1: the first version
    /// showed only the hair).</summary>
    internal static (int X, int Top)? HeadIn(Color[] px, int width, int height)
    {
        var back = px[0];
        bool Ink(Color c) => c.A > 128 && Math.Abs(c.R - back.R) + Math.Abs(c.G - back.G) + Math.Abs(c.B - back.B) > 60 || back.A <= 128 && c.A > 128;
        int top = -1, narrow = 0, end = -1; long sum = 0; int n = 0;
        for (int y = 0; y < height; y++)
        {
            int l = -1, r = -1;
            for (int x = 0; x < width; x++) if (Ink(px[y * width + x])) { if (l < 0) l = x; r = x; }
            if (l < 0) { if (top >= 0 && y - top > 12) { end = y; break; } continue; }
            if (top < 0) top = y;
            int w = r - l + 1;
            if (y - top < 10) narrow = Math.Max(narrow, w);
            else if (w > narrow * 3 / 2 + 6 || y - top >= 60) { end = y; break; }
            for (int x = l; x <= r; x++) if (Ink(px[y * width + x])) { sum += x; n++; }
        }
        if (top < 0 || n == 0) return null;
        if (end < 0) end = Math.Min(height, top + 60);
        return ((int)(sum / n), (top + end) / 2);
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
