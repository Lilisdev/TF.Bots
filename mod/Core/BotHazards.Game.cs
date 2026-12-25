using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The mod's side of BotHazards: every danger of the running level, on any map (by what is there, never by
/// the tower). Seen at once, whatever the bot's reaction time, as the moving blocks are.</summary>
internal sealed partial class BotHazards
{
    static FieldInfo? Of(Type t, string name) => AccessTools.Field(t, name);
    static readonly FieldInfo? ballPivot = Of(typeof(Spikeball), "pivot"), ballRadius = Of(typeof(Spikeball), "radius"), ballTurn = Of(typeof(Spikeball), "rotatePercent"),
        ballRate = Of(typeof(Spikeball), "spinRate"), ballDir = Of(typeof(Spikeball), "spinDir"), ballExplodes = Of(typeof(Spikeball), "exploding"),
        orbFalling = Of(typeof(Orb), "falling"), orbSpeed = Of(typeof(Orb), "vSpeed"), orbExplodes = Of(typeof(Orb), "explodes"),
        iceFalling = Of(typeof(Icicle), "falling"), iceCanFall = Of(typeof(Icicle), "canFall"), iceSpeed = Of(typeof(Icicle), "vSpeed"), iceSpared = Of(typeof(Icicle), "cannotHit"),
        lavaControl = Of(typeof(Lava), "control"), lavaSine = Of(typeof(Lava), "sine"),
        ghostOwner = Of(typeof(ChaliceGhost), "ownerIndex"), ghostSpeed = Of(typeof(ChaliceGhost), "speed"), ghostLerp = Of(typeof(ChaliceGhost), "lerp"), ghostTeam = Of(typeof(ChaliceGhost), "team");

    static T Get<T>(FieldInfo? f, object of, T other) => f?.GetValue(of) is T v ? v : other;
    internal static bool Falls(Icicle ice) => Get(iceFalling, ice, false);
    static uint Seat(Entity? e) => e is Player p ? 1u << p.PlayerIndex : 0u;

    /// <summary>Icicle.FallRoutine: 5 times (1 + 2) frames of shaking. The game keeps no clock to read: from when it was first seen shaking.</summary>
    const int IcicleShakes = 15;
    static readonly Dictionary<Icicle, float> shaking = new();
    static Level? shakingIn;

    static readonly System.Reflection.FieldInfo? bodyLit = AccessTools.Field(typeof(PlayerCorpse), "explodingCounter");
    static readonly FieldInfo? ghostDelay = Of(typeof(PlayerGhost), "killDelayCounter");
    /// <summary>Trials only (TFBOTS_PREVIEW=ghostblind): dead archers come back as ghosts not feared, as before.</summary>
    static readonly bool GhostBlind = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("ghostblind");
    /// <summary>Trials only (TFBOTS_PREVIEW=bodyblind): bodies that blow up not foreseen, as before.</summary>
    static readonly bool BodyBlind = (Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "").Contains("bodyblind");

    const int Look = BotSearch.H + BotSearch.LateBlastFrames;
    readonly Vector2[] path = new Vector2[BotBoxes.Horizon];

