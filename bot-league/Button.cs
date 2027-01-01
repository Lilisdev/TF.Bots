using BotRating;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>BOT LEAGUE, between VERSUS and CO-OP (user, 30/12): the match starts without the archers' screen nor the map, after a page about the bot
/// to challenge (user, 31/12: "clicking bot league should not instantly start the match"). It comes, goes and is
/// confirmed as the game's two other modes.</summary>
public sealed class BotLeagueButton : MainModeButton
{
    readonly Image bot;
    readonly MenuItem versus, coop;
    /// <summary>The CO-OP this button stands beside, whatever its links are on NETPLAY.</summary>
    internal static MenuItem? Beside { get; private set; }
    /// <summary>This button is away: TF.Matchmaking's NETPLAY is shown, or comes.</summary>
    internal static bool Away { get; private set; }
    // Not "title": the game's button has a field of that name, which would be hidden here.
    OutlineText? league, word, level;
    float moving;

    // Above the two lines of its name.
    const float Up = 14f;   // 60 pixels high since 1/1 (was 46, raised by 6): its bottom stays where it was
    // TF.Matchmaking slides the buttons out in 12 updates, then the others in (MainTitleTransition).
    const float Slide = 12f;
    string said = "";

    public override float BaseScale => 1f;
    public override float ImageScale { get => bot.Scale.X; set => bot.Scale = Vector2.One * value; }
    public override float ImageRotation { get => bot.Rotation; set => bot.Rotation = value; }
    public override float ImageY { get => bot.Y + Up; set => bot.Y = value - Up; }
    public override bool Rotate => false;
    public override bool PlaySound => false;
    public override float BaseTextScale => 1f;
    public override float AddYMult => .65f;

    // It comes from the right with CO-OP, by as much.
    internal BotLeagueButton(MenuItem versus, MenuItem coop) : base(new Vector2(185f, 132f), new Vector2(400f, 112f), "LEAGUE", Ladder.Shown(LeagueMod.Level.Skill.Rating, LeagueMod.Level.Matches))
    {
        this.versus = versus; this.coop = Beside = coop;
        LeftItem = versus; RightItem = coop;
        Away = Netplay.Selected; Visible = !Away;
        bot = new Image(Icon.Get());
        bot.CenterOrigin();
        Add(bot);
    }

    public override void Added()
    {
        base.Added();
        league = Traverse.Create(this).Field<OutlineText>("title").Value; level = Traverse.Create(this).Field<OutlineText>("players").Value;
        Add(word = new OutlineText(TFGame.Font, "BOT", Vector2.Zero, Color.White));
        Place();
    }

    public override void Update()
    {
        base.Update();
        Device.Track();   // the page opens on the device that chose it
        // Its rating and win streak under its name: the touch pad has its own.
        var me = LeagueMod.Level; string shown = Ladder.Shown(me.Skill.Rating, me.Matches) + (me.Streak > 0 ? $" STREAK {me.Streak}" : "");
        if (level != null && shown != said) level.DrawText = said = shown;
        Place();
        bool netplay = Netplay.Selected;
        // Only the links that are this button's: on NETPLAY, TF.Matchmaking may put its own there.
        if (netplay)
        {
            if (versus.RightItem == this) versus.RightItem = coop;
            if (coop.LeftItem == this) coop.LeftItem = versus;
        }
        else if (versus.RightItem == coop && coop.LeftItem == versus) { versus.RightItem = this; coop.LeftItem = this; }
        if (netplay && Selected) { Selected = false; coop.Selected = true; }
        // It is seen until it has slid out with the others, and slides in with them: that mod moves only what is seen.
        if (netplay == Away) { moving = 0f; return; }
        moving += Engine.TimeMult;
        if (moving < Slide) return;
        Away = netplay; moving = 0f; Visible = !netplay;
        if (Visible) TweenIn();
    }

