// NOVA, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-nova
// @ 03a384738194daea86f719e532eec9db9e05ba0c (VSCode/AI: Guide.cs, Rollout.cs, NovaLogic.cs, World.cs,
// ArcherPhysics.cs, Difficulty.cs, TFModFortRiseAiNovaSettings.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
// Kept as upstream: the guide (BFS, up x4), the candidate draw, the scoring, the goal choice, the shot rule and
// Nova's own simplified physics. Only the Versus branch of the goal choice is here. No game type besides
// Vector2, so tests/TfBot.Tests compiles it alone; NovaBot.Game.cs reads the level into it.
using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>A flying (or stuck explosive) arrow as Nova sees it (upstream ThreatArrow).</summary>
internal struct NovaThreat
{
    public Vector2 Position, Speed;
    public float Radius, Weight, Hit;
    public bool Erratic, Blast;
}

/// <summary>Nova's photo of the level, taken once a frame (upstream WorldSnapshot): solid 10 px cells sampled at
/// their centres (jump-throughs are not solid for Nova), cells that kill now, the arrows and the enemies.</summary>
internal sealed class NovaWorld
{
    internal const int Cell = 10, Columns = 32, Rows = 24;
    public const float Width = Columns * Cell, Height = Rows * Cell;
    internal readonly bool[,] Solid = new bool[Columns, Rows], Deadly = new bool[Columns, Rows];
    public readonly List<NovaThreat> Arrows = new();
    public readonly List<Vector2> Enemies = new(), LooseArrows = new(), ArmedEnemies = new();

    /// <summary>An arrow that can hurt, weighed by its kind.</summary>
    internal void AddThreat(ArrowKind kind, Vector2 at, Vector2 speed)
    {
        float radius, weight, hit = 8f;
        switch (kind)
        {
            case ArrowKind.SuperBomb: radius = 48f; weight = 4f; hit = 42f; break;
            case ArrowKind.Bomb: radius = 30f; weight = 3f; hit = 26f; break;
            case ArrowKind.Bramble: radius = 16f; weight = 2f; hit = 12f; break;
            case ArrowKind.Laser: case ArrowKind.Prism: radius = 14f; weight = 2f; break;
            default: radius = 10f; weight = 1f; break;
        }
        Arrows.Add(new NovaThreat
        {
            Position = at, Speed = speed, Radius = radius, Weight = weight, Hit = hit,
            Blast = kind is ArrowKind.Bomb or ArrowKind.SuperBomb, Erratic = kind is ArrowKind.Laser or ArrowKind.Prism,
        });
    }

    public bool IsSolid(float x, float y) => Solid[Column(x), Row(y)];
    public bool IsDeadly(float x, float y) => Deadly[Column(x), Row(y)];
    static int Column(float x) => Math.Clamp((int)(WrapFar(x, Width) / Cell), 0, Columns - 1);
    static int Row(float y) => Math.Clamp((int)(WrapFar(y, Height) / Cell), 0, Rows - 1);
    static float WrapFar(float v, float span) { while (v < 0f) v += span; while (v >= span) v -= span; return v; }
    public float WrapX(float x) => WrapFar(x, Width);
    public float WrapY(float y) => WrapFar(y, Height);
    public static float DiffX(float from, float to) => Shortest(to - from, Width);
    public static float DiffY(float from, float to) => Shortest(to - from, Height);
    static float Shortest(float d, float span) { while (d > span / 2f) d -= span; while (d < -span / 2f) d += span; return d; }
}

/// <summary>Distance map to the goal (upstream Guide): BFS over the 32 × 24 cells from the goal,
/// wrapping both ways; a cell above costs 1 (reached falling), below 4 (a jump), sideways 1.</summary>
internal sealed class NovaGuide
{
    const int Cell = NovaWorld.Cell, UpCost = 4, FlatCost = 1, DownCost = 1;
    const int Columns = NovaWorld.Columns, Rows = NovaWorld.Rows;
    readonly int[,] distance = new int[Columns, Rows];
    readonly Queue<(int x, int y)> queue = new();
    bool built;