    /// <summary>Reads the level. <paramref name="blasts"/> takes where and when an exploding orb already falling, or a bomb out of a
    /// chest, goes off. <paramref name="bombs"/>: for a brain without blasts, those bombs and the lit arrows are dangers here.</summary>
    public void Read(Level level, BotWorld world, Action<Vector2, int>? blasts, bool bombs = false)
    {
        Clear();
        if (!ReferenceEquals(shakingIn, level)) { shakingIn = level; shaking.Clear(); }
        // Orbs and icicles move before the archers in an update, balls and ghosts after. Local play asks in the middle of an
        // update (Player.Update).
        int moved = level.Updating ? 1 : 0;
        foreach (var e in level[GameTags.PlayerCollider])
        {
            if (!e.Collidable || e.Collider is not Collider c) continue;
            float l = c.Left, t = c.Top, r = c.Right, b = c.Bottom;
            switch (e)
            {
                case Spikeball ball:
                    BotMotion.Spikeball(Get(ballPivot, ball, ball.Position), Get(ballRadius, ball, 0f), Get(ballTurn, ball, 0f), Get(ballRate, ball, 1f), Get(ballDir, ball, 1), path);
                    Add(Get(ballExplodes, ball, false) ? HazardKind.Explosive : HazardKind.Deadly, path, l, t, r, b);
                    break;
                case Orb orb:
                {
                    bool explodes = Get(orbExplodes, orb, false);
                    if (Get(orbFalling, orb, false))
                    {
                        int n = Falling(world, orb.Position, Get(orbSpeed, orb, 0f), 0.2f, 4f, c, true, moved, 0, out var broke);
                        Add(HazardKind.FallingOrb, path.AsSpan(0, Math.Min(n, path.Length)), l, t, r, b, Seat(orb.CannotHit));
                        if (explodes) blasts?.Invoke(broke, n);
                    }
                    else
                    {
                        int n = 0; var broke = orb.Position;
                        if (explodes) n = Falling(world, orb.Position, 0f, 0.2f, 4f, c, true, 0, 0, out broke);
                        Array.Fill(path, orb.Position);
                        Add(HazardKind.Orb, path, l, t, r, b, Seat(orb.CannotHit), n < Look ? n : 0, broke);
                    }
                    break;
                }
                case Icicle ice:
                {
                    bool falls = Get(iceFalling, ice, false);
                    if (!falls && Get(iceCanFall, ice, true)) break;   // hanging: who touches it makes it fall, unhurt
                    int wait = 0;
                    if (!falls)
                    {
                        if (!shaking.TryGetValue(ice, out float since) || since > level.FrameCounter) shaking[ice] = since = level.FrameCounter;
                        wait = Math.Max(0, IcicleShakes - (int)(level.FrameCounter - since));
                    }
                    int n = Falling(world, ice.Position, falls ? Get(iceSpeed, ice, 0f) : 0f, 0.3f, 5f, c, false, moved, wait, out _);
                    Add(HazardKind.FallingIcicle, path.AsSpan(0, Math.Min(n, path.Length)), l, t, r, b, Seat(iceSpared?.GetValue(ice) as Entity));
                    break;
                }
                // Birdman's, in Dark World; a mod's tower may have some.
                case Tornado:
                    BotMotion.Constant(e.Position, BotWorld.SpeedOf(e, level.FrameCounter), path);
                    Add(HazardKind.Deadly, path, l, t, r, b);
                    break;
                // A body killed by a bramble arrow, brambles on it.
                case PlayerCorpse { BrambleCollidable: true } body:
                    Array.Fill(path, body.Position);
                    Add(HazardKind.Deadly, path, l, t, r, b, Safe(level, body.KillerIndex));
                    break;
                case ChaliceGhost ghost: Ghost(level, ghost); break;
                // Not while it appears (it touches nobody), nor for its first half second (it only pushes).
                case PlayerGhost ghost when !GhostBlind && ghost.State is 1 or 2:
                {
                    int wait = (int)MathF.Ceiling(Get(ghostDelay, ghost, null as Counter)?.Value ?? 0f); if (wait >= path.Length) break;
                    BotMotion.Drift(world, ghost.Position, ghost.Speed, path);
                    for (int k = 0; k < wait; k++) path[k] = new Vector2(ghost.X, -1000f);
                    Add(HazardKind.Ghost, path, l, t, r, b, Friends(level, ghost));
                    break;
                }
            }
        }
        foreach (var e in level[GameTags.LightSource])
        {
            if (e is Lava lava) Rise(lava);
            else if (e is BombPickup bomb)
            {
                int left = BotLootGame.BombIn(bomb);
                if (blasts != null) blasts(bomb.Position, left); else if (bombs) AddBomb(bomb.Position, left);
            }
        }
        // The variants whose bodies blow up: a second after the death, or while the dead archer holds a button for 40 frames.
        if (!BodyBlind && (blasts != null || bombs))
            foreach (var e in level[GameTags.Corpse])
                if (e is PlayerCorpse body && BodyBlast(level, world, body, out var where) is > 0 and var left)
                {
                    if (blasts != null) blasts(where, left); else AddBomb(where, left);
                }
        if (bombs && blasts == null) foreach (var e in level[GameTags.Arrow]) if (e is Arrow a && BotSearch.FuseLeft(a) is >= 0 and < BotBoxes.Horizon) AddBomb(BotSearch.BlastOf(level, world, a), BotSearch.FuseLeft(a));
    }

    /// <summary>The seats of a ghost's own team: it pushes them, whatever the friendly fire.</summary>
    static uint Friends(Level level, PlayerGhost ghost)
    {
        uint safe = 0;
        if (ghost.Allegiance != Allegiance.Neutral) foreach (var e in level[GameTags.Player]) if (e is Player p && p.Allegiance == ghost.Allegiance) safe |= 1u << p.PlayerIndex;
        return safe;
    }

    /// <summary>The seats the owner of a danger cannot hurt (no friendly fire).</summary>
    static uint Safe(Level level, int owner)
    {
        uint safe = 0;
        foreach (var e in level[GameTags.Player]) if (e is Player p && !level.Session.CanHurtPlayer(owner, p.PlayerIndex)) safe |= 1u << p.PlayerIndex;
        return safe;
    }

