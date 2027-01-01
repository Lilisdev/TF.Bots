using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework;
using Monocle;
using TfBot;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>The running level as a tfbot/2 brain is shown it (docs/tfbot-v2.md, "What the host shows"). No WebAssembly here, and no shipped bot
/// reads it: <see cref="BrainViewLog"/> writes it down for a check out of the game.</summary>
internal sealed class BrainView
{
    readonly List<BrainArcher> archers = new(); readonly List<BrainArrow> arrows = new(); readonly List<BrainBox> boxes = new();
    readonly BotHazards hazards = new(); readonly byte[] tiles = new byte[BrainRecords.Tiles]; Level? tilesOf;
    /// <summary>Counted here: the game begins again at 0 with each session, and a brain forgets its plans when this changes.</summary>
    int round = -1;
    /// <summary>A bomb out of a chest: the half side of the square shown around its blast.</summary>
    const float BombHalf = 35f;

    internal static byte[] Match(Level level, int seat)
    {
        var s = level.Session; var teams = new int[BrainRecords.Seats];
        for (int i = 0; i < teams.Length; i++) teams[i] = TFGame.Players[i] ? Team(s, i) : -1;
        int mode = s.MatchSettings.Mode switch { Modes.HeadHunters => 1, Modes.TeamDeathmatch => 2, Modes.Quest => 3, Modes.DarkWorld => 4, _ => 0 };
        return BrainRecords.Match(seat, mode, s.MatchSettings.GoalScore, 60, 0, teams);
    }

    static int Team(Session s, int seat) => s.MatchSettings.Mode switch { Modes.TeamDeathmatch => s.GetScoreIndex(seat), Modes.Quest or Modes.DarkWorld => 0, _ => seat };

    /// <summary>Writes what archer <paramref name="me"/> is shown at <paramref name="frame"/>; its length.</summary>
    internal int Write(Span<byte> to, Level level, Player me, int frame)
    {
        var world = BotWorld.For(level); float now = level.FrameCounter;
        archers.Clear(); arrows.Clear(); boxes.Clear();
        for (int i = 0; i < BrainRecords.Seats; i++) if (TFGame.Players[i]) archers.Add(Archer(level, i));
        Blocks(level, now); Dangers(level, world, me); Arrows(level); Loot(level, now); Floors(level);

        bool fresh = !ReferenceEquals(tilesOf, level);
        if (fresh)
        {
            tilesOf = level; round++; var still = BotWorld.TilesOf(level);
            for (int y = 0; y < BrainRecords.TilesHigh; y++) for (int x = 0; x < BrainRecords.TilesWide; x++)
                tiles[y * BrainRecords.TilesWide + x] = still.SolidTile(x, y) ? (byte)1 : still.ThruTile(x, y) ? (byte)2 : (byte)0;
        }
        var m = level.Layers[0].GetFirst<Miasma>();
        var moment = new BrainMoment(frame, round, level.Ending ? BrainRound.Over : level.Session.RoundLogic?.RoundStarted ?? false ? BrainRound.Playing : BrainRound.Waiting,
            m == null ? 0f : BotMiasma.Width(m.Percent + m.SideWeight), m == null ? 0f : BotMiasma.Width(m.Percent - m.SideWeight), m is { Collidable: true });
        return BrainRecords.View(to, moment, CollectionsMarshal.AsSpan(archers), CollectionsMarshal.AsSpan(arrows), CollectionsMarshal.AsSpan(boxes), fresh ? tiles : default);
    }

    static BrainArcher Archer(Level level, int seat)
    {
        int team = Team(level.Session, seat);
        if (level.GetPlayer(seat) is not { Dead: false } p) return new BrainArcher(seat, team, 0f, 0f, 0f, 0f, BrainState.Dead, 1, BrainFlags.None, 0, null);
        var a = BotSearch.SnapshotFull(p);
        var state = p.State switch
        {
            Player.PlayerStates.Normal => BrainState.Normal, Player.PlayerStates.LedgeGrab => BrainState.Ledge, Player.PlayerStates.Ducking => BrainState.Ducking,
            Player.PlayerStates.Dodging => BrainState.Dodging, _ => BrainState.Other,
        };
        var flags = (a.OnGround ? BrainFlags.OnGround : 0) | (p.Aiming ? BrainFlags.Aiming : 0) | (p.HasShield ? BrainFlags.Shield : 0) | (p.HasWings ? BrainFlags.Wings : 0)
            | (a.WallStick > 0f && !a.OnGround ? BrainFlags.WallSliding : 0);
        // While it dodges: the dodge's frames, then the rest after it.
        int dodgeIn = a.Dodging ? Math.Max(1, a.DodgeEnd) + BotSim.DodgeCooldownTime : a.CooldownLeft;
        var held = new byte[p.Arrows.Count]; for (int k = 0; k < held.Length; k++) held[k] = (byte)(int)p.Arrows.Arrows[k];
        return new BrainArcher(seat, team, p.X, p.Y, p.Speed.X, p.Speed.Y, state, (int)p.Facing, flags, dodgeIn, held);
    }

