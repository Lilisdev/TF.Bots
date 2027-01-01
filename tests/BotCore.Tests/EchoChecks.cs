using System;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>ECHO's choices on the buttons, without the game: a bow that is drawn on a press only.</summary>
static class EchoChecks
{
    internal static void Run(Action<bool, string> check)
    {
        // SHOOT pressed in a dodge of three decisions: the press is lost. A network that sees it held holds on, one that sees it free presses.
        var h = new EchoHands(); bool held = false, aiming = false; int drawn = -1;
        for (int t = 0; t < 10 && drawn < 0; t++)
        {
            bool now = h.Shoot(true, held, aiming);
            if (now && !held && t >= 3) { aiming = true; drawn = t; }
            held = now;
        }
        check(drawn is >= 3 and <= 6, $"ECHO: a SHOOT lost in a dodge is let go and pressed again (drawn at {drawn})");
        h = default; bool kept = true; for (int t = 0; t < 20; t++) kept &= h.Shoot(true, t > 0, t > 0);
        check(kept, "ECHO: a drawn bow stays drawn as long as it is chosen");
        check(!h.Shoot(false, true, true), "ECHO: letting go shoots at once");
        // The recorded player's usual dodge: pressed, pressed again two frames later, held ten frames in all.
        h = default; bool one = h.Dodge(true, 2, out bool first), two = h.Dodge(true, 2, out bool second); int rows = 2; bool more = false;
        while (h.Dodge(false, 2, out bool again)) { rows++; more |= again; }
        // The same still scene, round after round (25/12: the same draws came back at each round's start).
        var mind = new EchoMind(AnyMap.EchoNet(2)); var w = new BotWorld(new bool[768], new bool[768]); var a = new SimArcher { Pos = new Vector2(100, 100), Arrows = 3 };
        string Round()
        {
            mind.Begin(7919); mind.Reset(); var s = new System.Text.StringBuilder(); var scene = new NeuralScene { World = w, Me = a };
            for (int k = 0; k < 40; k++) { mind.See(w, a, ArrowKind.Normal, null, a, ArrowKind.Normal, null); var b = mind.Decide(scene, false, out _); s.Append(b.MoveX).Append(b.MoveY).Append(b.Jump).Append(b.Shoot); }
            return s.ToString();
        }
        check(Round() != Round(), "ECHO: a new round has draws of its own");
        check(one && two && !first && second && !more && rows == EchoHands.DodgeHold / 2, $"ECHO: a second dodge press cuts the first short, the button held {rows * 2} frames");
        Habits(check);
    }

