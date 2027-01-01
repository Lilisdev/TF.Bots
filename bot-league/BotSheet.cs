using BotRating;
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>A bot of the league, as its page and its sheet show it.</summary>
sealed class LeagueBot
{
    internal readonly string Id, Name, Author, About;
    /// <summary>Its card without and with its weapon in hand; null: it has no look of its own.</summary>
    internal readonly Subtexture? Card, Armed;
    internal readonly (int X, int Y) Head;
    internal readonly Color Tint = Color.White;
    internal readonly List<(string Version, bool Here, List<Ladder.Rung> Ratings)> Versions;
    /// <summary>What a person meets it at: the reaction time whose rating is the closest to theirs. Null: not rated.</summary>
    internal readonly Ladder.Rung? Foe;
    internal readonly string Record;
    /// <summary>The player won a match against it.</summary>
    internal readonly bool Beaten;
    readonly int? nodes;
    /// <summary>The CPU it asks (user, 1/1: « Cpu asked by bots should be seen in bot league »), or a variant's; "" when the loader does not say. A network
    /// or a ported bot counts no search: no number would be true.</summary>
    internal string Cpu(int? variant = null) => (nodes == 0 ? null : variant ?? nodes) is int n ? $"CPU {n / 1000}K/S" : nodes == 0 ? "CPU: NO SEARCH" : "";
    internal string Installed => Versions[0].Version;
    /// <summary>How many of its versions (and variants) the league rates (user, 1/1: "in the Roster we should see how many versions of the bot there is in the league").</summary>
    /// <summary>What the league rates of this bot: each version at each reaction time is one (user, 1/1: « reaction IS a version »).</summary>
    internal int Rated => Versions.Sum(v => v.Ratings.Count);

    internal LeagueBot(string id, string name, string author, string about, string version, (int X, int Y) head, int? nodes)
    {
        this.nodes = nodes; Head = head; Id = id; Name = Panels.Printable(name); About = Panels.Printable(about).ToUpperInvariant();
        Author = Panels.Printable(AuthorShown(author)).ToUpperInvariant() is { Length: > 0 } by ? by : "UNKNOWN";
        if (Bots.Look(id, -1) is { } look && look >= 0 && look < ArcherData.Archers.Length)
            (Card, Armed, Tint) = (ArcherData.Archers[look].Portraits.NotJoined, ArcherData.Archers[look].Portraits.Joined, ArcherData.Archers[look].ColorA);
        Versions = Ladder.Versions(LeagueMod.Ranks, id, version);
        Foe = Ladder.Pick(LeagueMod.Level.Target, Versions[0].Ratings, new HashSet<string> { id }, null);
        var (won, lost) = LeagueMod.Level.Record(id);
        Beaten = won > 0;
        Record = $"YOU {won} - {lost} AGAINST IT";
    }

    /// <summary>Our bots' files name the account, Lilisdev; the page says Lili (user, 31/12: « write "By Lili" instead of by Lilisdev »).</summary>
    static string AuthorShown(string author) => string.Equals(author.Trim(), "Lilisdev", StringComparison.OrdinalIgnoreCase) ? "Lili" : author;

    internal static string Ratings(List<Ladder.Rung> ratings) => ratings.Count == 0 ? "NOT RATED" : string.Join("  ", ratings.Select(r => $"{Ladder.FramesText(r.ReactionMs)} {Ladder.Text(r.Rating)}"));
}

/// <summary>The sheet of a bot, over the page (user, 31/12: "you can click A to get more info and all the versions of this bot and its ratings").
/// CONFIRM fights it, BACK comes back to the page.</summary>
sealed class BotSheet : Entity
{
    /// <summary>The place of the drawing, in the panel at the left.</summary>
    const int ArtX = 10, ArtY = 13, ArtWidth = 100, ArtHeight = 200;
    const int Left = 130, RightEdge = 310, Rows = 7, Columns = 4;
    readonly Challenge page;
    readonly LeagueBot bot;
    readonly string[] about;
    /// <summary>The reaction times of the table: all four rated, 0 to 6 frames (1/1: the 6 frames one was cut off).</summary>
    readonly List<int> reactions;
    /// <summary>Under the installed version, how sure its ratings are: two that differ by less may be the same (user, 1/1: « how come swirl wirh more reaction time is better ? »).</summary>
    readonly bool margins;
    /// <summary>The reaction times a person may fight it at, and the one chosen: first the one the league would give.</summary>
    readonly List<Ladder.Rung> foes;
    int foeAt;
    Ladder.Rung? Foe => foes.Count > 0 ? foes[foeAt] : null;
    int wait = 10, ticks, first;