    void Box(BrainFamily family, int detail, Entity e, Vector2 speed)
    {
        if (e.Collider is Collider c) boxes.Add(new BrainBox(family, detail, c.AbsoluteLeft, c.AbsoluteTop, c.AbsoluteRight, c.AbsoluteBottom, speed.X, speed.Y));
    }

    void Blocks(Level level, float now)
    {
        foreach (var e in level[GameTags.Solid]) if (e != level.Tiles && e.Collidable) Box(e is JumpPad ? BrainFamily.JumpPad : BrainFamily.Block, 0, e, BotWorld.SpeedOf(e, now));
        foreach (var e in level[GameTags.JumpThru]) if (e is LoopPlatform or RotatePlatform && e.Collidable) Box(BrainFamily.Platform, 0, e, BotWorld.SpeedOf(e, now));
    }

    /// <summary>What the bots foresee (BotHazards): each danger where it first hurts, and in how many frames.</summary>
    void Dangers(Level level, BotWorld world, Player me)
    {
        hazards.Read(level, world, null); var b = hazards.Boxes; int last = -1;
        for (int m = 0; m < b.Count; m++)
        {
            int of = b.SourceOf(m); var kind = hazards.KindOf(m);
            // A hanging orb hurts nobody.
            if (of == last || kind == HazardKind.Orb || hazards.Spares(m, me.PlayerIndex)) continue;
            int t = 0; while (t < BotBoxes.Horizon && !Shown(b, m, t)) t++;
            if (t == BotBoxes.Horizon) continue;
            last = of;
            float l = b.Left(m, t), top = b.Top(m, t), r = b.Right(m, t), low = b.Bottom(m, t), vx = 0f, vy = 0f;
            if (t + 1 < BotBoxes.Horizon && b.Right(m, t + 1) >= b.Left(m, t + 1)) { vx = b.Left(m, t + 1) - l; vy = b.Top(m, t + 1) - top; }
            // The lava goes on to the screen's edge.
            if (kind == HazardKind.LavaBelow) low = BotWorld.Height; else if (kind == HazardKind.LavaAbove) top = 0f;
            else if (kind == HazardKind.LavaLeft) l = 0f; else if (kind == HazardKind.LavaRight) r = BotWorld.Width;
            boxes.Add(new BrainBox(BrainFamily.Danger, t, l, top, r, low, vx, vy));
        }
        foreach (var e in level[GameTags.LightSource])
            if (e is BombPickup bomb) boxes.Add(new BrainBox(BrainFamily.Danger, BotLootGame.BombIn(bomb), e.X - BombHalf, e.Y - BombHalf, e.X + BombHalf, e.Y + BombHalf, 0f, 0f));
        foreach (var e in level[GameTags.PlayerCollider]) if (e is ChaliceGhost && hazards.GhostTarget == me.PlayerIndex) Box(BrainFamily.Danger, 0, e, hazards.GhostSpeed);
        foreach (var layer in level.Layers.Values)
            foreach (var piece in layer.GetList<Brambles>())
                if (BotSearch.BramblePatch(piece) is { } p) boxes.Add(new BrainBox(BrainFamily.Danger, p.From, p.At.X - p.Half.X, p.At.Y - p.Half.Y, p.At.X + p.Half.X, p.At.Y + p.Half.Y, 0f, 0f));
    }

    /// <summary>Its own box, not the copy across a border, once it is on the screen: a danger still to come waits outside (BotHazards).</summary>
    static bool Shown(BotBoxes b, int m, int t)
    {
        float x = (b.Left(m, t) + b.Right(m, t)) / 2f, y = (b.Top(m, t) + b.Bottom(m, t)) / 2f;
        return b.Right(m, t) >= b.Left(m, t) && x >= 0f && x < BotWorld.Width && y >= 0f && y < BotWorld.Height;
    }

