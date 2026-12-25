using System;
using System.Collections.Generic;
using HarmonyLib;
using Microsoft.Xna.Framework;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of <see cref="BotTriggers"/>: the arrows this archer can set off, and who stands near them.</summary>
internal sealed class BotDetonator
{
    static readonly System.Reflection.FieldInfo? armed = AccessTools.Field(typeof(Player), "triggerArrows");
    readonly List<Vector2> blasts = new();
    readonly List<SimArcher> friends = new(), foes = new();
    bool pressed;

    /// <summary>Adds the detonator to the buttons, or takes back a SHOOT that would blow the bot up (in a dodge, SHOOT sets its
    /// trigger arrows off). <paramref name="sight"/>: what a bot with a reaction time knows of the others.</summary>
    public void Press(ref InputState b, int index, BotSight? sight)
    {
        bool before = pressed; pressed = false;
        if (TFGame.Instance?.Scene is not Level level || level.GetPlayer(index) is not { Dead: false } me || me.AmountOfTriggerArrowsActive == 0) return;
        bool dodging = me.State == Player.PlayerStates.Dodging;
        if (dodging ? !b.ShootPressed : me.State is not (Player.PlayerStates.Normal or Player.PlayerStates.Ducking or Player.PlayerStates.LedgeGrab)) return;
        if (armed?.GetValue(me) is not List<TriggerArrow> mine) return;

        var world = BotWorld.For(level); blasts.Clear(); friends.Clear(); foes.Clear();
        foreach (var a in mine)
        {
            var at = BotBlast.Centre(world, a.Position, new Vector2((float)Math.Cos(a.Direction), (float)Math.Sin(a.Direction)), BotBlast.GameBackPx);
            if (!world.SolidAt(at.X, at.Y)) blasts.Add(at);   // in a wall: no explosion
        }
        friends.Add(BotSearch.Snapshot(me));
        foreach (var e in level[Monocle.GameTags.Player])
        {
            if (e is not Player p || p == me || p.Dead) continue;
            if (!me.IsEnemy(p)) { if (level.Session.CanHurtPlayer(index, p.PlayerIndex)) friends.Add(BotSearch.Snapshot(p)); }
            else if (sight == null) foes.Add(BotSearch.Snapshot(p));
        }
        if (sight != null) foreach (var o in sight.Others) if (me.IsEnemy(o.Who)) foes.Add(o.A);

        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(blasts); var ours = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(friends);
        if (dodging)
        {
            if (!BotTriggers.Hurts(world, span, ours)) return;
            b.ShootPressed = false;
            Console.WriteLine($"[TF.Bots] bot P{index + 1} does not shoot in its dodge: its own trigger arrow is beside it");
            return;
        }
        if (before || !BotTriggers.Worth(world, span, ours, System.Runtime.InteropServices.CollectionsMarshal.AsSpan(foes))) return;
        b.AltShootCheck = b.AltShootPressed = pressed = true;
        Console.WriteLine($"[TF.Bots] bot P{index + 1} sets off {mine.Count} trigger arrow(s)");
    }
}
