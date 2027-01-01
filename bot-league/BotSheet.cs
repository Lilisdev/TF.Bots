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
    internal readonly List<Ladder.BotVersion> Versions;
    /// <summary>What a person meets it at: the reaction time whose rating is the closest to theirs. Null: not rated.</summary>
    internal readonly Ladder.Rung? Foe;
    internal readonly string Record;
    /// <summary>The player won a match against it.</summary>
    internal readonly bool Beaten;
    readonly int? nodes;
    /// <summary>The CPU it asks (user, 1/1: « Cpu asked by bots should be seen in bot league »; « CPU is something a tfbot must declare »), or a
    /// variant's; "" when the loader does not say (before TF.BotLoader 0.4.25).</summary>
    internal string Cpu(int? variant = null) => (variant ?? nodes) is int n and > 0 ? $"CPU {Math.Max(1, n / 1000)}K/S" : "";
    internal readonly string Installed;
    /// <summary>How many of its versions the league rates (user, 1/1: "in the Roster we should see how many versions of the bot there is in the league"; « reaction IS a version »).</summary>
    internal int Rated => Versions.Count(v => v.Rated != null);

    internal LeagueBot(string id, string name, string author, string about, string version, (int X, int Y) head, int? nodes)
    {
        this.nodes = nodes; Installed = version; Head = head; Id = id; Name = Panels.Printable(name); About = Panels.Printable(about).ToUpperInvariant();
        Author = Panels.Printable(AuthorShown(author)).ToUpperInvariant() is { Length: > 0 } by ? by : "UNKNOWN";
        if (Bots.Look(id, -1) is { } look && look >= 0 && look < ArcherData.Archers.Length)
            (Card, Armed, Tint) = (ArcherData.Archers[look].Portraits.NotJoined, ArcherData.Archers[look].Portraits.Joined, ArcherData.Archers[look].ColorA);
        Versions = Ladder.Versions(LeagueMod.Ranks, id, version);
        Foe = Ladder.Pick(LeagueMod.Level.Target, Versions.Where(v => v.Fightable).Select(v => v.Rated!), new HashSet<string> { id }, null);
        var (won, lost) = LeagueMod.Level.Record(id);
        Beaten = won > 0;
        Record = $"YOU {won} - {lost} AGAINST IT";
    }

    /// <summary>Our bots' files name the account, Lilisdev; the page says Lili (user, 31/12: « write "By Lili" instead of by Lilisdev »).</summary>
    static string AuthorShown(string author) => string.Equals(author.Trim(), "Lilisdev", StringComparison.OrdinalIgnoreCase) ? "Lili" : author;

}

/// <summary>The sheet of a bot, over the page (user, 31/12: "you can click A to get more info and all the versions of this bot and its ratings").
/// CONFIRM fights it, BACK comes back to the page.</summary>
sealed class BotSheet : Entity
{
    /// <summary>The place of the drawing, in the panel at the left.</summary>
    const int ArtX = 10, ArtY = 13, ArtWidth = 100, ArtHeight = 200;
    const int Left = 130, RightEdge = 310, Rows = 7;
    /// <summary>The right edges of the columns: reaction time, CPU, then the rating at the edge of the panel.</summary>
    const float ReactionAt = 226f, CpuAt = 266f;
    readonly Challenge page;
    readonly LeagueBot bot;
    readonly string[] about;
    /// <summary>The version chosen, and the first one seen.</summary>
    int at, first;
    int wait = 10, ticks;
    Ladder.BotVersion On => bot.Versions[at];
    /// <summary>The bot drawn for this place, not chosen yet and chosen (its file's <c>large</c>; user, 1/1: ECHO's). Confirmed, the second one is seen a moment before the match, as in the choice of the archers.</summary>
    readonly Subtexture? free, chosen;
    const int Moment = 45;
    int going;

    internal BotSheet(Challenge page, LeagueBot bot)
    {
        this.page = page; this.bot = bot;
        Depth = -1000001;
        about = bot.About.Length == 0 ? [] : Calc.SplitLines(bot.About, TFGame.Font, RightEdge - Left).Take(4).ToArray();
        at = Math.Max(0, bot.Versions.FindIndex(v => v.Fightable && v.Rated == bot.Foe)); Follow();
        chosen = Bots.Large(bot.Id, true); free = Bots.Large(bot.Id, false) ?? chosen;
        if (chosen != null) LeagueMod.Say($"bot sheet: {bot.Name} drawn large".ToLowerInvariant());
        LeagueMod.Say($"bot sheet: {bot.Name} by {bot.Author}; {string.Join("; ", bot.Versions.Select(Said))}; {bot.Record}; on {Said(On)}".ToLowerInvariant());
    }

    public override void Update()
    {
        base.Update();
        ticks++;
        if (going > 0) { if (--going == 0) Fight(); return; }
        if (wait > 0) { wait--; return; }
        if (MenuInput.Down && at + 1 < bot.Versions.Count) Move(1);
        else if (MenuInput.Up && at > 0) Move(-1);
        else if (MenuInput.Confirm)
        {
            if (!On.Fightable) Sounds.ui_invalid.Play();
            else if (chosen != free) { going = Moment; Sounds.ui_click.Play(); LeagueMod.Say($"bot sheet: {bot.Name} chosen".ToLowerInvariant()); }
            else Fight();
        }
        else if (MenuInput.Back)
        {
            Sounds.ui_clickBack.Play(); Scene.Remove(this); page.Resume();
            LeagueMod.Say("bot sheet: back");
        }
    }

