using System;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of BotWorld: the tiles and the dynamic solids read from the running
/// level (Bot.Arena builds its worlds from its own maps instead).</summary>
internal sealed partial class BotWorld
{
    BotWorld(Level level)
    {
        // The level's own tiles only: every other solid (moving, crumbling, switch, shift
        // blocks...) is a dynamic box read again at each decision (user, 09/12: "it dies against
        // the map moving blocks").
        var tiles = level.Tiles;
        for (int x = 0; x < W; x++)
            for (int y = 0; y < H; y++)
            {
                var at = new Vector2(x * Cell + 5f, y * Cell + 5f);
                bool s = tiles != null ? tiles.Collider != null && tiles.Collider.Collide(at) : level.CollideCheck(at, GameTags.Solid);
                solid[y * W + x] = s;
                thru[y * W + x] = !s && level.CollideCheck(new Vector2(x * Cell + 5f, y * Cell + 1f), GameTags.JumpThru);
            }
        BuildPadded();
    }

    static BotWorld? cached;
    static Level? cachedFor;

    public static BotWorld For(Level level)
    {
        if (cachedFor != level || cached == null) { cached = new BotWorld(level); cachedFor = level; known.Clear(); }
        cached.ReadMovers(level);
        cached.ReadMiasma(level);
        if (!cached.told) { cached.told = true; Console.WriteLine($"[Hyperfold] bot world: {cached.moverCount} blocks other than the level's tiles ({string.Join(", ", System.Linq.Enumerable.Distinct(System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(level[GameTags.Solid], e => e != level.Tiles), e => e.GetType().Name)))})"); }
        return cached;
    }

    BotWorld? copyOf;

    /// <summary>This world as it is now, for one search alone (its forward model moves <see cref="T"/>, and it may run on
    /// another thread while the level's own world is read again); <paramref name="into"/>: that search's last copy.</summary>
    internal BotWorld CopyInto(BotWorld? into)
    {
        if (into == null || !ReferenceEquals(into.copyOf, this)) into = new BotWorld(solid, thru) { copyOf = this };
        into.T = 0; into.moverCount = moverCount; into.HasMiasma = HasMiasma;
        Array.Copy(moverBox, into.moverBox, moverCount * Horizon * 4);
        if (HasMiasma)
        {
            Array.Copy(miasmaLeft, into.miasmaLeft, MiasmaHorizon); Array.Copy(miasmaRight, into.miasmaRight, MiasmaHorizon);
            Array.Copy(miasmaDeadly, into.miasmaDeadly, MiasmaHorizon);
        }
        return into;
    }

    /// <summary>The level's tiles alone, no dynamic solid (BotPlatform's own copy: For's world
    /// re-reads the movers at each decision).</summary>
    public static BotWorld TilesOf(Level level) => new(level);

    static readonly System.Collections.Generic.Dictionary<Entity, (Vector2 pos, float frame)> known = new();
    static readonly System.Reflection.FieldInfo? mpCounter = HarmonyLib.AccessTools.Field(typeof(MovingPlatform), "counter");
    static readonly System.Reflection.FieldInfo? mpTarget = HarmonyLib.AccessTools.Field(typeof(MovingPlatform), "moveTarget");
    static readonly System.Reflection.FieldInfo? mpStart = HarmonyLib.AccessTools.Field(typeof(MovingPlatform), "start");
    static readonly System.Reflection.FieldInfo? mpEnd = HarmonyLib.AccessTools.Field(typeof(MovingPlatform), "end");

    void ReadMovers(Level level)
    {
        moverCount = 0;
        float frame = level.FrameCounter;
        foreach (var e in level[GameTags.Solid])
        {
            if (e == level.Tiles || !e.Collidable || e.Collider == null || moverCount >= MaxMovers) continue;
            var pos = e.Position;
            // Its motion: a moving platform's own plan (rest, then 0.4 px a frame toward its
            // target, back and forth); any other block, its speed since the last decision.
            Vector2 v = Vector2.Zero;
            if (known.TryGetValue(e, out var was) && frame > was.frame) v = (pos - was.pos) / (frame - was.frame);
            known[e] = (pos, frame);
            float wait = 0f; Vector2 target = pos, other = pos;
            bool planned = e is MovingPlatform && mpCounter?.GetValue(e) is Monocle.Counter c && mpTarget?.GetValue(e) is Vector2 tg;
            if (planned)
            {
                var counter = (Monocle.Counter)mpCounter!.GetValue(e)!;
                wait = Math.Max(0f, counter.Value);
                target = (Vector2)mpTarget!.GetValue(e)!;
                var start = (Vector2)mpStart!.GetValue(e)!; var end = (Vector2)mpEnd!.GetValue(e)!;
                other = target == end ? start : end;
            }
            float l = e.Collider.AbsoluteLeft - pos.X, t = e.Collider.AbsoluteTop - pos.Y, w = e.Collider.Width, h = e.Collider.Height;
            var p = pos;
            for (int k = 0; k < Horizon; k++)
            {
                int i = (moverCount * Horizon + k) * 4;
                moverBox[i] = p.X + l; moverBox[i + 1] = p.Y + t; moverBox[i + 2] = p.X + l + w; moverBox[i + 3] = p.Y + t + h;
                if (planned)
                {
                    if (wait > 0f) wait -= 1f;
                    else
                    {
                        var d = target - p; float len = d.Length();
                        if (len <= 0.4f) { p = target; (target, other) = (other, target); wait = 120f; }
                        else p += d / len * 0.4f;
                    }
                }
                else p += v;
            }
            moverCount++;
        }
    }

    bool told;

    // The level's miasma and the frame the bot first saw it (its timeline starts then: the bot
    // reads the level at every decision, so within a few frames of its appearance).
    static Miasma? miasmaSeen;
    static float miasmaSince;

    /// <summary>The miasma (docs/bot.md, "Miasma"): a Versus one follows BotMiasma's timeline from
    /// the frame it was first seen, while its percent matches that timeline (within 0.02); any
    /// other (a boss's, a side weight, dissipating, seen late) is held where it is now, deadly while
    /// the game's own hitboxes are collidable.</summary>
    void ReadMiasma(Level level)
    {
        var m = level.Layers[0].GetFirst<Miasma>();
        if (m == null) { ClearMiasma(); miasmaSeen = null; return; }
        float frame = level.FrameCounter;
        if (!ReferenceEquals(m, miasmaSeen)) { miasmaSeen = m; miasmaSince = frame; }
        float since = frame - miasmaSince;
        bool onTimeline = m.SideWeight == 0f && Math.Abs(BotMiasma.VersusPercent(since) - m.Percent) < 0.02f;
        if (onTimeline) SetMiasma(since, m.Collidable);
        else SetMiasma(BotMiasma.Width(m.Percent + m.SideWeight), BotMiasma.Width(m.Percent - m.SideWeight), m.Collidable);
    }
}
