using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>The evaluation at the end of a searched line (a pair of runs, BotSearch). Higher is
/// better for the bot. Deaths dominate (an earlier death is worse, an earlier kill better), then
/// the quiver, the lines of fire at the end of the horizon (an enemy with arrows on a clear
/// straight or diagonal line is a threat, the bot on such a line with arrows is a chance), height
/// over the enemy (stomps), loot when the quiver is low, the centre of the arena, and small
/// a cost for a spent dodge (the wasted-shot cost is applied by BotSearch, over all replies).</summary>
internal static class BotEval
{
    internal struct Context
    {
        public BotParams P;
        public bool HasPickup;
        /// <summary>The arena's side borders are open (BotWorld.WrapsX): no pull to the middle.</summary>
        public bool WrapsX;
        public Vector2 Pickup;
        /// <summary>The world when it has a miasma (the room left at the end is scored), else null.</summary>
        public BotWorld? World;
        /// <summary>The strategy whose goal the bot is after (null: none).</summary>
        public BotStrategy? Strategy;
        /// <summary>Enemies alive besides the one scored (a team game: BotParams.TeamKill).</summary>
        public int OtherFoes;
        /// <summary>Team games: how much a kill is worth extra because the round drags (BotParams.HurryKill).</summary>
        public float Hurry;
        /// <summary>BotSearch.Drags.</summary>
        public float Drags;
        /// <summary>BotParams.Taunt: the bot is on its way out, not in.</summary>
        public bool Leaving;
        /// <summary>BotParams.Hole: the bot is not above the enemy, and the arena's bottom is open at the first HoleCount x of Holes.</summary>
        public bool Below;
        public int HoleCount;
        public float[] Holes;
    }

    /// <summary>How far BotParams.High and Hole count.</summary>
    internal const float HighPx = 80f, HolePx = 200f;
    /// <summary>Sideways pixels a frame above a running jump's 2.0: a hyperdash.</summary>
    internal const float HyperPx = 2.05f;

    public static float Score(BotWorld w, BotRun me, int meDie, BotRun? foe, int foeDie, in Context ctx) =>
        Score(w, me, meDie, foe, foeDie, ctx, Own(me, ctx));

    /// <summary>The part of the score that depends on the bot's run alone (alive at the end):
    /// BotSearch computes it once per candidate, not once per reply.</summary>
    public static float Own(BotRun me, in Context ctx)
    {
        const int H = BotSearch.H;
        var P = ctx.P;
        var p = me.Pos[H - 1];
        // Quiver: the first arrows matter most.
        float s = Quiver(P, me.Arrows) + me.Gain * P.Gain;
        if (me.OpenedChest) s += P.Chest;
        if (me.Cooldown) s -= P.Cooldown;
        if (P.Speed > 0f || P.WrapDown > 0f || P.Hyper > 0f || P.Still > 0f || P.HyperFar > 0f)
        {
            float way = 0f, far = 0f; bool hyper = false; int still = 0, wraps = 0;
            for (int t = 1; t < H; t++)
            {
                float step = ArrowPath.Distance(me.Pos[t - 1], me.Pos[t]);
                way += step;
                if (step < 0.5f) still++;
                hyper |= me.Dodging[t - 1] && !me.Dodging[t] && me.Vy[t] < -2f && step > 2.5f;
                // Back out of the top takes the passage back: the edge is not to be danced on.
                float dy = me.Pos[t].Y - me.Pos[t - 1].Y;
                if (dy < -BotWorld.Height / 2f) wraps++; else if (dy > BotWorld.Height / 2f) wraps--;
                // A hyperdash's way: sideways, faster than any run or jump.
                float dx = Math.Abs(BotWorld.Delta(me.Pos[t].X - me.Pos[t - 1].X, BotWorld.Width));
                if (!me.Dodging[t] && dx > HyperPx) far += dx;
            }
            s += way * P.Speed;
            s += wraps * P.WrapDown;
            s += far * P.HyperFar;
            if (hyper) s += P.Hyper;
            s -= still * P.Still;
        }

        // The way up through the bottom.
        if (P.Hole > 0f && ctx.Below && ctx.HoleCount > 0)
        {
            float near = HolePx;
            for (int k = 0; k < ctx.HoleCount; k++) near = Math.Min(near, ArrowPath.Distance(p, new Vector2(ctx.Holes[k], BotWorld.Height)));
            s -= near * P.Hole;
        }

        // Loot when low on arrows: closer is better.
        if (ctx.HasPickup && me.Arrows <= 1)
            s -= ArrowPath.Distance(p, ctx.Pickup) * (me.Arrows == 0 ? P.PickupDist0 : P.PickupDist1);

        // Centre of the arena, mildly, when its side borders are closed. With an open border
        // the arena wraps: the edges are no corners, and the pull kept the bot off the wrap
        // (movement review 10/12).
        if (!ctx.WrapsX) s -= Math.Abs(p.X - 160f) * P.Centre;

        // The strategy's goal: fewer frames of travel left is better.
        if (ctx.Strategy is BotStrategy g && g.Goal >= 0)
            s -= Math.Min(180, g.Map!.Time(p, g.Goal)) * P.StratPull * g.Pull;

        // The miasma beyond the horizon: the room left between the archer and the nearest edge
        // MiasmaLook frames after the horizon (the edge keeps closing), short of MiasmaRoomPx.
        if (ctx.World is BotWorld w && w.MiasmaDeadly(H - 1 + MiasmaLook))
            s -= Math.Max(0f, MiasmaRoomPx - w.MiasmaMargin(p.X, H - 1 + MiasmaLook)) * P.MiasmaRoom;
        return s;
    }