    public void Build(NovaWorld world, Vector2 goal)
    {
        built = true;
        for (int x = 0; x < Columns; x++) for (int y = 0; y < Rows; y++) distance[x, y] = int.MaxValue;
        var start = (x: Wrap((int)(goal.X / Cell), Columns), y: Wrap((int)(goal.Y / Cell), Rows));
        if (Solid(world, start.x, start.y))
        {
            start = NearestFree(world, start);
            if (start.x < 0) return;
        }
        distance[start.x, start.y] = 0;
        queue.Clear(); queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var at = queue.Dequeue();
            int here = distance[at.x, at.y];
            Step(world, at.x - 1, at.y, here + FlatCost);
            Step(world, at.x + 1, at.y, here + FlatCost);
            // Searched from the goal: the cell above is reached by falling to the goal.
            Step(world, at.x, at.y - 1, here + DownCost);
            Step(world, at.x, at.y + 1, here + UpCost);
        }
    }

    void Step(NovaWorld world, int x, int y, int cost)
    {
        x = Wrap(x, Columns); y = Wrap(y, Rows);
        if (Solid(world, x, y) || distance[x, y] <= cost) return;
        distance[x, y] = cost;
        queue.Enqueue((x, y));
    }

    /// <summary>The cost from this point; 500 where the goal cannot be reached.</summary>
    public float Cost(float x, float y)
    {
        if (!built) return 0f;
        int d = distance[Wrap((int)(x / Cell), Columns), Wrap((int)(y / Cell), Rows)];
        return d == int.MaxValue ? 500f : d;
    }

    static bool Solid(NovaWorld world, int x, int y) => world.IsSolid(x * Cell + Cell / 2f, y * Cell + Cell / 2f);

    static (int x, int y) NearestFree(NovaWorld world, (int x, int y) from)
    {
        for (int radius = 1; radius < 6; radius++)
            for (int dx = -radius; dx <= radius; dx++)
                for (int dy = -radius; dy <= radius; dy++)
                {
                    int x = Wrap(from.x + dx, Columns), y = Wrap(from.y + dy, Rows);
                    if (!Solid(world, x, y)) return (x, y);
                }
        return (-1, -1);
    }

    static int Wrap(int v, int span) { v %= span; return v < 0 ? v + span : v; }
}

/// <summary>A plan: inputs to play and its score (upstream Plan).</summary>
internal sealed class NovaPlan
{
    public NovaInput[] Inputs = Array.Empty<NovaInput>();
    public float Score;
    public int Played;
    public bool Exhausted => Played >= Inputs.Length;
}

/// <summary>Nova's search (upstream Rollout): draw <see cref="Candidates"/> input sequences of
/// <see cref="Horizon"/> frames (the first one straight at the goal, two built dodges when an arrow
/// passes within 24 px, the rest lasting random intentions), replay each in NovaPhysics, keep the
/// best score.</summary>
internal sealed class NovaRollout
{
    public int Candidates, Horizon;
    readonly Random random;

    public NovaRollout(int seed) { random = new Random(seed); }

    public NovaPlan Search(NovaState start, NovaWorld world, NovaGuide guide, Vector2 goal, bool danger, bool catching)
    {
        NovaPlan? best = null;
        bool threatened = Incoming(start, world, out var toward);
        for (int i = 0; i < Candidates; i++)
        {
            var inputs = Sample(start, goal, i, threatened, toward);
            float score = Simulate(start, inputs, world, guide, goal, danger, catching);
            if (best == null || score > best.Score) best = new NovaPlan { Inputs = inputs, Score = score };
        }
        return best!;
    }

