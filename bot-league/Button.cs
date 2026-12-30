using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>BOT LEAGUE, between VERSUS and CO-OP (user, 30/12): one press and the match starts, without the archers' screen nor the map.</summary>
public sealed class BotLeagueButton : MainModeButton
{
    readonly Image bot;
    readonly MenuItem versus, coop;
    /// <summary>The CO-OP this button stands beside, whatever its links are on NETPLAY.</summary>
    internal static MenuItem? Beside { get; private set; }
    // Not "title": the game's button has a field of that name, which would be hidden here.
    OutlineText? league, word, level;

    public override float BaseScale => 2f;
    public override float ImageScale { get => bot.Scale.X; set => bot.Scale = Vector2.One * value; }
    public override float ImageRotation { get => bot.Rotation; set => bot.Rotation = value; }
    public override float ImageY { get => bot.Y; set => bot.Y = value; }
    public override bool Rotate => false;
    public override bool PlaySound => false;
    public override float BaseTextScale => 1f;
    public override float AddYMult => .65f;

    internal BotLeagueButton(MenuItem versus, MenuItem coop) : base(new Vector2(185f, 132f), new Vector2(480f, 120f), "LEAGUE", "RATING " + Ladder.Text(LeagueMod.Level.Rating))
    {
        this.versus = versus; this.coop = Beside = coop;
        LeftItem = versus; RightItem = coop;
        bot = new Image(Bots.Create(null, -1).Icon);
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
        Place();
        bool hidden = Netplay.Selected;
        Visible = !hidden;
        // Only the links that are this button's: on NETPLAY, TF.Matchmaking may put its own there.
        if (hidden)
        {
            if (versus.RightItem == this) versus.RightItem = coop;
            if (coop.LeftItem == this) coop.LeftItem = versus;
        }
        else if (versus.RightItem == coop && coop.LeftItem == versus) { versus.RightItem = this; coop.LeftItem = this; }
        if (hidden && Selected) { Selected = false; coop.Selected = true; }
    }

    // Two lines: the whole name, selected, would go out of the screen.
    void Place()
    {
        if (league == null || word == null) return;
        word.Scale = league.Scale;
        word.Y = MathHelper.Lerp(22f, 19f, SelectionLerp); league.Y = MathHelper.Lerp(31f, 33f, SelectionLerp);
        if (level != null) level.Y = 46f;
    }

    public override void Render() { bot.DrawOutline(); base.Render(); }

    /// <summary>At once: none of the second of flashes the other modes have.</summary>
    protected override void OnConfirm()
    {
        if (Netplay.Selected || MainMenu.Transitioning || !MainMenu.CanAct) return;
        try { if (Match.Start(MainMenu)) { Sounds.ui_selectVersus.Play(); Selected = false; return; } }
        catch (Exception e) { LeagueMod.Say("the match does not start: " + e); }
        Sounds.ui_invalid.Play();
    }

    protected override void MenuAction() { }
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
        float size = Netplay.Selected ? 1f : Size;
        ___portal.Scale = Vector2.One * size;
        ___lastSkullDistance *= size;
        foreach (var skull in ___skulls) { skull.Position = ___portal.Position + (skull.Position - ___portal.Position) * size; skull.Scale = Vector2.One * size; }
    }
}