    /// <summary>The miasma's room is read this many frames after the horizon, and costs
    /// BotParams.MiasmaRoom a pixel short of MiasmaRoomPx (BotWorld.MiasmaHorizon covers it).</summary>
    internal const int MiasmaLook = 30;
    internal const float MiasmaRoomPx = 40f;
    /// <summary>Per pixel to the enemy in a round that drags.</summary>
    const float DragsApproach = 1f;

    public static float Score(BotWorld w, BotRun me, int meDie, BotRun? foe, int foeDie, in Context ctx, float own)
    {
        const int H = BotSearch.H;
        var P = ctx.P;
        float s = 0f;
        if (meDie < H) s += P.Death + meDie * P.DeathFrame;
        bool foeDead = foe != null && foeDie < H && foeDie <= meDie;
        if (foeDead) s += P.Kill * (1f + P.TeamKill * ctx.OtherFoes) * (1f + ctx.Hurry) - foeDie * P.KillFrame;
        if (meDie < H) return s;

        s += own;

        if (foe != null && !foeDead)
        {
            // Positions as floats, the wrap inline (the browser interprets each call).
            ref readonly var p = ref me.Pos[H - 1];
            ref readonly var q = ref foe.Pos[H - 1];
            float dx = q.X - p.X, dy = q.Y - p.Y;
            if (dx > BotWorld.Width / 2f) dx -= BotWorld.Width; else if (dx < -BotWorld.Width / 2f) dx += BotWorld.Width;
            if (dy > BotWorld.Height / 2f) dy -= BotWorld.Height; else if (dy < -BotWorld.Height / 2f) dy += BotWorld.Height;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);
            float adx = Math.Abs(dx), ady = Math.Abs(dy);
            bool line = (foe.Arrows > 0 || me.Arrows > 0) && (ady < 7f || adx < 7f || Math.Abs(adx - ady) < 7f) && Clear(w, p, dx, dy);
            if (line)
            {
                // The enemy can shoot us along it; we can shoot it (the one with arrows wins).
                if (foe.Arrows > 0) s -= P.LineThreat * (dist < P.LineNear ? 1f : P.LineFar) * (1f - ctx.Drags);
                if (me.Arrows > 0 && P.NoShoot < 1f) s += P.LineChance;
            }
            if (ctx.Drags > 0f) s -= dist * DragsApproach * ctx.Drags;
            // Above the enemy and close: a stomp threat; under it: the reverse.
            if (adx < P.StompDx) s += Math.Clamp(dy, -P.StompClamp, P.StompClamp) * P.StompHeight;
            if (foe.Arrows == 0) s -= dist * P.Hunt;
            if (P.High > 0f) s += Math.Clamp(dy, -HighPx, HighPx) * P.High;
            // Getting closer to an armed enemy without arrows is bad; with arrows, approach.
            if (P.Taunt > 0f) s += (ctx.Leaving ? Math.Min(dist, P.TauntFar) : -dist) * P.Taunt;
            if (me.Arrows > 0 || P.NoShoot >= 1f) s -= dist * P.Approach;
            else if (foe.Arrows > 0) s += Math.Min(dist, P.KeepAwayCap) * P.KeepAway;
        }
        return s;
    }

    static float Quiver(BotParams P, int n) => n switch { 0 => 0f, 1 => P.Quiver1, 2 => P.Quiver2, 3 => P.Quiver3, _ => P.Quiver3 + (n - 3) * P.QuiverMore };

    /// <summary>No solid tile on the segment (sampled every 5 px).</summary>
    static bool Clear(BotWorld w, in Vector2 from, float dx, float dy)
    {
        float len = Math.Max(Math.Abs(dx), Math.Abs(dy));
        int n = (int)(len / 5f);
        for (int i = 1; i < n; i++)
        {
            float x = from.X + dx * i / n, y = from.Y + dy * i / n;
            if (x >= BotWorld.Width) x -= BotWorld.Width; else if (x < 0f) x += BotWorld.Width;
            if (y >= BotWorld.Height) y -= BotWorld.Height; else if (y < 0f) y += BotWorld.Height;
            if (w.SolidAt(x, y)) return false;
        }
        return true;
    }
}
