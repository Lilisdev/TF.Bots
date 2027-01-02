using BotRating;
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>The page of BOT LEAGUE (user, 31/12: "you need a page with multiple panels. Bot roster. top 10 bots, top 10 humans"; 1/1: "it should be top100"): the player and its next
/// match, the best bots, the best people, every bot of this device. The D-pad goes from one to the other; CONFIRM starts the next match, or opens the
/// sheet of a bot; BACK comes back to the menu.</summary>
sealed class Challenge : Entity
{
    enum Place { Play, Top, Humans, Roster }
    /// <summary>Ranks listed, and the rows of them seen at once.</summary>
    const int Best = 100, Lines = 10, Across = 5, Down = 2;
    readonly MainMenu menu;
    readonly MenuItem? from;
    Ladder.Rung foe = null!;
    /// <summary>Every bot of this device that plays Versus: the rated ones first, best first.</summary>
    List<LeagueBot> roster = null!;
    List<(LeagueBot Bot, int Rating)> top = null!;
    /// <summary>Null: no mod knows the people's ratings.</summary>
    List<(string Name, int Rating, string Device)>? humans;
    /// <summary>The device the page was made for.</summary>
    string device = "";
    LeagueBot next = null!;
    string[] mine = null!;
    Place place = Place.Play;
    int topAt, humanAt, rosterAt, topFrom, humanFrom, wait = 12, ticks;
    internal static bool Shown { get; private set; }

    Challenge(MainMenu menu, MenuItem? from, Ladder.Rung foe)
    {
        this.menu = menu; this.from = from; this.foe = foe;
        Depth = -1000000;
        Fill();
    }

    /// <summary>All that depends on the player's rating: the touch pad has its own.</summary>
    void Fill()
    {
        device = Device.Kind;
        var me = LeagueMod.Level;
        var names = Bots.Names(); var about = Bots.About(); var authors = Bots.Authors(); var versions = Bots.Versions(); var heads = Bots.Heads();
        var best = Ladder.Top(Ladder.Installed(LeagueMod.Ranks, versions));
        var bots = names.ToDictionary(n => n.Key, n => new LeagueBot(n.Key, n.Value, authors[n.Key], about[n.Key], versions[n.Key], heads.GetValueOrDefault(n.Key, (30, 27))));
        top = best.Take(Best).Select(b => (bots[b.Id], b.Rating)).ToList();
        roster = best.Select(b => bots[b.Id]).Concat(bots.Values.Where(b => best.All(x => x.Id != b.Id)).OrderBy(b => b.Name, StringComparer.Ordinal)).ToList();
        next = bots[foe.Id];
        humans = Safe(() => League.HumanBoard?.Invoke() ?? League.HumanTop?.Invoke().Select(h => (h.Name, h.Rating, "")).ToList())?.Take(Best)
            .Select(h => (Panels.Printable(h.Name ?? "").ToUpperInvariant(), h.Rating, h.Device ?? "")).ToList();
        string human = me.Placing ? "-" : Panels.Printable(Safe(() => League.HumanRankOn != null ? League.HumanRankOn(me.Skill.Rating, Device.Touch) : League.HumanRank?.Invoke(me.Skill.Rating)) ?? "-");
        mine =
        [
            me.Placing ? $"PLACEMENT {me.Matches}/{Ladder.Placements}" : $"RATING {Ladder.Text(me.Skill.Rating)}  BEST {Ladder.Text(me.BestRating)}",
            me.Placing ? "TO FIND YOUR LEVEL" : $"HUMAN RANK {human}",
            $"WIN STREAK {me.Streak}  BEST {me.BestStreak}",
            $"WON {me.Wins} OF {me.Matches}",
        ];
        LeagueMod.Say($"you on {device}: {string.Join("; ", mine)}".ToLowerInvariant());
        LeagueMod.Say($"page: next match {next.Name} at {foe.ReactionMs} ms, rating {Ladder.Text(foe.Rating)}, cpu {Ladder.Cpu(foe.Instructions)}; ".ToLowerInvariant() + string.Join("; ", mine).ToLowerInvariant()
            + $"; top bots {string.Join(", ", top.Select(b => $"{b.Bot.Name} {Ladder.Text(b.Rating)}"))}; top humans {(humans == null ? "not connected" : humans.Count)}; roster {roster.Count}; versions {string.Join(", ", roster.Where(b => b.Rated > 1).Select(b => $"{b.Name} {b.Rated}"))}".ToLowerInvariant());
    }

