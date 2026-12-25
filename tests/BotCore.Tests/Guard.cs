using System;
using System.Linq;
using Microsoft.Xna.Framework;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>SYNAPSE's file in a level with dangers, played frame by frame in the bots' own model: with and without the guard.</summary>
static class Guard
{
    internal sealed record Result(int Games, int Deaths, int Guarded, long Frames, double WorstMs, string Buttons, int WorstSteps);

    static BotWorld Room(Random r)
    {
        var solid = new bool[768];
        for (int x = 0; x < 32; x++) solid[23 * 32 + x] = solid[x] = true;
        for (int k = 0; k < 5; k++) { int x = r.Next(28), y = 6 + 4 * r.Next(4); for (int i = 0; i < 4; i++) solid[y * 32 + x + i] = true; }
        return new BotWorld(solid, new bool[768]);
    }

    /// <summary>Balls crossing the room, a hanging one, lava on the floor of some draws; <paramref name="far"/>: a danger nobody can reach.</summary>
    internal static Result Play(int games, int seed, bool guard, bool far = false, int pending = 0)
    {
        var bot = AnyMap.Shipped().Single(b => b.Brain.Kind == TfBot.TfBotReader.NeuralKind);
        var net = NeuralNet.Read(new System.IO.MemoryStream(bot.FileBytes[bot.Brain.PolicyNet!]));
        int most = 0, deaths = 0, guarded = 0; long frames = 0; double worst = 0; var buttons = new System.Text.StringBuilder(); var p = new Vector2[BotBoxes.Horizon];
        for (int g = 0; g < games; g++)
        {
            var r = new Random(seed + g * 7919); var w = Room(r); var brain = new NeuralBrain(net); var s = new NeuralScene(); var h = new BotHazards(); var paths = new BotPaths(Enumerable.Range(0, 768).Select(i => w.SolidAt(i % 32 * 10 + 5, i / 32 * 10 + 5)).ToArray(), new bool[768]);
            var me = new SimArcher { Pos = new Vector2(r.Next(20, 300), 222), OnGround = true, Arrows = 3, Facing = 1, Walls = true };
            var foe = new SimArcher { Pos = new Vector2(r.Next(20, 300), 222), OnGround = true, Arrows = 3, Facing = 1, Walls = true };
            var at = new Vector2[3]; var speed = new Vector2[3];
            for (int k = 0; k < 3; k++) { do at[k] = new Vector2(r.Next(320), r.Next(40, 226)); while (Math.Abs(at[k].X - me.Pos.X) < 60 && Math.Abs(at[k].Y - me.Pos.Y) < 60); speed[k] = k == 2 ? Vector2.Zero : new Vector2(r.Next(2) == 0 ? -2 : 2, r.Next(-1, 2)); }
            var sent = new System.Collections.Generic.Queue<SimInput>(Enumerable.Repeat(default(SimInput), pending)); SimInput played = default; bool dead = false;
            for (int f = 0; f < 600 && !dead; f++)
            {
                h.Clear();
                for (int k = 0; k < 3; k++) { BotMotion.Constant(at[k], speed[k], p); if (far) Array.Fill(p, new Vector2(160, 5)); h.Add(HazardKind.Deadly, p, -7f, -7f, 7f, 7f); }
                SimInput now;
                if (f % brain.Repeat == 0)
                {
                    s.Clear(); s.World = w; s.Paths = paths; s.Me = me; s.AddFoe(foe); s.RoundTime = f / 2400f; s.PrevJump = played.Jump; s.PrevDodge = played.DodgeCheck; s.Pending.AddRange(sent);
                    if (guard) { s.Hazards = h; s.Seat = 0; }
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp(); now = brain.Decide(s);
                    if (guard && !far) most = Math.Max(most, NeuralGuard.Steps);
                    if (g > 0) worst = Math.Max(worst, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
                }
                else now = brain.Held(f % brain.Repeat);
                brain.Played(now); sent.Enqueue(now); var i = sent.Dequeue();
                if (g < 5) buttons.Append(i.MoveX + 1).Append(i.MoveY + 1).Append(i.Jump ? 'j' : '-').Append(i.DodgeCheck ? 'd' : '-').Append(i.Shoot ? 's' : '-');
                i.JumpPressed = i.Jump && !played.Jump; i.DodgePressed = i.DodgeCheck && !played.DodgeCheck; played = i;
                w.T = 0; BotSim.Step(w, ref me, i, out _); if (me.Arrows == 0) me.Arrows = 3;
                me.Pos = new Vector2(BotWorld.WrapX(me.Pos.X), BotWorld.WrapY(me.Pos.Y));
                var met = h.Start(); dead = h.Meet(ref me, 0, 0, i.MoveX, ref met); frames++;
                for (int k = 0; k < 3; k++) at[k] = new Vector2(BotWorld.WrapX(at[k].X + speed[k].X), BotWorld.WrapY(at[k].Y + speed[k].Y));
            }
            if (dead) deaths++; guarded += brain.Guarded;
        }
        return new Result(games, deaths, guarded, frames, worst, buttons.ToString(), most);
    }
}