    NovaInput[] Sample(NovaState start, Vector2 goal, int index, bool threatened, Vector2 toward)
    {
        var inputs = new NovaInput[Horizon];
        int toGoal = Math.Sign(NovaWorld.DiffX(start.X, goal.X));
        if (toGoal == 0) toGoal = 1;

        if (index == 0)
        {
            bool up = goal.Y < start.Y - 8f;
            for (int f = 0; f < Horizon; f++) inputs[f] = new NovaInput { MoveX = toGoal, Jump = up && f < 14 };
            return inputs;
        }
        if (threatened && index >= 1 && index <= 2) return DodgeCandidate(toward, index == 1, toGoal);

        int moveX = toGoal, moveY = 0, hold = 0;
        bool jump = false, dodge;
        for (int f = 0; f < Horizon; f++)
        {
            if (hold <= 0)
            {
                hold = random.Next(4, 18);
                int r = random.Next(100);
                moveX = r < 60 ? toGoal : (r < 80 ? -toGoal : 0);
                moveY = random.Next(100) < 25 ? (random.Next(2) == 0 ? -1 : 1) : 0;
                jump = random.Next(100) < 45;
                dodge = random.Next(100) < 20; // on the intention's first frame only
            }
            else dodge = false;
            hold--;
            inputs[f] = new NovaInput { MoveX = moveX, MoveY = moveY, Jump = jump, Dodge = dodge };
        }
        return inputs;
    }

    /// <summary>The most threatening arrow (closest pass over the horizon, extrapolated in a
    /// straight line) and its direction now; true when it passes within 24 px.</summary>
    bool Incoming(NovaState start, NovaWorld world, out Vector2 toward)
    {
        toward = Vector2.Zero;
        float bestApproach = float.MaxValue;
        foreach (var arrow in world.Arrows)
        {
            if (arrow.Erratic || arrow.Blast) continue;
            for (int f = 0; f < Horizon; f++)
            {
                var at = arrow.Position + arrow.Speed * f;
                float dx = NovaWorld.DiffX(start.X, at.X), dy = NovaWorld.DiffY(start.Y, at.Y);
                float distance = (float)Math.Sqrt(dx * dx + dy * dy);
                if (distance < bestApproach)
                {
                    bestApproach = distance;
                    toward = new Vector2(NovaWorld.DiffX(start.X, arrow.Position.X), NovaWorld.DiffY(start.Y, arrow.Position.Y));
                }
            }
        }
        return bestApproach < 24f && toward != Vector2.Zero;
    }

    /// <summary>Dodge now, into the arrow (catch) or across it (a quarter turn), then go to the goal.</summary>
    NovaInput[] DodgeCandidate(Vector2 toward, bool into, int toGoal)
    {
        var inputs = new NovaInput[Horizon];
        int dx = Math.Abs(toward.X) > 6f ? Math.Sign(toward.X) : 0;
        int dy = Math.Abs(toward.Y) > 6f ? Math.Sign(toward.Y) : 0;
        if (!into) { int swap = dx; dx = -dy; dy = swap; }
        if (dx == 0 && dy == 0) dx = into ? 1 : -1;
        for (int f = 0; f < Horizon; f++)
        {
            bool dodging = f < NovaPhysics.DodgeFrames;
            inputs[f] = new NovaInput { MoveX = dodging ? dx : toGoal, MoveY = dodging ? dy : 0, Jump = false, Dodge = f == 0 };
        }
        return inputs;
    }