    static T? Safe<T>(Func<T?> f) where T : class { try { return f(); } catch (Exception e) { LeagueMod.Say("the people's ranks: " + e.Message); return null; } }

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
        ticks++; Device.Track();
        if (device != Device.Kind && Match.Redraw() is { } other)
        {
            bool apart = (device == "touch") != Device.Touch;
            foe = other; Fill();
            if (place == Place.Humans && (humans == null || humanAt >= humans.Count)) (place, humanAt, humanFrom) = (Place.Play, 0, 0);
            // The touch pad has its own next match: shown first, PLAY pressed again starts it.
            if (apart && place == Place.Play && MenuInput.Confirm) return;
        }
        if (wait > 0) { wait--; return; }
        var was = (place, topAt, humanAt, rosterAt);
        if (MenuInput.Left) GoLeft();
        else if (MenuInput.Right) GoRight();
        else if (MenuInput.Up) GoUp();
        else if (MenuInput.Down) GoDown();
        else if (MenuInput.Confirm)
        {
            if (place == Place.Play) { Match.Ask(); Match.Choose(foe); Fight(); return; }
            if (place == Place.Humans) { Sounds.ui_invalid.Play(); return; }   // a person has no sheet
            Sounds.ui_click.Play();
            Active = false;   // still drawn, under the sheet: that one comes an update later
            menu.Add(new BotSheet(this, On));
        }
        else if (MenuInput.Back) { Sounds.ui_clickBack.Play(); menu.Remove(this); Back(true); }
        if (was == (place, topAt, humanAt, rosterAt)) return;
        topFrom = From(topAt, topFrom); humanFrom = From(humanAt, humanFrom);
        Sounds.ui_move1.Play();
        LeagueMod.Say("page: on " + (place == Place.Play ? "next match" : place == Place.Humans ? $"top humans {humanAt + 1}" : (place == Place.Top ? "top bots " : "roster ") + On.Name.ToLowerInvariant()));
    }

    /// <summary>The first row seen of a list: it moves only as far as the one selected needs.</summary>
    static int From(int at, int from) => Math.Clamp(from, Math.Max(0, at - Lines + 1), at);

    LeagueBot On => place == Place.Top ? top[topAt].Bot : roster[rosterAt];

    void GoLeft()
    {
        if (place == Place.Humans) place = top.Count > 0 ? Place.Top : Place.Play;
        else if (place == Place.Top) place = Place.Play;
        else if (place == Place.Roster && rosterAt > 0) rosterAt--;
    }

    void GoRight()
    {
        if (place == Place.Play && top.Count > 0) place = Place.Top;
        else if (place is Place.Play or Place.Top && humans is { Count: > 0 }) place = Place.Humans;
        else if (place == Place.Roster && rosterAt < roster.Count - 1) rosterAt++;
    }

    // Above the first bots of the roster is the next match, above the others the best bots.
    void GoUp()
    {
        if (place == Place.Top) topAt = Math.Max(0, topAt - 1);
        else if (place == Place.Humans) humanAt = Math.Max(0, humanAt - 1);
        else if (place == Place.Roster && rosterAt >= Across) rosterAt -= Across;
        else if (place == Place.Roster) { place = rosterAt < 2 || top.Count == 0 ? Place.Play : Place.Top; topAt = Math.Clamp(topFrom + Lines - 1, 0, Math.Max(0, top.Count - 1)); }
    }

    void GoDown()
    {
        if (place == Place.Play) { place = Place.Roster; rosterAt = 0; }
        else if (place == Place.Top && topAt < top.Count - 1) topAt++;
        else if (place == Place.Humans && humanAt < humans!.Count - 1) humanAt++;
        else if (place is Place.Top or Place.Humans) { place = Place.Roster; rosterAt = Math.Min(Across / 2, roster.Count - 1); }
        else if (rosterAt / Across < (roster.Count - 1) / Across) rosterAt = Math.Min(rosterAt + Across, roster.Count - 1);
    }

    /// <summary>The match against the bot chosen, from here or from its sheet.</summary>
    internal void Fight()
    {
        Sounds.ui_click.Play(); menu.Remove(this);
        bool started = false;
        try { started = Match.Start(menu); }
        catch (Exception e) { LeagueMod.Say("the match does not start: " + e); }
        if (!started) Back(false);
    }

    /// <summary>Back from a sheet. The press that closed it is not read again.</summary>
    internal void Resume() { Active = true; wait = 6; }

    void Back(bool asked)
    {
        // The menu acts again from the next frame: the BACK press that closed the page was read again by the menu in the same frame, and the game
        // went back to its title (seen in the browser, 1/1).
        menu.Add(new NextFrame(() => menu.CanAct = true));
        if (from != null) from.Selected = true;
        else if (menu.Layers.Values.SelectMany(x => x.GetList<MenuItem>()).FirstOrDefault(i => i is BotLeagueButton) is { } b) b.Selected = true;
        if (!asked) Sounds.ui_invalid.Play();
        LeagueMod.Say(asked ? "page: back" : "page: the match does not start");
    }

    public override void Render()
    {
        Draw.Rect(0f, 0f, 320f, 240f, Panels.Behind);
        base.Render();
        Panels.Centred("BOT LEAGUE", 160f, 2f, Panels.Gold, 2f);
        DrawYou();
        DrawTop();
        DrawHumans();
        DrawRoster();
        // A long name is cut in its column: the one selected is said whole here.
        Panels.Help((place == Place.Humans ? $"{humanAt + 1}: {Panels.Fit(humans![humanAt].Name, 150f)}   " : "") + "D-PAD: MOVE   " + (place == Place.Humans ? "" : $"CONFIRM: {(place == Place.Play ? "PLAY" : "BOT INFO")}   ") + "BACK: MENU");
    }

    void DrawYou()
    {
        Panels.Panel(0, 16, 140, 110, "YOU");
        for (int i = 0; i < mine.Length; i++) Panels.Text(Panels.Fit(mine[i], i == mine.Length - 1 ? 90f : 122f), 9f, 27f + 9f * i, i == 0 ? Panels.Gold : Color.White);
        Device.Icon(102f, 52f);   // at the right of the last line, above the next match
        bool on = place == Place.Play;
        Draw.Rect(8f, 73f, 124f, 45f, on ? new Color(60, 48, 20) : new Color(28, 22, 44));
        Panels.Head(next.Card, next.Head, 9, 74, 42, 43);
        // The bot on the first line, its version under it: one reaction time, one CPU, one rating (user, 1/1: « just put next: echo, to save a line to put reaction time »).
        Panels.Text(Panels.Fit("NEXT: " + next.Name, 76f), 55f, 76f, Color.White);
        Panels.Text("REACTION", 55f, 84f, Panels.Grey); Panels.ReactionRight(foe.ReactionMs, 129f, 84f, Color.White);
        Panels.Text("CPU", 55f, 92f, Panels.Grey); Panels.Right(Ladder.Cpu(foe.Instructions), 129f, 92f, Color.White);
        Panels.Text("RATING", 55f, 100f, Panels.Grey); Panels.Right(Ladder.Text(foe.Rating), 129f, 100f, Color.White);
        Panels.Text("CONFIRM: PLAY", 55f, 109f, on ? Panels.Selected(ticks) : Panels.Grey);
        Panels.Frame(8, 73, 124, 45, on ? Panels.Selected(ticks) : new Color(70, 64, 90), on);
    }

    void DrawTop()
    {
        Panels.Panel(140, 16, 90, 110, $"TOP {Best} BOTS");
        for (int i = topFrom; i < Math.Min(top.Count, topFrom + Lines); i++)
        {
            bool on = place == Place.Top && topAt == i;
            Row(147, i - topFrom, i, top[i].Bot.Name, Ladder.Text(top[i].Rating), on ? Panels.Selected(ticks) : Color.White, on);   // no bot colours in the ladder, only in the roster (user, 1/1)
        }
        More(185f, topFrom, top.Count);
    }

    void DrawHumans()
    {
        Panels.Panel(230, 16, 90, 110, $"TOP {Best} HUMANS", atLeft: true);
        if (humans != null)
        {
            for (int i = humanFrom; i < Math.Min(humans.Count, humanFrom + Lines); i++)
            {
                bool on = place == Place.Humans && humanAt == i;
                Row(237, i - humanFrom, i, humans[i].Name, Ladder.Text(humans[i].Rating), on ? Panels.Selected(ticks) : Color.White, on, humans[i].Device);
            }
            More(275f, humanFrom, humans.Count);
            return;
        }
        Row(237, 0, -1, "YOU", LeagueMod.Level.Placing ? "-" : Ladder.Text(LeagueMod.Level.Skill.Rating), Panels.Gold, false, device);
        Panels.Centred("ONLINE RANKS:", 275f, 66f, Panels.Grey);
        Panels.Centred("NOT CONNECTED", 275f, 75f, Panels.Grey);
    }

    /// <summary>Under a list, whether it goes on above and below.</summary>
    void More(float x, int from, int count)
    {
        if (from > 0) Arrow(x - 6f, 118f, down: false);
        if (from + Lines < count) Arrow(x + 6f, 120f, down: true);
    }

    static void Row(int x, int line, int i, string name, string rating, Color color, bool on, string device = "")
    {
        float y = 27f + 9f * line;
        if (on) Draw.Rect(x, y - 1f, 76f, 9f, new Color(60, 48, 20));
        if (i >= 0) Panels.Right($"{i + 1}", x + (i < 99 ? 13f : 16f), y, Panels.Grey);
        // The whole name of the one selected is said at the bottom of the page.
        Panels.Text(Panels.Fit(name, device.Length > 0 ? 26f : 38f), x + 17f, y, color);
        Device.Small(device, x + 44f, y);
        Panels.Right(rating, x + 75f, y, Color.White);
    }

    void DrawRoster()
    {
        // Two rows are seen: the one of the bot selected is always among them.
        int rows = (roster.Count + Across - 1) / Across, above = Math.Clamp(rosterAt / Across - (Down - 1), 0, Math.Max(0, rows - Down)), first = above * Across, last = Math.Min(roster.Count, first + Across * Down);
        Panels.Panel(0, 126, 320, 100, rows > Down ? $"ROSTER {first + 1}-{last} OF {roster.Count}" : "ROSTER");
        for (int i = first; i < last; i++)
        {
            int x = 9 + 61 * ((i - first) % Across), y = 136 + 41 * ((i - first) / Across); var bot = roster[i]; bool on = place == Place.Roster && rosterAt == i;
            Panels.Head(bot.Card, bot.Head, x, y, 58, 39, covered: 9);
            Panels.Centred(Panels.Fit(bot.Name, 54f), x + 29f, y + 31f, on ? Color.White : bot.Tint);
            Panels.Frame(x, y, 58, 39, on ? Panels.Selected(ticks) : new Color(70, 64, 90), on);
            if (bot.Rated > 1) Panels.Right($"{bot.Rated} VERSIONS", x + 56f, y + 2f, on ? Color.White : Panels.Gold);   // each version at each reaction time (user, 1/1: « reaction IS a version »; « why not say 7 VERSIONS ? »)
        }
        // More bots below or above: a small arrow says so, not only « 1-10 OF 11 » (critique 1/1).
        // Inside the panel, under the cards and above them: on its corner the frame hid it (seen in the game, 1/1).
        if (above + Down < rows) Arrow(160f, 219f, down: true);
        if (above > 0) Arrow(160f, 133f, down: false);
    }

    void Arrow(float x, float y, bool down)
    {
        for (int k = 0; k < 3; k++) Draw.Rect(x - k, down ? y - k : y + k, 1 + 2 * k, 1f, Panels.Gold);
    }
}

/// <summary>Does something on the next frame, once.</summary>
sealed class NextFrame(Action act) : Entity
{
    bool waited;
    public override void Update() { base.Update(); if (!waited) { waited = true; return; } act(); RemoveSelf(); }
}
