using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>The page before a match (user, 31/12: "there is a page with information about the bot you are about to challenge, and also you rank and your
/// human rank in the league and your rating, win streak etc"). LEFT and RIGHT turn to the page of every other bot of the league (user, 31/12: "on peut voir
/// les pages de chaque bot et leur créateur, description, etc"). CONFIRM fights the bot of the first page, BACK comes back to BOT LEAGUE.</summary>
sealed class Challenge : Entity
{
    // A whole page, not a window over the menu (user, 31/12: « the bot league page is not a popup »).
    const int Width = 320, Height = 240;
    static readonly Color Gold = Calc.HexToColor("FFDC6B");
    readonly MainMenu menu;
    readonly MenuItem? from;
    readonly Ladder.Rung foe;
    readonly string foeName;
    /// <summary>The bot to fight first, then the others, strongest first.</summary>
    readonly List<Sheet> sheets = new();
    readonly string[] mine;
    int at, wait = 12;
    internal static bool Shown { get; private set; }

    sealed record Sheet(string Id, string Name, string Author, string[] About, Subtexture? Face, Color Tint, string Ratings, string Record);

    Challenge(MainMenu menu, MenuItem? from, Ladder.Rung foe)
    {
        this.menu = menu; this.from = from; this.foe = foe;
        Depth = -1000000; Position = new Vector2(160f, 120f);
        var me = LeagueMod.Level;
        var names = Bots.Labels(); var about = Bots.About(); var authors = Bots.Authors();
        var here = Bots.Names().Keys.ToHashSet();
        var rated = LeagueMod.Ranks.Where(r => here.Contains(r.Id)).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.OrderBy(r => r.ReactionMs).ToList());
        int Strength(string id) => rated[id].Where(r => r.ReactionMs >= Ladder.LeastReaction).Select(r => r.Rating).DefaultIfEmpty(0).Max();
        foreach (var id in new[] { foe.Id }.Concat(rated.Keys.Where(k => k != foe.Id).OrderByDescending(Strength).ThenBy(k => k, StringComparer.Ordinal)))
        {
            string name = Printable(names.TryGetValue(id, out var l) ? l : id);
            string text = Printable(about.TryGetValue(id, out var a) ? a : "").ToUpperInvariant();
            Subtexture? face = null; var tint = Color.White;
            if (Bots.Look(id, -1) is { } look && look >= 0 && look < ArcherData.Archers.Length) { face = ArcherData.Archers[look].Portraits.NotJoined; tint = ArcherData.Archers[look].ColorA; }
            var (won, lost) = me.Record(id);
            string ratings = rated.TryGetValue(id, out var rs) ? string.Join("  ", rs.Select(r => $"{Ladder.FramesText(r.ReactionMs)} {Ladder.Text(r.Rating)}")) : "NOT RATED";
            sheets.Add(new(id, name, authors.TryGetValue(id, out var by) && Printable(AuthorShown(by)) is { Length: > 0 } author ? author.ToUpperInvariant() : "UNKNOWN",
                text.Length == 0 ? [] : Calc.SplitLines(text, TFGame.Font, Width - 30).Take(3).ToArray(), face, tint, ratings, $"YOU {won} - {lost} AGAINST IT"));
        }
        foeName = sheets[0].Name;
        var met = LeagueMod.Ranks.Where(r => r.ReactionMs >= Ladder.LeastReaction && here.Contains(r.Id)).ToList();
        int rank = 1 + met.Count(r => r.Rating > me.Rating);
        string human = League.HumanRank is { } h ? Printable(Safe(() => h(me.Rating)) ?? "-") : "-";
        var (w, lo) = me.Record(foe.Id);
        mine =
        [
            .. me.Placing ? new[] { $"PLACEMENT MATCH {me.Matches + 1} OF {Ladder.Placements}", $"YOUR RATING AND RANK: AFTER {Ladder.Placements} MATCHES" }
                : [$"YOUR RATING {Ladder.Text(me.Rating)}", $"LEAGUE RANK {rank} OF {met.Count + 1}   HUMAN RANK {human}"],
            $"WIN STREAK {me.Streak}   BEST {me.BestStreak}",
            $"WON {me.Wins} OF {me.Matches}   AGAINST {foeName}  {w} - {lo}",
        ];
        LeagueMod.Say($"page: {foeName} at {foe.ReactionMs} ms, rating {Ladder.Text(foe.Rating)}; " + string.Join("; ", mine).ToLowerInvariant());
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

    /// <summary>Our bots' files name the account, Lilisdev; the page says Lili (user, 31/12: « write "By Lili" instead of by Lilisdev »).</summary>
    internal static string AuthorShown(string author) => string.Equals(author.Trim(), "Lilisdev", StringComparison.OrdinalIgnoreCase) ? "Lili" : author;

    static string? Safe(Func<string?> f) { try { return f(); } catch { return null; } }

    internal static bool Open(MainMenu menu, MenuItem? from)
    {
        if (Shown || Match.Chosen is not { } foe) return false;
        menu.Add(new Challenge(menu, from, foe));
        return true;
    }

    public override void Added()
    {
        base.Added();
        Shown = true; menu.CanAct = false;
        foreach (var item in menu.Layers.Values.SelectMany(x => x.GetList<MenuItem>())) item.Selected = false;
    }

    public override void Removed() { base.Removed(); Shown = false; }

    public override void Update()
    {
        base.Update();
        if (wait > 0) { wait--; return; }
        if (MenuInput.Right || MenuInput.Left)
        {
            at = (at + (MenuInput.Right ? 1 : sheets.Count - 1)) % sheets.Count; Sounds.ui_move1.Play();
            var s = sheets[at];
            LeagueMod.Say($"page {at + 1} of {sheets.Count}: {s.Name} by {s.Author}; {s.Ratings}; {s.Record}".ToLowerInvariant());
        }
        else if (MenuInput.Confirm)
        {
            Sounds.ui_click.Play(); menu.Remove(this);
            bool started = false;
            try { started = Match.Start(menu); }
            catch (Exception e) { LeagueMod.Say("the match does not start: " + e); }
            if (!started) Back(false);
        }
        else if (MenuInput.Back) { Sounds.ui_clickBack.Play(); menu.Remove(this); Back(true); }
    }

    void Back(bool asked)
    {
        menu.CanAct = true;
        if (from != null) from.Selected = true;
        else if (menu.Layers.Values.SelectMany(x => x.GetList<MenuItem>()).FirstOrDefault(i => i is BotLeagueButton) is { } b) b.Selected = true;
        if (!asked) Sounds.ui_invalid.Play();
        LeagueMod.Say(asked ? "page: back" : "page: the match does not start");
    }

    public override void Render()
    {
        Draw.Rect(0f, 0f, 320f, 240f, new Color(12, 10, 20));
        Draw.Rect(0f, 0f, 320f, 26f, new Color(28, 22, 44));
        Draw.Rect(0f, 214f, 320f, 26f, new Color(28, 22, 44));
        base.Render();
        var s = sheets[at];
        float top = Y - Height / 2f, x = X - Width / 2f + 20f;
        Draw.OutlineTextCentered(TFGame.Font, at == 0 ? "BOT LEAGUE: NEXT MATCH" : $"BOT LEAGUE: BOT {at + 1} OF {sheets.Count}", new Vector2(X, top + 14f), Gold, Color.Black);
        // Its head and shoulders only: the whole portrait would go over the lines below.
        if (s.Face != null) Draw.Texture(s.Face, new Rectangle(0, 0, s.Face.Width, Math.Min(s.Face.Height, 66)), new Vector2(x, top + 36f), Color.White);
        float tx = s.Face != null ? x + s.Face.Width + 10f : x;
        Draw.OutlineTextJustify(TFGame.Font, s.Name, new Vector2(tx, top + 42f), s.Tint, Color.Black, Vector2.Zero, 2f);
        Draw.OutlineTextJustify(TFGame.Font, "BY " + s.Author, new Vector2(tx, top + 62f), Color.LightGray, Color.Black, Vector2.Zero);
        if (at == 0)
        {
            Draw.OutlineTextJustify(TFGame.Font, $"RATING {Ladder.Text(foe.Rating)}", new Vector2(tx, top + 74f), Color.White, Color.Black, Vector2.Zero);
            Draw.OutlineTextJustify(TFGame.Font, $"REACTION {Ladder.FramesText(foe.ReactionMs)}", new Vector2(tx, top + 86f), Color.White, Color.Black, Vector2.Zero);
        }
        else Draw.OutlineTextJustify(TFGame.Font, s.Record, new Vector2(tx, top + 74f), Color.White, Color.Black, Vector2.Zero);
        for (int i = 0; i < s.About.Length; i++) Draw.OutlineTextCentered(TFGame.Font, s.About[i], new Vector2(X, top + 114f + 10f * i), Color.LightGray, Color.Black);
        string[] lines = at == 0 ? mine : ["RATINGS BY REACTION, IN FRAMES", s.Ratings];
        for (int i = 0; i < lines.Length; i++) Draw.OutlineTextCentered(TFGame.Font, lines[i], new Vector2(X, top + 152f + 11f * i), Color.White, Color.Black);
        Draw.OutlineTextCentered(TFGame.Font, $"< > BOTS   CONFIRM: FIGHT {foeName}   BACK: MENU", new Vector2(X, top + Height - 12f), Gold, Color.Black);
    }
}
