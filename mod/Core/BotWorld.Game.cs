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
        if (!cached.told) { cached.told = true; Console.WriteLine($"[Hyperfold] bot world: {System.Linq.Enumerable.Count(level[GameTags.Solid], e => e != level.Tiles)} blocks other than the level's tiles ({string.Join(", ", System.Linq.Enumerable.Distinct(System.Linq.Enumerable.Select(System.Linq.Enumerable.Where(level[GameTags.Solid], e => e != level.Tiles), e => e.GetType().Name)))})"); }
        return cached;
    }

    BotWorld? copyOf;

    /// <summary>This world as it is now, for one search alone (its forward model moves <see cref="T"/>, and it may run on
    /// another thread while the level's own world is read again); <paramref name="into"/>: that search's last copy.</summary>
    internal BotWorld CopyInto(BotWorld? into)
    {
        if (into == null || !ReferenceEquals(into.copyOf, this)) into = new BotWorld(solid, thru) { copyOf = this };
        into.T = 0; into.HasPads = HasPads; into.HasMiasma = HasMiasma;
        movers.CopyTo(into.movers);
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

    static readonly System.Collections.Generic.Dictionary<Entity, (Vector2 pos, float frame, Vector2 speed)> known = new();

    /// <summary>How fast a thing moved since the last frame it was read (asked again in the same frame: the same answer).</summary>
    internal static Vector2 SpeedOf(Entity e, float frame)
    {
        if (known.TryGetValue(e, out var was) && was.frame == frame) return was.speed;
        var v = was.frame > 0f && frame > was.frame ? (e.Position - was.pos) / (frame - was.frame) : Vector2.Zero;
        known[e] = (e.Position, frame, v);
        return v;
    }

    static readonly System.Reflection.FieldInfo? mpCounter = HarmonyLib.AccessTools.Field(typeof(MovingPlatform), "counter");
    static readonly System.Reflection.FieldInfo? mpTarget = HarmonyLib.AccessTools.Field(typeof(MovingPlatform), "moveTarget");
    static readonly System.Reflection.FieldInfo? mpStart = HarmonyLib.AccessTools.Field(typeof(MovingPlatform), "start");
    static readonly System.Reflection.FieldInfo? mpEnd = HarmonyLib.AccessTools.Field(typeof(MovingPlatform), "end");

    // ShiftBlock (its States are private) and SensorBlock: what BotMotion needs.
    static readonly System.Reflection.FieldInfo? shiftState = HarmonyLib.AccessTools.Field(typeof(ShiftBlock), "state"), shiftCounter = HarmonyLib.AccessTools.Field(typeof(ShiftBlock), "counter"),
        shiftLerp = HarmonyLib.AccessTools.Field(typeof(ShiftBlock), "moveLerp"), shiftFrom = HarmonyLib.AccessTools.Field(typeof(ShiftBlock), "moveFrom"), shiftTo = HarmonyLib.AccessTools.Field(typeof(ShiftBlock), "moveTo"),
        shiftStart = HarmonyLib.AccessTools.Field(typeof(ShiftBlock), "startPosition"), shiftNode = HarmonyLib.AccessTools.Field(typeof(ShiftBlock), "node"),
        sensorStart = HarmonyLib.AccessTools.Field(typeof(SensorBlock), "startPos"), sensorLow = HarmonyLib.AccessTools.Field(typeof(SensorBlock), "moveTo"),
        sensorArmed = HarmonyLib.AccessTools.Field(typeof(SensorBlock), "canDetectMovement"), sensorShake = HarmonyLib.AccessTools.Field(typeof(SensorBlock), "shakeCounter");

    void ReadMovers(Level level)
    {
        ClearMovers();
        float frame = level.FrameCounter;
        Span<Vector2> path = stackalloc Vector2[BotBoxes.Horizon];
        foreach (var e in level[GameTags.Solid])
        {
            if (e == level.Tiles || !e.Collidable || e.Collider == null) continue;
            var pos = e.Position;
            // Its motion: the game's own rule for the blocks that have one (BotMotion); any other
            // block, its speed since the last decision.
            var v = SpeedOf(e, frame);
            if (!Planned(level, e, pos, v, path)) BotMotion.Constant(pos, v, path);
            float l = e.Collider.AbsoluteLeft - pos.X, t = e.Collider.AbsoluteTop - pos.Y;
            AddMover(path, l, t, l + e.Collider.Width, t + e.Collider.Height, e is TowerFall.JumpPad);
        }
    }

    static bool Planned(Level level, Entity e, Vector2 pos, Vector2 v, Span<Vector2> path)
    {
        switch (e)
        {
            case MovingPlatform when mpCounter?.GetValue(e) is Monocle.Counter c && mpTarget?.GetValue(e) is Vector2 target && mpStart?.GetValue(e) is Vector2 start && mpEnd?.GetValue(e) is Vector2 end:
                BotMotion.Platform(pos, Math.Max(0f, c.Value), target, target == end ? start : end, path);
                return true;
            case ShiftBlock when level.HasBegun && shiftState?.GetValue(e) is { } state && shiftCounter?.GetValue(e) is Monocle.Counter c && shiftLerp?.GetValue(e) is float lerp
                && shiftFrom?.GetValue(e) is Vector2 from && shiftTo?.GetValue(e) is Vector2 to && shiftStart?.GetValue(e) is Vector2 start && shiftNode?.GetValue(e) is Vector2 node:
                var now = (BotMotion.Shift)Convert.ToInt32(state);
                BotMotion.Crusher(now, c.Value, lerp, pos, from, now == BotMotion.Shift.Moving ? to : pos == start ? node : start, path);
                return true;
            case SensorBlock when sensorStart?.GetValue(e) is Vector2 start && sensorLow?.GetValue(e) is Vector2 low && sensorArmed?.GetValue(e) is bool armed && sensorShake?.GetValue(e) is Monocle.Counter shake:
                BotMotion.Sensor(((SensorBlock)e).ActualPosition, start, low, armed, shake.Value, v.Y < 0f, path);
                return true;
        }
        return false;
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