    /// <summary>Replays the inputs and scores them: death (-10000 + 10 f), an arrow's contact
    /// (-8000 + 10 f; caught while dodging: +900 dry / +300), proximity within an arrow's radius
    /// (-(radius - d) × weight × 40 under fire / 12), grazing a deadly cell (-400 a frame), the
    /// closest guide distance reached (×3), the final height against the enemies, landing (+30),
    /// speed left (×2).</summary>
    float Simulate(NovaState state, NovaInput[] inputs, NovaWorld world, NovaGuide guide, Vector2 goal, bool danger, bool catching)
    {
        float score = 0f, closest = float.MaxValue;
        long caught = 0L;
        for (int f = 0; f < inputs.Length; f++)
        {
            state = NovaPhysics.Step(state, inputs[f], world);
            if (state.Dead) return -10000f + f * 10f;

            float dx = NovaWorld.DiffX(state.X, goal.X), dy = NovaWorld.DiffY(state.Y, goal.Y);
            float distance = guide.Cost(state.X, state.Y) * 8f + (float)Math.Sqrt(dx * dx + dy * dy) * 0.25f;
            if (distance < closest) closest = distance;

            for (int a = 0; a < world.Arrows.Count; a++)
            {
                if (a < 64 && (caught & (1L << a)) != 0L) continue;
                var arrow = world.Arrows[a];
                var at = arrow.Erratic ? arrow.Position : arrow.Position + arrow.Speed * f;
                float ax = NovaWorld.DiffX(state.X, at.X), ay = NovaWorld.DiffY(state.Y, at.Y);
                float near = (float)Math.Sqrt(ax * ax + ay * ay);
                bool contact = !arrow.Erratic && near < arrow.Hit + (state.Dodge > 0 ? 4f : 0f);
                if (contact)
                {
                    if (state.Dodge > 0 && !arrow.Blast)
                    {
                        score += catching ? 900f : 300f;
                        if (a < 64) caught |= 1L << a;
                        continue;
                    }
                    return -8000f + f * 10f;
                }
                if (state.Dodge > 0 && !arrow.Blast) continue;
                if (near < arrow.Radius) score -= (arrow.Radius - near) * arrow.Weight * (danger ? 40f : 12f);
            }

            if (world.IsDeadly(state.X, state.Y + NovaPhysics.HalfHeight + 4f) || world.IsDeadly(state.X + 6f, state.Y) || world.IsDeadly(state.X - 6f, state.Y))
                score -= 400f;
        }
        score -= closest * 3f;
        score += Standing(state, world);
        if (state.OnGround) score += 30f;
        score += Math.Abs(state.SpeedX) * 2f;
        return score;
    }

    const float StandingRange = 64f, StandingWidth = 24f;

    /// <summary>The final state's height against the enemies: under one within 24 px sideways
    /// and 8-64 px below, up to -220; above one, up to +90 (one enemy above is enough to spoil it).</summary>
    static float Standing(NovaState state, NovaWorld world)
    {
        float penalty = 0f, bonus = 0f;
        foreach (var enemy in world.Enemies)
        {
            float dx = NovaWorld.DiffX(state.X, enemy.X), dy = NovaWorld.DiffY(state.Y, enemy.Y);
            float side = Math.Abs(dx);
            if (side > StandingWidth) continue;
            float above = Math.Abs(dy);
            if (above < 8f || above > StandingRange) continue;
            float weight = (StandingWidth - side) / StandingWidth * (StandingRange - above) / StandingRange;
            if (dy < 0f) { float v = -220f * weight; if (v < penalty) penalty = v; }
            else { float v = 90f * weight; if (v > bonus) bonus = v; }
        }
        return penalty < 0f ? penalty : bonus;
    }
}

/// <summary>Nova's archer as the level has it now.</summary>
internal readonly record struct NovaArcher(Vector2 Pos, Vector2 Speed, bool OnGround, bool Dodging, int DodgeEnd, bool DodgeCooldown, int Arrows);

/// <summary>The buttons of one 60 Hz frame. JUMP and DODGE are pressed whenever they are held (upstream's loader
/// sends "pressed" with "held": a held jump presses again every frame); the aim is the move axis.</summary>
internal readonly record struct NovaButtons(int MoveX, int MoveY, bool Jump, bool Dodge, bool Shoot);

/// <summary>Nova's decision (upstream NovaLogic, Versus): photo, goal, a new plan when the last one is spent,
/// after <see cref="Commit"/> frames, or every frame under fire; then the plan's frame and the shot rule.
/// Upstream's menu defaults: 30 candidates, 90 frames, commit 6, range 160.</summary>
internal sealed class NovaLogic
{
    const int Candidates = 30, Horizon = 90, Commit = 6, ShootJitter = 18, ShootCooldownFrames = 24;
    const float Range = 160f, DangerRange = 70f;

