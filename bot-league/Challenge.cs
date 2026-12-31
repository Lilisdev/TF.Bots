using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>The page before a match (user, 31/12: "there is a page with information about the bot you are about to challenge, and also you rank and your
/// human rank in the league and your rating, win streak etc"). CONFIRM fights, BACK comes back to BOT LEAGUE.</summary>
sealed class Challenge : Entity
{
    const int Width = 260, Height = 200;
    readonly MainMenu menu;
    readonly MenuItem? from;
    readonly Ladder.Rung foe;
    readonly string name, about;
    readonly string[] lines, words;
    readonly Subtexture? face;
    readonly Color tint;
    int wait = 12;
    internal static bool Shown { get; private set; }

    Challenge(MainMenu menu, MenuItem? from, Ladder.Rung foe)
    {
        this.menu = menu; this.from = from; this.foe = foe;
        Depth = -1000000; Position = new Vector2(160f, 120f);
        Add(new MenuPanel(Width, Height));
        name = Bots.Labels().TryGetValue(foe.Id, out var l) ? l : Match.ChosenName;
        about = Bots.About().TryGetValue(foe.Id, out var a) ? a : "";
        words = about.Length == 0 ? [] : Calc.SplitLines(about.ToUpperInvariant(), TFGame.Font, Width - 30).Take(3).ToArray();
        if (Bots.Look(foe.Id, -1) is { } look && look >= 0 && look < ArcherData.Archers.Length) { face = ArcherData.Archers[look].Portraits.NotJoined; tint = ArcherData.Archers[look].ColorA; }
        else tint = Color.White;
        var me = LeagueMod.Level;
        var here = Bots.Names().Keys.ToHashSet();
        var met = LeagueMod.Ranks.Where(r => r.ReactionMs >= Ladder.LeastReaction && here.Contains(r.Id)).ToList();
        int rank = 1 + met.Count(r => r.Rating > me.Rating);
        var (won, lost) = me.Record(foe.Id);
        string human = League.HumanRank is { } h ? Safe(() => h(me.Rating)) ?? "-" : "-";
        lines =
        [
            $"YOUR RATING {Ladder.Text(me.Rating)}",
            $"LEAGUE RANK {rank} OF {met.Count + 1}   HUMAN RANK {human}",
            $"WIN STREAK {me.Streak}   BEST {me.BestStreak}",
            $"WON {me.Wins} OF {me.Matches}   AGAINST {name}  {won} - {lost}",
        ];
        LeagueMod.Say($"page: {name} at {foe.ReactionMs} ms, rating {Ladder.Text(foe.Rating)}; " + string.Join("; ", lines).ToLowerInvariant());
    }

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
        if (MenuInput.Confirm)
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
        base.Render();
        float top = Y - Height / 2f;
        Draw.OutlineTextCentered(TFGame.Font, "BOT LEAGUE", new Vector2(X, top + 14f), Calc.HexToColor("FFDC6B"), Color.Black);
        float x = X - Width / 2f + 20f;
        // Its head and shoulders only: the whole portrait would go over the lines below.
        if (face != null) Draw.Texture(face, new Rectangle(0, 0, face.Width, Math.Min(face.Height, 66)), new Vector2(x, top + 26f), Color.White);
        float tx = face != null ? x + face.Width + 10f : x;
        Draw.OutlineTextJustify(TFGame.Font, name, new Vector2(tx, top + 34f), tint, Color.Black, Vector2.Zero, 2f);
        Draw.OutlineTextJustify(TFGame.Font, $"RATING {Ladder.Text(foe.Rating)}", new Vector2(tx, top + 56f), Color.White, Color.Black, Vector2.Zero);
        Draw.OutlineTextJustify(TFGame.Font, $"REACTION {foe.ReactionMs} MS", new Vector2(tx, top + 68f), Color.White, Color.Black, Vector2.Zero);
        for (int i = 0; i < words.Length; i++) Draw.OutlineTextCentered(TFGame.Font, words[i], new Vector2(X, top + 100f + 10f * i), Color.LightGray, Color.Black);
        for (int i = 0; i < lines.Length; i++) Draw.OutlineTextCentered(TFGame.Font, lines[i], new Vector2(X, top + 136f + 11f * i), Color.White, Color.Black);
        Draw.OutlineTextCentered(TFGame.Font, "CONFIRM: FIGHT    BACK: MENU", new Vector2(X, top + Height - 12f), Calc.HexToColor("FFDC6B"), Color.Black);
    }
}
