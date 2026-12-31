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
    internal static void Panel(int x, int y, int width, int height, string title = "")
    {
        MenuPanel.DrawPanel(x, y, width, height);
        if (title.Length == 0) return;
        int w = (int)TFGame.Font.MeasureString(title).X;
        Draw.Rect(x + (width - w) / 2 - 4, y, w + 8, 9f, Color.Black);
        Text(title, x + (width - w) / 2, y + 1, Gold);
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

    /// <summary>The head on a bot's card (60x120), as large as the place; a bot without a look of its own has its place in grey.</summary>
    internal static void Head(Subtexture? card, int x, int y, int width, int height)
    {
        Draw.Rect(x, y, width, height, new Color(38, 34, 52));
        if (card != null) Draw.Texture(card, new Rectangle(Math.Max(0, (card.Width - width) / 2), 11, Math.Min(width, card.Width), Math.Min(height, card.Height - 11)), new Vector2(x, y), Color.White);
    }

    internal static void Frame(int x, int y, int width, int height, Color color, bool thick = false)
    {
        Draw.HollowRect(x, y, width, height, color);
        if (thick) Draw.HollowRect(x + 1, y + 1, width - 2, height - 2, color);
    }

    /// <summary>What a bot's file says, in the letters the game's font has: a file may say anything (QUIVER's has "·"), and a letter the font lacks
    /// stops the drawing. Accents are taken off, anything else the font lacks becomes a space.</summary>
    internal static string Printable(string text)
    {
        var plain = new System.Text.StringBuilder();
        foreach (char c in text.Normalize(System.Text.NormalizationForm.FormD))
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                plain.Append(TFGame.Font.Characters.Contains(c) ? c : ' ');
        return System.Text.RegularExpressions.Regex.Replace(plain.ToString(), " {2,}", " ").Trim();
    }
}