    // Its own generators, seeded by the seat as upstream: never the game's Calc.Random.
    readonly Random random;
    readonly NovaRollout rollout;
    readonly NovaGuide guide = new();
    /// <summary>The photo the caller fills before each <see cref="Next"/>.</summary>
    internal readonly NovaWorld world = new();
    NovaPlan? plan;
    int shootCooldown;
    bool scavenging;

    public NovaLogic(int seat)
    {
        random = new Random(seat * 7919 + 13);
        rollout = new NovaRollout(seat * 104729 + 7) { Candidates = Candidates, Horizon = Horizon };
    }

    /// <summary>A new round: the plan and the shot cooldown are forgotten (the generators run on, as upstream).</summary>
    public void RoundStart() { plan = null; shootCooldown = 0; }

    public NovaButtons Next(in NovaArcher me)
    {
        var state = StateOf(me);
        var goal = ChooseGoal(me.Arrows, state);
        bool danger = UnderFire(state);
        if (plan == null || plan.Exhausted || plan.Played >= Commit || danger)
        {
            guide.Build(world, goal);
            plan = rollout.Search(state, world, guide, goal, danger, scavenging);
        }
        var input = plan.Exhausted ? default : plan.Inputs[plan.Played];
        plan.Played++;
        int x = input.MoveX, y = input.MoveY;
        bool shoot = Aim(me.Arrows, state, ref x, ref y);
        return new NovaButtons(x, y, input.Jump, input.Dodge, shoot);
    }

    /// <summary>Versus goal: the nearest enemy; dry, the cheapest of a loose arrow (×0.7), an
    /// armed enemy (×1) or the point 22 px above the nearest enemy's head (×1.2).</summary>
    Vector2 ChooseGoal(int arrows, NovaState state)
    {
        scavenging = arrows == 0;
        if (!scavenging) return world.Enemies.Count > 0 ? Nearest(state, world.Enemies) : new Vector2(state.X, state.Y);
        var best = new Vector2(state.X, state.Y); float bestCost = float.MaxValue;
        if (world.LooseArrows.Count > 0) Consider(state, Nearest(state, world.LooseArrows), 0.7f, ref best, ref bestCost);
        if (world.ArmedEnemies.Count > 0) Consider(state, Nearest(state, world.ArmedEnemies), 1f, ref best, ref bestCost);
        if (world.Enemies.Count > 0) { var head = Nearest(state, world.Enemies); head.Y -= 22f; Consider(state, head, 1.2f, ref best, ref bestCost); }
        return best;
    }

    static void Consider(NovaState state, Vector2 at, float weight, ref Vector2 best, ref float bestCost)
    {
        float dx = NovaWorld.DiffX(state.X, at.X), dy = NovaWorld.DiffY(state.Y, at.Y);
        float cost = (float)Math.Sqrt(dx * dx + dy * dy) * weight;
        if (cost < bestCost) { bestCost = cost; best = at; }
    }

    static Vector2 Nearest(NovaState state, List<Vector2> points)
    {
        var best = points[0]; float bestDistance = float.MaxValue;
        foreach (var p in points)
        {
            float dx = NovaWorld.DiffX(state.X, p.X), dy = NovaWorld.DiffY(state.Y, p.Y), d = dx * dx + dy * dy;
            if (d < bestDistance) { bestDistance = d; best = p; }
        }
        return best;
    }

    /// <summary>An arrow within 70 px + 2 × its radius, not flying away (unless explosive or erratic).</summary>
    bool UnderFire(NovaState state)
    {
        foreach (var arrow in world.Arrows)
        {
            float dx = NovaWorld.DiffX(state.X, arrow.Position.X), dy = NovaWorld.DiffY(state.Y, arrow.Position.Y);
            float range = DangerRange + arrow.Radius * 2f;
            if (dx * dx + dy * dy > range * range) continue;
            if (arrow.Weight < 2f && !arrow.Erratic && dx * arrow.Speed.X + dy * arrow.Speed.Y > 0f) continue;
            return true;
        }
        return false;
    }