    // Two lines: the whole name, selected, would go out of the screen. Confirmed, they go up over the picture as the game's titles do.
    void Place()
    {
        if (league == null || word == null) return;
        float up = Confirmed ? Math.Clamp((ImageScale / BaseScale - 1f) / .35f, 0f, 1f) : 0f;
        word.Scale = league.Scale;
        word.Y = MathHelper.Lerp(MathHelper.Lerp(22f, 19f, SelectionLerp), -8f, up); league.Y = MathHelper.Lerp(MathHelper.Lerp(31f, 33f, SelectionLerp), 6f, up);
        if (level != null) level.Y = 46f;
    }

    public override void Render() { bot.DrawOutline(); base.Render(); }

    protected override void OnConfirm()
    {
        if (Netplay.Selected || Away || MainMenu.Transitioning || !MainMenu.CanAct) return;
        bool ready = false;
        // Who pressed is known now only: the match starts after the game's own flashes.
        try { ready = Match.Ready(); }
        catch (Exception e) { LeagueMod.Say("the match cannot start: " + e); }
        if (ready) base.OnConfirm(); else Sounds.ui_invalid.Play();
    }

    protected override void MenuAction()
    {
        bool shown = false;
        try { shown = Challenge.Open(MainMenu, this); }
        catch (Exception e) { LeagueMod.Say("no page before the match: " + e); }
        if (shown) { Deconfirm(); return; }
        // Without its page, the match all the same: BOT LEAGUE must open whatever a bot's file says.
        try { if (Match.Start(MainMenu)) return; }
        catch (Exception e) { LeagueMod.Say("the match does not start: " + e); }
        Sounds.ui_invalid.Play();
        Deconfirm(); Selected = true;
    }
}

/// <summary>TF.Matchmaking's switch in the main menu: on NETPLAY the buttons lead online, and this one is local play.</summary>
static class Netplay
{
    static MethodInfo? selected; static bool looked;

    internal static bool Selected
    {
        get
        {
            if (!looked)
            {
                looked = true;
                selected = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "TF.Matchmaking")
                    ?.GetType("TF.Matchmaking.MainMenu.MainLobbyNavigation")?.GetProperty("NetplaySelected", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetMethod;
            }
            return selected?.Invoke(null, null) is true;
        }
    }
}

/// <summary>After the other mods that change this menu: TF.Matchmaking makes CO-OP again there.</summary>
[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.CreateMain))]
static class MainButtons
{
    [HarmonyPriority(-1000)]
    static void Postfix(MainMenu __instance)
    {
        Match.Finish();
        try
        {
            Bots.Bind();
            var waiting = __instance.Layers.Values.SelectMany(l => Traverse.Create(l).Field<List<Entity>>("toAdd").Value).ToList();
            if (waiting.OfType<CoOpButton>().LastOrDefault() is not { } coop || waiting.OfType<FightButton>().LastOrDefault() is not { } versus) { LeagueMod.Say("no VERSUS or no CO-OP in this menu: no BOT LEAGUE"); return; }
            var place = new Vector2(265f, 140f);
            Traverse.Create(coop).Field("tweenTo").SetValue(place); coop.Position = place;
            var league = new BotLeagueButton(versus, coop) { DownItem = coop.DownItem };
            versus.RightItem = league; coop.LeftItem = league;
            if (Match.Left) Traverse.Create(__instance).Property("ToStartSelected").SetValue(league);
            Match.Left = false;
            __instance.Add(league);
        }
        catch (Exception e) { LeagueMod.Say("no BOT LEAGUE in the menu: " + e); }
    }
}

/// <summary>CO-OP is smaller, to leave room; its usual size on NETPLAY, where BOT LEAGUE is hidden.</summary>
[HarmonyPatch(typeof(CoOpButton), nameof(CoOpButton.Update))]
static class SmallerCoop
{
    internal const float Size = .75f;

    static void Postfix(CoOpButton __instance, Sprite<int> ___portal, Image[] ___skulls, ref float ___lastSkullDistance, bool ___confirmed)
    {
        if (___confirmed || __instance != BotLeagueButton.Beside) return;
        float size = BotLeagueButton.Away ? 1f : Size;
        ___portal.Scale = Vector2.One * size;
        ___lastSkullDistance *= size;
        foreach (var skull in ___skulls) { skull.Position = ___portal.Position + (skull.Position - ___portal.Position) * size; skull.Scale = Vector2.One * size; }
    }
}