    internal BotSheet(Challenge page, LeagueBot bot)
    {
        this.page = page; this.bot = bot;
        Depth = -1000001;
        about = bot.About.Length == 0 ? [] : Calc.SplitLines(bot.About, TFGame.Font, RightEdge - Left).Take(4).ToArray();
        reactions = bot.Versions.SelectMany(v => v.Ratings).Select(r => r.ReactionMs).Distinct().OrderBy(ms => ms).Take(Columns).ToList();
        foes = bot.Foe == null ? [] : bot.Versions[0].Ratings.Where(r => r.ReactionMs >= Ladder.LeastReaction).ToList();
        foeAt = Math.Max(0, foes.IndexOf(bot.Foe!));
        margins = bot.Versions[0].Ratings.Any(r => r.Margin != null);
        LeagueMod.Say($"bot sheet: {bot.Name} by {bot.Author}; {bot.Cpu()}; ".ToLowerInvariant() + string.Join("; ", bot.Versions.Select(v => $"version {v.Version}{(v.Here ? " installed" : "")}: {LeagueBot.Ratings(v.Ratings)}")).ToLowerInvariant()
            + (margins ? "; margins " + string.Join(" ", bot.Versions[0].Ratings.Select(r => r.Margin is int m ? Ladder.Text(m) : "-")) : "")
            + $"; {bot.Record}; ".ToLowerInvariant() + (bot.Foe is { } foe ? $"fight at {foe.ReactionMs} ms" : "no fight"));
    }

    public override void Update()
    {
        base.Update();
        ticks++;
        if (wait > 0) { wait--; return; }
        if (MenuInput.Down && first + Shown < bot.Versions.Count) { first++; Sounds.ui_move1.Play(); }
        else if (MenuInput.Up && first > 0) { first--; Sounds.ui_move1.Play(); }
        else if ((MenuInput.Left || MenuInput.Right) && foes.Count > 1)
        {
            foeAt = (foeAt + (MenuInput.Left ? foes.Count - 1 : 1)) % foes.Count; Sounds.ui_move1.Play();
            LeagueMod.Say($"bot sheet: fight at {Foe!.ReactionMs} ms, rating {Ladder.Text(Foe.Rating)}");
        }
        else if (MenuInput.Confirm)
        {
            if (Foe is { } foe) { Scene.Remove(this); Match.Choose(foe); page.Fight(); }
            else Sounds.ui_invalid.Play();
        }
        else if (MenuInput.Back)
        {
            Sounds.ui_clickBack.Play(); Scene.Remove(this); page.Resume();
            LeagueMod.Say("bot sheet: back");
        }
    }