    /// <summary>Upstream Aim: after the cooldown, with arrows and the nearest enemy within range and
    /// a clear line (6 px samples), set the move/aim axis to the target's 8-way direction (12 px
    /// dead zone) and press SHOOT for one frame (the game shoots on the next frame's release, aimed
    /// by that frame's axis); then a cooldown of 24 + random(18) frames. No lead: upstream aims at
    /// the target's current position.</summary>
    bool Aim(int arrows, NovaState state, ref int x, ref int y)
    {
        if (shootCooldown > 0) { shootCooldown--; return false; }
        if (arrows == 0 || world.Enemies.Count == 0) return false;
        var target = Nearest(state, world.Enemies);
        float dx = NovaWorld.DiffX(state.X, target.X), dy = NovaWorld.DiffY(state.Y, target.Y);
        float distance = (float)Math.Sqrt(dx * dx + dy * dy);
        if (distance > Range) return false;
        if (!Clear(state, dx, dy, distance)) return false;
        x = Math.Abs(dx) > 12f ? Math.Sign(dx) : 0;
        y = Math.Abs(dy) > 12f ? Math.Sign(dy) : 0;
        shootCooldown = ShootCooldownFrames + random.Next(ShootJitter);
        return true;
    }

    bool Clear(NovaState state, float dx, float dy, float distance)
    {
        int steps = (int)(distance / 6f);
        for (int i = 1; i <= steps; i++)
        {
            float t = i / (float)steps;
            if (world.IsSolid(state.X + dx * t, state.Y + dy * t)) return false;
        }
        return true;
    }

    /// <summary>Upstream StateOf: the dodge frames left (the game's dodgeEndCounter), the cooldown
    /// as 25 frames whenever it runs (upstream reads only the flag).</summary>
    static NovaState StateOf(in NovaArcher a) => new()
    {
        X = a.Pos.X, Y = a.Pos.Y, SpeedX = a.Speed.X, SpeedY = a.Speed.Y, OnGround = a.OnGround,
        Dodge = a.Dodging ? Math.Max(1, a.DodgeEnd) : 0,
        DodgeCooldown = a.DodgeCooldown ? NovaPhysics.DodgeCooldownFrames : 0,
    };
}

/// <summary>Nova's archer state in its own physics copy (upstream ArcherState).</summary>
internal struct NovaState
{
    public float X, Y, SpeedX, SpeedY;
    public int VarJump, Cling, Dodge, DodgeCooldown;
    public bool OnGround, Dead;
}

/// <summary>Nova's buttons for one frame (upstream ArcherInput).</summary>
internal struct NovaInput
{
    public int MoveX, MoveY;
    public bool Jump, Dodge;
}

/// <summary>Nova's physics copy (upstream ArcherPhysics): constants from Player.NormalUpdate,
/// point collisions against a 10 px solid grid (jump-throughs are not in it), moves one pixel at a
/// time, wall slide and wall jump, a dodge of 20 frames decaying ×0.85 then 25 frames of cooldown.</summary>
internal static class NovaPhysics
{
    public const float MaxRun = 1.5f, RunAccelGround = 0.15f, RunAccelAir = 0.1f, OverMaxDecel = 0.03f;
    public const float FrictionGround = 0.2f, FrictionAir = 0.14f;
    public const float Gravity = 0.3f, GravityHeld = 0.15f, MaxFall = 2.8f, WallSlideFall = 1.6f;
    public const float JumpSpeed = -3.2f, JumpBoostX = 0.5f, WallJumpX = 2f;
    public const float DodgeSpeed = 5.5f, DodgeDecay = 0.85f;
    public const int DodgeFrames = 20, DodgeCooldownFrames = 25;
    public const float HalfWidth = 4f, HalfHeight = 5f;