    /// <summary>What the player's habits change in the network's buttons, one written situation each.</summary>
    static void Habits(Action<bool, string> check)
    {
        var solid = new bool[768]; for (int x = 0; x < 32; x++) solid[23 * 32 + x] = true;
        var w = new BotWorld(solid, new bool[768]);
        SimArcher At(float x, float y) => new() { Pos = new Vector2(x, y), Arrows = 3, Facing = 1, OnGround = BotSim.Grounded(w, new Vector2(x, y)) };
        // The network's wish: nothing at all, one way or another liked a little.
        int[] Ask(EchoHabits h, SimArcher me, SimArcher? foe, BotEyes.Arrow? arrow, int dodge = 0, int aim = 0, bool shoots = false, int held = 0, int likes = 0)
        {
            var s = new NeuralScene { World = w, Me = me }; if (foe is { } f) s.AddFoe(f);
            h.Arrows.Clear(); if (arrow is { } a) h.Arrows.Add(a);
            var z = new float[EchoMind.Outputs]; if (likes > 0) z[12 + likes] = 1f;
            int[] c = { 1, 1, 0, 0, dodge, aim }; h.Apply(s, c, z, shoots, held); return c;
        }
        static BotEyes.Arrow Shot(float x, float y, float vx, float vy = 0f) => new() { Pos = new Vector2(x, y), Speed = new Vector2(vx, vy), Counter = 20f, Flying = true, Fuse = -1 };
        static bool Same(int[] c, params int[] want) => c.AsSpan().SequenceEqual(want);
        var last = new EchoHabits { LastDodge = 6f }; var me = At(100, 222);
        check(Ask(last, me, null, Shot(122, 222, -4f))[4] == 1, "habits: an arrow that hits in 5 frames is dodged");
        check(Same(Ask(last, me, null, Shot(160, 222, -4f)), 1, 1, 0, 0, 0, 0), "habits: one still far is not");
        check(Same(Ask(last, me, null, Shot(122, 190, -4f)), 1, 1, 0, 0, 0, 0), "habits: one that misses is not");
        check(Same(Ask(new EchoHabits(), me, At(100, 200), Shot(122, 222, -4f), shoots: true), 1, 1, 0, 0, 0, 0), "habits: none set, the network's buttons stay");
        var rolling = At(100, 222); rolling.Dodging = rolling.DodgeCooldown = true; rolling.DodgeEnd = 15;
        check(Same(Ask(last, rolling, null, Shot(122, 222, -4f), dodge: 1), 1, 1, 0, 0, 0, 0) && Ask(last, rolling, null, null, dodge: 1)[4] == 1, "habits: a dodge is not cut short in front of an arrow");
        var tired = At(100, 222); tired.DodgeCooldown = true; tired.CooldownLeft = 20;
        var low = Ask(last, tired, null, Shot(122, 215, -4f));
        check(low[4] == 0 && !Same(low, 1, 1, 0, 0, 0, 0), $"habits: no dodge ready, it moves out of the arrow's way ({string.Join(" ", low)})");
        var head = new EchoHabits { HeadDodge = 8f }; var above = At(100, 196); above.Speed = new Vector2(0f, 2.8f);
        var out_ = Ask(head, me, above, null);
        check(out_[4] == 1, $"habits: an enemy about to land on its head is dodged ({string.Join(" ", out_)})");
        check(Ask(head, me, above, null, aim: 3, likes: 5) is var way && way[4] == 1 && way[5] == 5, "habits: its aim does not escape, that dodge goes the way the network likes");
        above.Pos.X = 130; check(Same(Ask(head, me, above, null), 1, 1, 0, 0, 0, 0), "habits: an enemy that lands beside it is not dodged");
        var true_ = new EchoHabits { TrueAim = 15f }; var foe = At(145, 222);
        check(Ask(true_, me, foe, null, aim: 7, shoots: true)[5] == 1, "habits: a shot that misses goes the way that hits");
        check(Ask(true_, me, foe, null, aim: 7)[5] == 7, "habits: only the shot that leaves now");
        check(Ask(true_, me, At(125, 222), null, aim: 8, shoots: true)[5] == 8, "habits: a shot the game itself turns to the enemy is left alone");
        check(Ask(true_, me, At(190, 222), null, aim: 7, shoots: true)[5] == 7, "habits: too far to hit in time, the network's aim stays");
        for (int y = 20; y < 23; y++) solid[y * 32 + 12] = true;
        var closed = w; w = new BotWorld(solid, new bool[768]);
        check(Ask(true_, me, foe, null, aim: 7, shoots: true)[5] == 7, "habits: no shot through a wall");
        w = closed;
        // The whole of ECHO: its network, then its habits.
        // The same draws with and without the habit: where the network's own buttons already escape the arrow (a jump, a step), the habit leaves
        // them; elsewhere it dodges (1/1: 20 dodges of 20 was wrong, a network that jumps out of the way needs none).
        var mind = new EchoMind(AnyMap.EchoNet(2), new EchoHabits { LastDodge = 6f }); mind.Begin(1);
        var bare = new EchoMind(AnyMap.EchoNet(2), new EchoHabits()); bare.Begin(1); int dodged = 0, left = 0, other = 0;
        for (int k = 0; k < 20; k++)
        {
            mind.Reset(); mind.Habits.Arrows.Clear(); mind.Habits.Arrows.Add(Shot(122, 222, -4f)); bare.Reset();
            mind.See(w, me, ArrowKind.Normal, null, me, ArrowKind.Normal, null); bare.See(w, me, ArrowKind.Normal, null, me, ArrowKind.Normal, null);
            var a = mind.Decide(new NeuralScene { World = w, Me = me }, false, out _); var b = bare.Decide(new NeuralScene { World = w, Me = me }, false, out _);
            if (a.DodgeCheck) dodged++; else if (a.MoveX == b.MoveX && a.MoveY == b.MoveY && a.Jump == b.Jump && a.Shoot == b.Shoot) left++; else other++;
        }
        check(dodged >= 5 && dodged + left == 20, $"habits: ECHO plays them above its network ({dodged} dodges, {left} of the network's own buttons left as they escape, {other} otherwise, of 20)");
        bool refused = false; try { EchoHabits.From(new System.Collections.Generic.Dictionary<string, float> { ["Bravery"] = 1f }); } catch (ArgumentException) { refused = true; }
        var read = EchoHabits.From(new System.Collections.Generic.Dictionary<string, float> { ["LastDodge"] = 6f, ["HeadDodge"] = 8f, ["TrueAim"] = 15f });
        check(refused && read is { LastDodge: 6f, HeadDodge: 8f, TrueAim: 15f }, "habits: read by name, an unknown one refused");
        bool all = true; foreach (var (name, _, _) in TfBot.TfBotReader.EchoParams) { try { all &= EchoHabits.From(new System.Collections.Generic.Dictionary<string, float> { [name] = 1f }).Any; } catch (ArgumentException) { all = false; } }
        check(all, "habits: every one a file may set is known here");
    }
}