    /// <summary>A thing that falls after <paramref name="wait"/> frames, into <see cref="path"/>; the frames until it breaks.</summary>
    int Falling(BotWorld world, Vector2 at, float speed, float gravity, float max, Collider c, bool onThru, int moved, int wait, out Vector2 broke)
    {
        int first = moved + wait;
        // While it shakes it hurts nobody: out of the screen.
        for (int k = 0; k < first && k < path.Length; k++) path[k] = wait > 0 ? new Vector2(at.X, -1000f) : at;
        return first + BotMotion.Fall(world, at, speed, gravity, max, c.Left, c.Top, c.Right, c.Bottom, onThru, Look, first < path.Length ? path.AsSpan(first) : default, out broke);
    }

    /// <summary>The frames before this body blows up, and where it will be then; 0: it does not, or not soon.</summary>
    internal static int BodyBlast(Level level, BotWorld world, PlayerCorpse body, out Vector2 where)
    {
        where = body.Position;
        if (body.PlayerIndex < 0 || body.PrismHit || body.Squished != Vector2.Zero || level.Session.MatchSettings.Variants is not { } variants) return 0;
        bool held = variants.TriggerCorpses[body.PlayerIndex]; float lit = Get(bodyLit, body, 0f);
        if (held ? lit <= 0f : !variants.ExplodingCorpses[body.PlayerIndex]) return 0;
        int left = Math.Max(1, (int)MathF.Ceiling((1f - lit) * (held ? 40f : 60f) - 0.01f)); if (left >= Look) return 0;
        // It goes off before it moves.
        if (!body.Pinned && body.Ledge == 0) where = BotMotion.Body(world, body.Position, body.Speed, left - 1);
        return left;
    }

    void Rise(Lava lava)
    {
        if (lavaControl?.GetValue(lava) is not LavaControl control || lavaSine?.GetValue(lava) is not SineWave sine) return;
        bool upright = lava.Side is Lava.LavaSide.Bottom or Lava.LavaSide.Top;
        float at = upright ? lava.Y : lava.X, wave = sine.Counter; int from = -1, to = 0;
        var edge = path;
        for (int k = 0; k < edge.Length; k++)
        {
            wave += sine.Rate; float s = MathF.Sin(wave / 2f);
            at = BotMotion.LavaStep(at, lava.Side switch { Lava.LavaSide.Bottom => 243f - control.Target, Lava.LavaSide.Top => control.Target, Lava.LavaSide.Left => control.Target + 15f, _ => 305f - control.Target } + s);
            bool burns = lava.Side switch { Lava.LavaSide.Bottom => at < 230f, Lava.LavaSide.Right => at < 310f, _ => at > 10f };
            // Not burning yet: kept out of the screen until it does.
            edge[k] = upright ? new Vector2(0f, burns ? at : lava.Side == Lava.LavaSide.Bottom ? 600f : -600f) : new Vector2(burns ? at : lava.Side == Lava.LavaSide.Right ? 600f : -600f, 0f);
            if (burns) { if (from < 0) from = k; to = k + 1; }
        }
        if (from < 0) return;
        // The part on the screen (15 px at most): the lava does not wrap, the archers do.
        switch (lava.Side)
        {
            case Lava.LavaSide.Bottom: Add(HazardKind.LavaBelow, edge.AsSpan(0, to), 0f, 0f, BotWorld.Width, LavaDeep); break;
            case Lava.LavaSide.Top: Add(HazardKind.LavaAbove, edge.AsSpan(0, to), 0f, -LavaDeep, BotWorld.Width, 0f); break;
            case Lava.LavaSide.Left: Add(HazardKind.LavaLeft, edge.AsSpan(0, to), -LavaDeep, 0f, 0f, BotWorld.Height); break;
            default: Add(HazardKind.LavaRight, edge.AsSpan(0, to), 0f, 0f, LavaDeep, BotWorld.Height); break;
        }
    }
    const float LavaDeep = 12f;

    void Ghost(Level level, ChaliceGhost ghost)
    {
        int owner = Get(ghostOwner, ghost, -1); var team = Get(ghostTeam, ghost, Allegiance.Neutral); float best = float.MaxValue;
        foreach (var e in level[GameTags.Player])
        {
            if (e is not Player p || p.Dead || (team != Allegiance.Neutral ? p.Allegiance == team : p.PlayerIndex == owner)) continue;
            float d = ArrowPath.Distance(ghost.Position, p.Position);
            if (d < best) { best = d; GhostTarget = p.PlayerIndex; }
        }
        float grown = Get(ghostLerp, ghost, 0f);
        GhostAt = ghost.Position; GhostSpeed = Get(ghostSpeed, ghost, Vector2.Zero); GhostPush = 0.06f + 0.09f * grown; GhostMax = 1.2f + 1.2f * grown;
    }
}
