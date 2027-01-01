// NOVA, by ebe1kenobi: the reading of the level. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-nova
// @ 03a384738194daea86f719e532eec9db9e05ba0c (VSCode/AI: Guide.cs, Rollout.cs, NovaLogic.cs, World.cs,
// ArcherPhysics.cs, Difficulty.cs, TFModFortRiseAiNovaSettings.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>Nova in a match: one decision per 60 Hz frame of game time, the buttons held in between (at
/// 240 updates a second). It reads the level as it is now (no reaction time) and writes nothing to it; its random
/// draws are its own.</summary>
internal sealed class NovaBot : TF.Bots.IBotBrain
{
    NovaLogic? logic;
    NovaButtons current;
    float accum;
    bool started;
    Level? tilesOf;
    BotWorld? tiles;
    /// <summary>Tests only: what a tfbot/2 brain would be shown, written down beside what this one does.</summary>
    readonly BrainViewLog? log = BrainViewLog.New();
    bool apart;

    /// <summary>The last <see cref="Decide"/> began a new frame: JUMP and DODGE held in it are pressed again (NovaButtons).</summary>
    internal bool NewFrame { get; private set; }

    public void Reset() { logic?.RoundStart(); current = default; accum = 0f; started = false; NewFrame = false; }

    public TF.Bots.BotButtons Decide(in TF.Bots.BotView view)
    {
        // What is left over counts for the next frame (BotFrames.Over): 60 decisions a second on any screen (critique 1/1).
        NewFrame = BotFrames.Over(ref accum, view.TimeMult > 0f ? view.TimeMult : 1f) || !started;
        if (NewFrame)
        {
            started = true;
            logic ??= new NovaLogic(view.Index);
            Capture(view.Level, view.Me, logic.world); log?.See(view.Level, view.Me);
            var a = BotSearch.Snapshot(view.Me);
            current = logic.Next(new NovaArcher(a.Pos, a.Speed, a.OnGround, a.Dodging, a.DodgeEnd, a.DodgeCooldown, a.Arrows)); log?.Pressed(current, apart);
        }
        var aim = new Vector2(current.MoveX, current.MoveY);
        return new TF.Bots.BotButtons
        {
            MoveX = current.MoveX, MoveY = current.MoveY, Aim = aim == Vector2.Zero ? aim : Vector2.Normalize(aim),
            Jump = current.Jump, Dodge = current.Dodge, Shoot = current.Shoot,
        };
    }

    void Capture(Level level, Player me, NovaWorld w)
    {
        if (!ReferenceEquals(level, tilesOf) || tiles == null) { tilesOf = level; tiles = BotWorld.TilesOf(level); }
        // Where the miasma kills now (Versus, or a boss's with a side weight).
        var m = level.Layers[0].GetFirst<Miasma>();
        bool deadly = m != null && m.Collidable;
        float left = deadly ? BotMiasma.Width(m!.Percent + m.SideWeight) : 0f, right = deadly ? BotMiasma.Width(m!.Percent - m.SideWeight) : 0f;
        for (int x = 0; x < NovaWorld.Columns; x++)
        {
            float cx = x * NovaWorld.Cell + NovaWorld.Cell / 2f;
            bool dead = deadly && (cx < left || cx >= NovaWorld.Width - right);
            for (int y = 0; y < NovaWorld.Rows; y++) { w.Solid[x, y] = tiles.SolidTile(x, y); w.Deadly[x, y] = dead; }
        }
        // Every other solid of the map where it is now: moving, crumbling, switch blocks...
        foreach (var e in level[GameTags.Solid])
            if (e != level.Tiles && e.Collidable && e.Collider is Collider c) Fill(w.Solid, c.AbsoluteLeft, c.AbsoluteTop, c.AbsoluteRight, c.AbsoluteBottom, NovaWorld.Cell / 2f);

        // The level's other dangers (BotHazards), where they are and will be soon: it has no way to be told when.
        blasts.Clear(); dangers.Read(level, BotWorld.For(level), addBlast ??= (at, _) => blasts.Add(at)); apart = blasts.Count > 0;
        for (int d = 0; d < dangers.Boxes.Count; d++)
        {
            if (dangers.KindOf(d) == HazardKind.Orb || dangers.Spares(d, me.PlayerIndex)) continue;
            apart = true;
            for (int t = 0; t <= DangerLook; t += 4) Fill(w.Deadly, dangers.Boxes.Left(d, t), dangers.Boxes.Top(d, t), dangers.Boxes.Right(d, t), dangers.Boxes.Bottom(d, t), NovaWorld.Cell);
        }

        w.Arrows.Clear(); w.LooseArrows.Clear();
        foreach (var e in level[GameTags.Arrow])
        {
            if (e is not Arrow a) continue;
            var kind = BotSearch.KindOf(a);
            bool flying = ArrowPath.Flying(a) || a.State == Arrow.ArrowStates.Drilling;
            bool lit = BotSearch.FuseLeft(a) >= 0;
            // A stuck plain arrow is scenery (a pickup); a stuck bomb with a fuse is still a threat.
            if (flying || lit) w.AddThreat(kind, a.Position, flying ? a.Speed : Vector2.Zero);
            else if (BotLootGame.Lies(a) && kind is not (ArrowKind.Bolt or ArrowKind.Laser or ArrowKind.Bramble))
                w.LooseArrows.Add(a.Position);
        }
        // The bomb out of a chest, an exploding orb where it will break, a body that blows up: lit bombs, whoever lit them.
        foreach (var at in blasts) w.AddThreat(ArrowKind.Bomb, at, Vector2.Zero);

        w.Enemies.Clear(); w.ArmedEnemies.Clear();
        foreach (var e in level[GameTags.Player])
        {
            if (e is not Player p || p == me || p.Dead || !me.IsEnemy(p)) continue;
            w.Enemies.Add(p.Position);
            if (p.Arrows.HasArrows) w.ArmedEnemies.Add(p.Position);
        }
    }

    const int DangerLook = 16;
    readonly BotHazards dangers = new();
    readonly List<Vector2> blasts = new(); Action<Vector2, int>? addBlast;

    /// <summary>The cells whose centre is in the box; <paramref name="reach"/> above half a cell widens it by the difference (a
    /// danger: NOVA's archer is a point to it).</summary>
    static void Fill(bool[,] cells, float left, float top, float right, float bottom, float reach)
    {
        const float Half = NovaWorld.Cell / 2f;
        float more = reach - Half;
        int x0 = Math.Max(0, (int)Math.Ceiling((left - more - Half) / NovaWorld.Cell)), y0 = Math.Max(0, (int)Math.Ceiling((top - more - Half) / NovaWorld.Cell));
        for (int x = x0; x < NovaWorld.Columns && x * NovaWorld.Cell + Half < right + more; x++)
            for (int y = y0; y < NovaWorld.Rows && y * NovaWorld.Cell + Half < bottom + more; y++) cells[x, y] = true;
    }
}