    /// <summary>One frame (upstream order: horizontal speed, then vertical, then the move axis by axis).</summary>
    public static NovaState Step(NovaState s, NovaInput input, NovaWorld world)
    {
        if (s.Dead) return s;

        if (s.Dodge > 0)
        {
            s.Dodge--;
            s.DodgeCooldown = DodgeCooldownFrames;
            s.SpeedX *= DodgeDecay;
            s.SpeedY *= DodgeDecay;
        }
        else
        {
            if (s.DodgeCooldown > 0) s.DodgeCooldown--;
            if (input.Dodge && s.DodgeCooldown == 0)
            {
                int dx = input.MoveX, dy = input.MoveY;
                if (dx == 0 && dy == 0) { dx = Math.Sign(s.SpeedX); if (dx == 0) dx = 1; }
                float len = (float)Math.Sqrt(dx * dx + dy * dy);
                s.SpeedX = dx / len * DodgeSpeed;
                s.SpeedY = dy / len * DodgeSpeed;
                s.Dodge = DodgeFrames;
                s.VarJump = 0;
            }
        }

        if (s.Dodge == 0)
        {
            if (input.MoveX == 0) s.SpeedX = Approach(s.SpeedX, 0f, s.OnGround ? FrictionGround : FrictionAir);
            else if (Math.Abs(s.SpeedX) > MaxRun && Math.Sign(s.SpeedX) == input.MoveX) s.SpeedX = Approach(s.SpeedX, MaxRun * input.MoveX, OverMaxDecel);
            else
            {
                float accel = s.OnGround ? RunAccelGround : RunAccelAir;
                if (s.DodgeCooldown > 0) accel *= 0.8f;
                s.SpeedX = Approach(s.SpeedX, MaxRun * input.MoveX, accel);
            }

            if (input.Jump && (s.OnGround || s.Cling != 0))
            {
                if (s.OnGround) { s.SpeedY = JumpSpeed; s.SpeedX += JumpBoostX * input.MoveX; }
                else { s.SpeedY = JumpSpeed; s.SpeedX = -s.Cling * WallJumpX; } // wall jump: away from the wall
                s.VarJump = 12; s.OnGround = false; s.Cling = 0;
            }

            if (!s.OnGround)
            {
                float g = s.SpeedY <= 1f && input.Jump && s.VarJump > 0 ? GravityHeld : Gravity;
                float terminal = MaxFall;
                if (input.MoveX != 0 && world.IsSolid(s.X + input.MoveX * (HalfWidth + 1f), s.Y)) { terminal = WallSlideFall; s.Cling = input.MoveX; }
                else s.Cling = 0;
                s.SpeedY = Approach(s.SpeedY, terminal, g);
            }
            if (s.VarJump > 0) s.VarJump--;
        }

        s = MoveX(s, s.SpeedX, world);
        s = MoveY(s, s.SpeedY, world);

        s.OnGround = world.IsSolid(s.X, s.Y + HalfHeight + 1f) && s.SpeedY >= 0f;
        if (s.OnGround) { s.SpeedY = 0f; s.Cling = 0; }
        if (world.IsDeadly(s.X, s.Y)) s.Dead = true;
        return s;
    }

    static NovaState MoveX(NovaState s, float amount, NovaWorld world)
    {
        int step = Math.Sign(amount); float left = Math.Abs(amount);
        while (left > 0f)
        {
            float move = Math.Min(1f, left); left -= move;
            float next = s.X + move * step;
            if (world.IsSolid(next + step * HalfWidth, s.Y)) { s.SpeedX = 0f; break; }
            s.X = world.WrapX(next);
        }
        return s;
    }

    static NovaState MoveY(NovaState s, float amount, NovaWorld world)
    {
        int step = Math.Sign(amount); float left = Math.Abs(amount);
        while (left > 0f)
        {
            float move = Math.Min(1f, left); left -= move;
            float next = s.Y + move * step;
            if (world.IsSolid(s.X, next + step * HalfHeight)) { s.SpeedY = 0f; break; }
            s.Y = world.WrapY(next);
        }
        return s;
    }

    static float Approach(float value, float target, float amount) =>
        value < target ? Math.Min(value + amount, target) : Math.Max(value - amount, target);
}
