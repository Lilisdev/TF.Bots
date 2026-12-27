using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>Test only (TFBOTS_PREVIEW=routewalk): an archer that goes from item to item by the ways BotAnalysis announces, to compare
/// the frames announced with those the game takes. It never fights; with nothing to fetch it shoots an arrow away, to fetch it.
/// One line a trip. An item announced as out of reach is not tried: this says nothing of the ways that are missed.</summary>
internal sealed class BotRouteWalk : IBotBrain
{
    internal const string Id = "routewalk";
    internal static readonly bool On = Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") == Id;
    const float Off = 3f; const int TooLong = 240, Wait = 20;

    Random? draw; int rest, shoot; Vector2 aim;
    Monocle.Entity? item; Vector2 at; bool chest; int announced, planned, frames, step, again; float worst; int[] to = Array.Empty<int>(); BotRoutes? routes;
    BotPlan? plan; string who = "";

    public void Reset() { End("round over or dead"); rest = Wait; shoot = 0; }

    void End(string how)
    {
        if (item != null) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] way {who}: {(chest ? "chest" : "arrow")} announced {announced}, planned {planned}, took {frames}, off {worst:0.0} px, {again} new plans, {how}"));
        item = null; plan = null; rest = Wait;
    }

    static bool There(Monocle.Entity e) => e is TreasureChest { State: TreasureChest.States.Closed } or Arrow { State: Arrow.ArrowStates.Stuck or Arrow.ArrowStates.LayingOnGround };

    public BotButtons Decide(in BotView view)
    {
        var (level, me) = (view.Level, view.Me); who = "P" + (view.Index + 1); draw ??= new Random(view.Index + 1);
        if (!(level.Session.RoundLogic?.RoundStarted ?? false) || level.Frozen || level.Paused) return default;
        if (Math.Abs(view.TimeMult - 1f) > 0.02f) { End("slowed down"); return default; }
        if (item != null)
        {
            if (step > 0 && plan != null) worst = Math.Max(worst, ArrowPath.Distance(me.Position, plan.Path[step - 1]));
            if (!ReferenceEquals(item.Scene, level) || !There(item)) End(BotRoutes.Touching(me.Position, at, chest) ? "arrived" : "gone");
            else if (item.Position != at) End("the item moved");
            else if (frames > announced + TooLong) End("too long");
            else if (plan != null && step > 0 && (step >= plan.Frames || ArrowPath.Distance(me.Position, plan.Path[step - 1]) > Off))
            {
                // Lost, or at the end of a plan that did not get there: on from here, once the buttons are let go.
                plan = null; frames++; return default;
            }
        }
        if (item == null)
        {
            if (shoot > 0) return --shoot > 0 ? new BotButtons { Shoot = true, Aim = aim } : default;
            if (--rest > 0 || !me.OnGround || me.State != Player.PlayerStates.Normal) return default;
            Choose(level, me);
            if (item == null)
            {
                rest = 3 * Wait;
                if (me.Arrows.HasArrows) { shoot = 8; double turn = draw.Next(8) * Math.PI / 4; aim = new Vector2((float)Math.Cos(turn), (float)Math.Sin(turn)); }
                return default;
            }
        }
        if (plan == null)
        {
            var p = BotPlan.Make(routes!, BotWorld.For(level), BotSearch.SnapshotFull(me), at, chest, to);
            if (p.Frames == 0) { frames++; if (frames > announced + TooLong) End("no plan"); return default; }
            if (frames == 0) planned = p.Arrives ? p.Frames : -1; else again++;
            plan = p; step = 0;
        }
        var i = plan.Buttons[step++]; frames++;
        return new BotButtons { MoveX = i.MoveX, MoveY = i.MoveY, Aim = i.Aim, Jump = i.Jump, Dodge = i.DodgeCheck };
    }

    void Choose(Level level, Player me)
    {
        var (tables, answer, ways) = BotAnalysis.AtOnce(level, me); routes = tables;
        // An arrow it has no room for stays where it is.
        var can = Enumerable.Range(0, answer.Count).Where(k => answer[k].Frames is > 0 and < BotRoutes.Far && (answer[k].Chest || me.Arrows.Count < me.Arrows.MaxArrows)).ToArray();
        if (can.Length == 0) return;
        int n = can[draw!.Next(can.Length)]; var it = answer[n];
        foreach (var e in it.Chest ? level[GameTags.TreasureChest] : level[GameTags.Arrow]) if (e.Position == it.Position && There(e)) { item = e; break; }
        if (item == null) return;
        at = it.Position; chest = it.Chest; announced = it.Frames; to = ways[n]; planned = -1; frames = step = again = 0; worst = 0f; plan = null;
    }
}