    void Fight() { Scene.Remove(this); Match.Choose(On.Rated!); page.Fight(); }

    void Move(int by) { at += by; Follow(); Sounds.ui_move1.Play(); LeagueMod.Say("bot sheet: on " + Said(On).ToLowerInvariant()); }
    /// <summary>The list moves only as far as the version chosen needs.</summary>
    void Follow() => first = Math.Clamp(first, Math.Max(0, at - Rows + 1), at);

    /// <summary>A version in the log: its number, its reaction time, its CPU, its rating.</summary>
    string Said(Ladder.BotVersion v) => $"version {v.Number}{(v.Here ? " installed" : "")}" + (v.Rated is { } r ? $", reaction {Ladder.FramesOf(r.ReactionMs)}, {bot.Cpu(r.Nodes)}, rating {Ladder.Text(r.Rating)}" : ", not rated");

    public override void Render()
    {
        Draw.Rect(0f, 0f, 320f, 240f, Panels.Behind);
        base.Render();
        Panels.Panel(0, 3, 120, 220);
        Panels.Panel(120, 3, 200, 220);
        DrawArt();
        Panels.Text(Panels.Fit(bot.Name, RightEdge - Left, 2f), Left, 13f, bot.Tint, 2f);
        Panels.Text(Panels.Fit("BY " + bot.Author, RightEdge - Left), Left, 29f, Panels.Grey);
        for (int i = 0; i < about.Length; i++) Panels.Text(about[i], Left, 42f + 9f * i, Color.White);
        Panels.Text(bot.Record, Left, 83f, Panels.Gold);
        if (On.Fightable && Match.Easy(On.Rated!)) Panels.Right("NO WIN STREAK", RightEdge, 83f, Panels.Grey);
        Draw.Rect(Left, 94f, RightEdge - Left, 1f, new Color(70, 64, 90));
        // One line a version: its number, its reaction time, its CPU, its rating.
        Panels.Text("VERSION", Left, 98f, Panels.Grey); Panels.Right("REACTION", ReactionAt, 98f, Panels.Grey); Panels.Right("CPU", CpuAt, 98f, Panels.Grey); Panels.Right("RATING", RightEdge, 98f, Panels.Grey);
        int shown = Math.Min(Rows, bot.Versions.Count - first);
        for (int i = 0; i < shown; i++)
        {
            var v = bot.Versions[first + i]; bool on = first + i == at; float y = 108f + 10f * i; var color = on ? Panels.Gold : v.Fightable ? Color.White : Panels.Grey;
            if (on) Draw.Rect(Left - 2, y - 1f, RightEdge - Left + 4, 9f, new Color(60, 48, 20));
            Panels.Text(Panels.Fit(Panels.Printable(v.Number).ToUpperInvariant(), 52f), Left, y, color);
            if (v.Rated is not { } r) { Panels.Right("NOT RATED", RightEdge, y, color); continue; }
            Panels.ReactionRight(r.ReactionMs, ReactionAt, y, color);
            Panels.Right(bot.Cpu(r.Nodes).Replace("CPU ", "").Replace("/S", ""), CpuAt, y, color);
            Panels.Right(Ladder.Text(r.Rating), RightEdge, y, color);
        }
        if (bot.Versions.Count > Rows) Panels.Right($"{at + 1} OF {bot.Versions.Count}", RightEdge, 180f, Panels.Grey);
        Panels.Text("FEWER FRAMES: FASTER", Left, 180f, Panels.Grey);
        Panels.Text(Panels.Fit("INSTALLED: " + Panels.Printable(bot.Installed).ToUpperInvariant(), RightEdge - Left), Left, 190f, Panels.Gold);
        if (On.Fightable)
        {
            Draw.Rect(Left, 202f, RightEdge - Left, 12f, Panels.Selected(ticks));
            const string fight = "FIGHT THIS VERSION";
            Draw.TextJustify(TFGame.Font, fight, new Vector2((int)((Left + RightEdge - TFGame.Font.MeasureString(fight).X) / 2f), 205f), Color.Black, Vector2.Zero);
        }
        else Panels.Centred(On.Rated == null ? "NOT RATED: NO MATCH" : On.Here ? "TOO FAST: PLAY IT IN VERSUS" : "NOT INSTALLED", (Left + RightEdge) / 2f, 205f, Panels.Grey);
        Panels.Help((On.Fightable ? "CONFIRM: FIGHT   " : "") + (bot.Versions.Count > 1 ? "UP/DOWN: VERSION   " : "") + "BACK");
    }

    // A drawing made for this place as it is; else the whole card, as large as the place allows (user, 1/1: « you can use 100x200 in bot details »):
    // a card of 60x120 fills the 100x200 exactly, five thirds as large. Before, half of it was shown twice as large.
    void DrawArt()
    {
        Draw.Rect(ArtX, ArtY, ArtWidth, ArtHeight, new Color(38, 34, 52));
        if (((going > 0 ? chosen : free) ?? bot.Armed ?? bot.Card) is { } art)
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