    public override void Render()
    {
        Draw.Rect(0f, 0f, 320f, 240f, Panels.Behind);
        base.Render();
        Panels.Panel(0, 3, 120, 220);
        Panels.Panel(120, 3, 200, 220);
        DrawArt();
        Panels.Text(Panels.Fit(bot.Name, RightEdge - Left, 2f), Left, 13f, bot.Tint, 2f);
        string cpu = bot.Cpu(); float cpuWidth = cpu == "" ? 0f : TFGame.Font.MeasureString(cpu).X + 6f;
        Panels.Text(Panels.Fit("BY " + bot.Author, RightEdge - Left - cpuWidth), Left, 29f, Panels.Grey);
        Panels.Right(cpu, RightEdge, 29f, Color.White);
        for (int i = 0; i < about.Length; i++) Panels.Text(about[i], Left, 42f + 9f * i, Color.White);
        Panels.Text(bot.Record, Left, 83f, Panels.Gold);
        if (Foe is { } weak && Match.Easy(weak)) Panels.Right("NO WIN STREAK", RightEdge, 83f, Panels.Grey);
        Draw.Rect(Left, 94f, RightEdge - Left, 1f, new Color(70, 64, 90));
        Panels.Text("VERSIONS", Left, 98f, Panels.Gold);
        // Over the columns, what they are: the rating at each reaction time (a number of frames and a stopwatch).
        if (reactions.Count > 0) Panels.Right("RATING BY REACTION", RightEdge, 98f, Panels.Grey);
        for (int c = 0; c < reactions.Count; c++) Panels.ReactionRight(reactions[c], Column(c), 107f, Panels.Grey);
        int under = Under, shown = Shown;
        for (int i = 0; i < shown; i++)
        {
            var (version, here, ratings) = bot.Versions[first + i]; float y = 117f + 10f * (i + (i > 0 ? under : 0)); var color = here ? Panels.Gold : Color.White;
            if (here) Draw.Rect(Left - 2, y - 1f, RightEdge - Left + 4, 9f, new Color(60, 48, 20));
            Panels.Text(Panels.Fit(Panels.Printable(version).ToUpperInvariant(), 52f), Left, y, color);
            if (ratings.Count == 0) Panels.Right("NOT RATED", RightEdge, y, Panels.Grey);
            else for (int c = 0; c < reactions.Count; c++) Panels.Right(ratings.Find(r => r.ReactionMs == reactions[c]) is { } r ? Ladder.Text(r.Rating) : "-", Column(c), y, color);
        }
        if (under > 0)
        {
            Panels.Text("MARGIN", Left, 127f, Panels.Grey);
            for (int c = 0; c < reactions.Count; c++) if (bot.Versions[0].Ratings.Find(r => r.ReactionMs == reactions[c])?.Margin is int m) Panels.Right("+-" + Ladder.Text(m), Column(c), 127f, Panels.Grey);
        }
        if (reactions.Count > 0 && shown + under < Rows) Panels.Text("FEWER FRAMES: IT REACTS FASTER", Left, 181f, Panels.Grey);
        Panels.Text(Panels.Fit("INSTALLED: " + Panels.Printable(bot.Installed).ToUpperInvariant(), RightEdge - Left), Left, 191f, Panels.Gold);
        if (Scrolls) Panels.Right($"{first + 1}-{first + shown} OF {bot.Versions.Count}", RightEdge, 191f, Panels.Grey);
        if (Foe is { } foe)
        {
            Draw.Rect(Left, 202f, RightEdge - Left, 12f, Panels.Selected(ticks));
            string fight = (foes.Count > 1 ? "< " : "") + $"FIGHT IT, RATED {Ladder.Text(foe.Rating)}, AT ";
            float width = TFGame.Font.MeasureString(fight).X + Panels.ReactionWidth(foe.ReactionMs), at = (int)((Left + RightEdge - width) / 2f);
            Draw.TextJustify(TFGame.Font, fight, new Vector2(at, 205f), Color.Black, Vector2.Zero);
            string n = Ladder.FramesOf(foe.ReactionMs).ToString(); float nx = at + (int)TFGame.Font.MeasureString(fight).X;
            Draw.TextJustify(TFGame.Font, n, new Vector2(nx, 205f), Color.Black, Vector2.Zero);
            if (foes.Count > 1) Draw.TextJustify(TFGame.Font, " >", new Vector2(at + width, 205f), Color.Black, Vector2.Zero);
            Panels.Stopwatch(nx + (int)TFGame.Font.MeasureString(n).X + 2, 204f, Color.Black, outline: false);   // on the gold button: no outline, as the words
        }
        // Rated at 0 frames only (a bot that reads the game as it is, as NOVA): people never meet it in the league, but VERSUS has it (critique 1/1).
        else if (bot.Versions[0].Ratings.Count > 0) Panels.Centred("0 FRAMES ONLY: PLAY IT IN VERSUS", (Left + RightEdge) / 2f, 205f, Panels.Grey);
        else Panels.Centred("NOT RATED: NO MATCH AGAINST IT", (Left + RightEdge) / 2f, 205f, Panels.Grey);
        Panels.Help((bot.Foe != null ? "CONFIRM: FIGHT   " : "") + (foes.Count > 1 ? "LEFT/RIGHT: REACTION   " : "") + (Scrolls ? "UP/DOWN: VERSIONS   " : "") + "BACK");
    }

    /// <summary>The line of the margins, under the installed version: one version less is shown with it.</summary>
    int Under => margins && first == 0 ? 1 : 0;
    int Shown => Math.Min(Rows - Under, bot.Versions.Count - first);
    bool Scrolls => bot.Versions.Count + (margins ? 1 : 0) > Rows;

    float Column(int c) => RightEdge - 32f * (reactions.Count - 1 - c);

    // A drawing made for this place as it is; else the whole card, as large as the place allows (user, 1/1: « you can use 100x200 in bot details »):
    // a card of 60x120 fills the 100x200 exactly, five thirds as large. Before, half of it was shown twice as large.
    void DrawArt()
    {
        Draw.Rect(ArtX, ArtY, ArtWidth, ArtHeight, new Color(38, 34, 52));
        if ((bot.Armed ?? bot.Card) is { } art)
        {
            if (art.Width == ArtWidth && art.Height == ArtHeight) Draw.Texture(art, new Vector2(ArtX, ArtY), Color.White);
            else
            {
                float scale = Math.Min(ArtWidth / (float)art.Width, ArtHeight / (float)art.Height);
                Draw.Texture(art, new Rectangle(0, 0, art.Width, art.Height), new Vector2((int)(ArtX + (ArtWidth - art.Width * scale) / 2), (int)(ArtY + (ArtHeight - art.Height * scale) / 2)), Color.White, scale);
            }
        }
        else Panels.Centred("NO PICTURE", ArtX + ArtWidth / 2f, ArtY + ArtHeight / 2f, Panels.Grey);
        Panels.Frame(ArtX, ArtY, ArtWidth, ArtHeight, bot.Tint);
    }
}