    void Arrows(Level level)
    {
        foreach (var e in level[GameTags.Arrow])
        {
            if (e is not Arrow a) continue;
            int kind = (int)a.ArrowType, fuse = BotSearch.FuseLeft(a); bool flying = ArrowPath.Flying(a) || a.State == Arrow.ArrowStates.Drilling;
            if (!flying && fuse < 0 && BotLootGame.Lies(a)) boxes.Add(new BrainBox(BrainFamily.Arrow, kind, a.X - 1f, a.Y - 1f, a.X + 1f, a.Y + 1f, 0f, 0f));
            else arrows.Add(new BrainArrow(kind, a.PlayerIndex is >= 0 and < BrainRecords.Seats ? a.PlayerIndex : -1, a.X, a.Y, a.Speed.X, a.Speed.Y, !flying, fuse));
        }
    }

    void Loot(Level level, float now)
    {
        foreach (var e in level[GameTags.TreasureChest]) if (e is TreasureChest { State: TreasureChest.States.Closed }) Box(BrainFamily.Chest, 0, e, BotWorld.SpeedOf(e, now));
        foreach (var e in level[GameTags.PlayerCollectible])
        {
            if (e is not Pickup { Collidable: true } p || e is BombPickup) continue;
            bool arrow = p.PickupType <= (Pickups)Pickup.LAST_ARROW_PICKUP;
            Box(arrow ? BrainFamily.Arrow : BrainFamily.Pickup, arrow ? (int)BotLootGame.Arrows(p.PickupType) : (int)Kind(p.PickupType), e, BotWorld.SpeedOf(e, now));
        }
    }

    static BrainPickup Kind(Pickups p) => p switch
    {
        Pickups.Shield => BrainPickup.Shield, Pickups.Wings => BrainPickup.Wings, Pickups.SpeedBoots => BrainPickup.Boots, Pickups.Mirror => BrainPickup.Mirror, Pickups.TimeOrb => BrainPickup.TimeOrb,
        Pickups.DarkOrb => BrainPickup.DarkOrb, Pickups.LavaOrb => BrainPickup.LavaOrb, Pickups.SpaceOrb => BrainPickup.SpaceOrb, Pickups.ChaosOrb => BrainPickup.ChaosOrb, Pickups.Gem => BrainPickup.Gem, _ => BrainPickup.Unknown,
    };

    void Floors(Level level)
    {
        foreach (var e in level[GameTags.HotCoals]) if (e.Collidable) Box(BrainFamily.Coals, 0, e, Vector2.Zero);
        foreach (var e in level[GameTags.Ice]) if (e.Collidable) Box(BrainFamily.Ice, 0, e, Vector2.Zero);
        foreach (var e in level[GameTags.Mud]) if (e.Collidable) Box(BrainFamily.Mud, 0, e, Vector2.Zero);
    }
}

/// <summary>Tests only (TFBOTS_VIEWS=a folder): a file for each NOVA of a match, "TFBVIEW1", the match record, then for each of its frames the view's
/// length, the view, what it pressed (move x, move y, JUMP, DODGE, SHOOT) and whether it saw a danger that the check leaves out. tests/TfBotWasm.Tests plays NOVA in C over them.</summary>
internal sealed class BrainViewLog
{
    static readonly string? folder = Environment.GetEnvironmentVariable("TFBOTS_VIEWS") is { Length: > 0 } f ? f : null;
    internal static BrainViewLog? New() => folder == null ? null : new();

    readonly BrainView view = new(); readonly byte[] bytes = new byte[4 + BrainRecords.MaxViewBytes + 6]; FileStream? to; int frame, length;

    internal void See(Level level, Player me)
    {
        if (to == null)
        {
            Directory.CreateDirectory(folder!); to = new FileStream(Path.Combine(folder!, Guid.NewGuid().ToString("N") + ".views"), FileMode.CreateNew);
            to.Write("TFBVIEW1"u8); to.Write(BrainView.Match(level, me.PlayerIndex));
        }
        length = view.Write(bytes.AsSpan(4), level, me, frame++);
    }

    internal void Pressed(in NovaButtons b, bool apart)
    {
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes, length); int at = 4 + length;
        bytes[at++] = (byte)(sbyte)b.MoveX; bytes[at++] = (byte)(sbyte)b.MoveY; bytes[at++] = b.Jump ? (byte)1 : (byte)0; bytes[at++] = b.Dodge ? (byte)1 : (byte)0; bytes[at++] = b.Shoot ? (byte)1 : (byte)0;
        bytes[at++] = apart ? (byte)1 : (byte)0;
        to!.Write(bytes, 0, at); to.Flush();
    }
}
