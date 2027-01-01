using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Buttons for one simulated frame (the subset of InputState the bot uses).</summary>
internal struct SimInput
{
    public int MoveX, MoveY;
    public Vector2 Aim;
    public bool Jump, JumpPressed, DodgeCheck, DodgePressed, Shoot;
}

/// <summary>One archer in the forward model. Position is the archer's centre (the game's
/// Player.Position); its hitbox is 8 × 14 from (-4, -6), as the game's normal hitbox, or 8 × 6
/// from (-4, 2) while ducking (down held on the ground with no sideways input).</summary>
internal struct SimArcher
{
    public Vector2 Pos, Speed;
    public bool OnGround, CanVarJump, DodgeCooldown, Sliding, Aiming, Dodging, Ducking;
    public int Grace, DodgeEnd, DodgeStall, CooldownLeft, Arrows, Facing;
    /// <summary>Walls in the model (docs/bot.md, "Walls and ledges (11/12)"): wall slide, wall
    /// jump (also out of a dodge) and the ledge grab as in TowerFall's Player. Off: BotSim as
    /// before (none of the fields below is read or changed).</summary>
    public bool Walls;
    /// <summary>Hanging on a ledge (the game's LedgeGrab state; facing the wall).</summary>
    public bool Ledge;
    /// <summary>The wall slide's fall cap above its start (the game's wallStickMax - 0.5: it grows
    /// 0.01 a frame of sliding up to 1.6, back to 0.5 on the ground and after a wall jump).</summary>
    public float WallStick;
    /// <summary>The game's autoMove: the move held for the player (AutoMove's direction) for
    /// AutoMoveLeft more frames, after a wall jump (12) or a jump off a ledge (6).</summary>
    public int AutoMove, AutoMoveLeft;
    /// <summary>The game's graceLedgeDir: after letting go of a ledge, a jump within the grace
    /// frames with the move held away from the wall kicks off it.</summary>
    public int GraceLedgeDir;
    /// <summary>The game's jump buffer (jumpBufferCounter): a jump press counts for 6 frames, so
    /// it jumps on landing, wall jumps on reaching a wall, kicks off a ledge just let go of.</summary>
    public int JumpBuffer;
    /// <summary>The last floor was a jump pad (the game's lastPlatform): a jump from it, or within its grace, goes higher.</summary>
    public bool Pad;
    /// <summary>The game's autoBounce (thrown by hot coals or a danger): it rises as if JUMP were held.</summary>
    public bool AutoBounce;
    /// <summary>1 less the game's slipperyControl: 1 on ice, 0.1 less each frame in the air, 0 on any other floor.</summary>
    public float Slip;
    /// <summary>Speed boots (runs and picks up speed 1.4 times as fast) and wings: no wall slide or wall jump; a jump in the air is a
    /// flap, after which it weighs less for a while (<see cref="Flap"/>: 1 less the game's flapGravity), and JUMP held glides.</summary>
    public bool Boots, Wings;
    public float Flap;
    /// <summary>The match's rules for this archer (variants): it may not dodge (its cooldown never ends), its dodge goes further, its
    /// arrows weigh, a dodge drops one; every floor slips (1) or none does (-1).</summary>
    public bool NoDodge, FarDodge, Heavy, Clumsy;
    public sbyte Floors;
    /// <summary>The second jump in the air (a variant): 0 not in this match, 1 used, 2 ready.</summary>
    public byte AirJump;
    /// <summary>Frames it hangs where it caught an arrow, still in its dodge (the game's dodgeCatchCounter).</summary>
    public int Held;
    /// <summary>In the cage of a prism arrow it caught, for <see cref="CageLeft"/> more frames, around <see cref="CageAt"/>.</summary>
    public int CageLeft;
    public Vector2 CageAt;
}

/// <summary>The bot's forward model of TowerFall at 60 steps per second (one step = one game
/// frame at TimeMult 1). Re-derived from the game's behaviour, constants as in the game:
/// run 1.5 px/frame (accel 0.15 ground / 0.1 air, friction 0.2 / 0.14), gravity 0.3 (0.15 while
/// jump is held and rising slower than 1, the variable jump), max fall 2.8 (3.5 holding down),
/// jump -3.2 with +0.5 sideways, 6 grace frames off a ledge; dodge: 5.5 px/frame along the aim's
/// 8-way direction (×1.4 sliding when dodging down on the ground), speed ×0.85 per frame, 20
/// frames (+ up to 5 while DODGE is held), invulnerable throughout, 25 frames of cooldown after;
/// a jump within the dodge's 12 grace frames from the ground is the hyperdash (slide speed set
/// to 2.8, else clamped to 1.8); a dodge that meets a floor or wall turns its whole speed onto the
/// other axis. Exact: body, ducking and catch hitboxes, dodge timing, jumps (a jump while aiming
/// has no sideways boost). Approximate: walls are 10 px tiles (BotWorld), no wall slide/wall
/// jump, no ledge grab (unless SimArcher.Walls: then wall slide, wall jump and ledge grab as in
/// the game's Player), no corner slipping. Jump pads, hot coals, ice and mud as BotWorld has them
/// (approximate: whole tiles); the dangers are met by the search (BotHazards).</summary>
internal static class BotSim
{
    const float Gravity = 0.3f, MaxFall = 2.8f, FastFall = 3.5f, JumpSpeed = -3.2f, JumpHBoost = 0.5f;
    const float MaxRun = 1.5f, RunAccel = 0.15f, AirRunAccel = 0.1f, Friction = 0.2f, AirFriction = 0.14f;
    const float DodgeSpeed = 5.5f, DodgeMult = 0.85f, SlideMult = 1.4f, FarMult = 1.8f;
    internal const float PadJumpSpeed = -4.3f;
    const float CoalsJump = -2.8799999f, CoalsBounce = -2.24f, MudRun = 0.6f, MudFriction = 0.1f, MudDodge = 0.4f, IceGrip = 0.35f;
    // Walls (Player.cs: WALLSTICK_START/ADD/MAX_FALL, WallJump's speeds, autoMove frames).
    // Speed boots and wings (Player.MaxRunSpeed, WingsJump, NormalUpdate), a prism's cage (40 x 40, its sides 5 px).
    const float BootsRun = 1.4f, FlapSpeed = -1.4f, GlideFall = 0.8f, GlideFrom = -1f, WingFriction = 0.2f, LandLoss = 0.6f, HeadBounce = 1.5f;
    internal const int CageTime = 120, CatchHold = 10;
    const float CageX = 11f, CageUp = 9f, CageDown = 7f;
    const float WallStickStart = 0.5f, WallStickAdd = 0.01f, WallStickMaxFall = 1.6f, WallJumpHSpeed = 2f;
    internal const int JumpBufferTime = 6, WallJumpAutoMove = 12, LedgeJumpAutoMove = 6, LedgeReleaseGrace = 12, DodgeWallJumpLimit = 12;
    internal const int DodgeTime = 20, DodgeStallTime = 5, DodgeCooldownTime = 25, DodgeGrace = 12, JumpGrace = 6;

    static float Approach(float v, float target, float step) =>
        v < target ? Math.Min(v + step, target) : Math.Max(v - step, target);

    static bool Blocked(BotWorld w, float x, float y) => w.SolidBox(x - 4f, y - 6f, x + 4f, y + 8f);

    public static bool Grounded(BotWorld w, Vector2 p) =>
        w.SolidBox(p.X - 4f, p.Y + 8f, p.X + 4f, p.Y + 9f) || w.OnThru(p.X - 4f, p.X + 4f, p.Y + 8f);

    /// <summary>One frame of the archer under <paramref name="input"/>. Returns true when it
    /// released a shot this frame (the caller spawns the arrow at <paramref name="shotFrom"/>,
    /// the archer's position before this frame's move, as the game shoots before moving).</summary>
    public static bool Step(BotWorld w, ref SimArcher a, in SimInput input, out Vector2 shotFrom)
    {
        bool shot = Free(w, ref a, input, out shotFrom);
        if (a.CageLeft > 0) Caged(ref a);
        return shot;
    }

    /// <summary>The cage's inside is 30 x 30: only its captive cannot leave it.</summary>
    static void Caged(ref SimArcher a)
    {
        a.CageLeft--;
        float dx = BotWorld.Delta(a.Pos.X - a.CageAt.X, BotWorld.Width), dy = BotWorld.Delta(a.Pos.Y - a.CageAt.Y, BotWorld.Height);
        if (Math.Abs(dx) > CageX) { a.Pos.X = BotWorld.WrapX(a.CageAt.X + Math.Sign(dx) * CageX); a.Speed.X = 0f; }
        if (dy < -CageUp) { a.Pos.Y = BotWorld.WrapY(a.CageAt.Y - CageUp); a.Speed.Y = Math.Max(0f, a.Speed.Y); }
        else if (dy >= CageDown) { a.Pos.Y = BotWorld.WrapY(a.CageAt.Y + CageDown); if (a.Speed.Y >= 0f) { a.Speed.Y = 0f; a.OnGround = true; } }
    }

    internal static void Cage(ref SimArcher a) { a.CageAt = a.Pos; a.CageLeft = CageTime; }

    static bool Free(BotWorld w, ref SimArcher a, in SimInput input, out Vector2 shotFrom)
    {
        var floor = w.HasFloors || a.Floors > 0 ? Stand(w, ref a) : BotWorld.Floor.Plain;
        if (a.AirJump == 1 && (a.OnGround || a.Ledge)) a.AirJump = 2;
        if (w.HasPads && a.OnGround) a.Pad = w.OnPad(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f);
        if (a.Walls) return WallsStep(w, ref a, input, floor, out shotFrom);
        bool shot = false;
        shotFrom = a.Pos;
        if (a.Dodging) DodgeFrame(w, ref a, input, floor);
        else
        {
            NormalFrame(ref a, input, floor);
            if (input.DodgePressed && !a.DodgeCooldown) EnterDodge(ref a, input, floor);
            else if ((floor & BotWorld.Floor.Coals) != 0) Coals(ref a, input);
            else if (input.JumpPressed && a.Grace > 0)
            {
                if (input.MoveY == 1 && input.MoveX == 0 && a.OnGround && w.OnThru(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f))
                    a.Pos.Y += 3f; // drop through the jump-through
                else Jump(ref a, input);
            }
            else if (input.JumpPressed && a.AirJump == 2) JumpAgain(ref a, input);
            else if (input.JumpPressed && a.Wings) Flap(ref a);
            // The game shoots on SHOOT's release (aiming while held).
            if (input.Shoot && a.Arrows > 0) a.Aiming = true;
            else if (a.Aiming) { a.Aiming = false; shot = true; a.Arrows--; }
            if (!a.Dodging) Move(w, ref a);
        }
        // The game ducks on the ground with down and no sideways input (its small hitbox).
        a.Ducking = !a.Dodging && a.OnGround && input.MoveY == 1 && input.MoveX == 0;
        if (a.CooldownLeft > 0 && --a.CooldownLeft == 0) a.DodgeCooldown = false;
        return shot;
    }

    /// <summary>What the archer stands on, and its hold on it (ice).</summary>
    static BotWorld.Floor Stand(BotWorld w, ref SimArcher a)
    {
        if (!a.OnGround) { if (a.Slip > 0f) a.Slip = Math.Max(0f, a.Slip - 0.1f); return BotWorld.Floor.Plain; }
        var floor = w.FloorUnder(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f);
        a.Slip = a.Floors > 0 || a.Floors == 0 && (floor & BotWorld.Floor.Ice) != 0 ? 1f : 0f;
        return floor;
    }

    /// <summary>Player.HotCoalsBounce: the floor throws it up, higher with JUMP held.</summary>
    static void Coals(ref SimArcher a, in SimInput input)
    {
        if (a.Speed.Y < 0f) return;
        a.Speed.Y = input.Jump ? CoalsJump : CoalsBounce;
        a.Speed.X = Math.Clamp(a.Speed.X + input.MoveX * 0.3f, -3f, 3f);
        a.AutoBounce = a.CanVarJump = true; a.Grace = 0; a.OnGround = false;
    }

    /// <summary>Player.Bounce, off a hanging orb.</summary>
    internal static void Bounce(ref SimArcher a, int moveX)
    {
        a.Grace = 0; a.JumpBuffer = 0; a.AutoBounce = false;
        a.Speed.Y = JumpSpeed;
        if (moveX != 0 && !a.Aiming) a.Speed.X += JumpHBoost * moveX;
        a.CanVarJump = true; a.OnGround = false;
        if (a.AirJump != 0) a.AirJump = 2;
    }

    /// <summary>Player.Jump out of the air: a push sideways that turns the archer round.</summary>
    static void JumpAgain(ref SimArcher a, in SimInput input)
    {
        a.AirJump = 1; a.Grace = 0; a.JumpBuffer = 0; a.AutoBounce = false; a.CanVarJump = true;
        a.Speed.Y = JumpSpeed;
        if (input.MoveX == 0) return;
        if (!a.Aiming) a.Speed.X += input.MoveX;
        if (Math.Sign(a.Speed.X) != input.MoveX || Math.Abs(a.Speed.X) < 2f) a.Speed.X = 2f * input.MoveX;
    }

    /// <summary>Step with walls (SimArcher.Walls), in the game's order (Player.Update, then
    /// NormalUpdate / DodgingUpdate / LedgeGrabUpdate): the autoMove overrides the move; on a
    /// ledge the archer hangs until it lets go (down, or the move not toward the wall), jumps,
    /// dodges or shoots; in the air, holding toward a wall within 2 px (feet 5 px clear of
    /// solids) caps the fall at the wall stick; a jump with no grace left next to a wall is a wall
    /// jump (3.2 up, 2 away, the move held away for 12 frames), out of a dodge too (in its first 8
    /// frames: the dodge restarts up-diagonal away from the wall); after a move with the speed
    /// falling, the move toward a wall and up not held, a ledge 0-9 px above grabs the archer.</summary>
    static bool WallsStep(BotWorld w, ref SimArcher a, in SimInput raw, BotWorld.Floor floor, out Vector2 shotFrom)
    {
        bool shot = false;
        shotFrom = a.Pos;
        var input = raw;
        if (a.JumpBuffer > 0) a.JumpBuffer--;
        if (raw.JumpPressed) a.JumpBuffer = JumpBufferTime;
        if (a.AutoMoveLeft > 0) { input.MoveX = a.AutoMove; a.AutoMoveLeft--; }
        if (a.OnGround && a.Speed.Y > -0.02f) { a.WallStick = 0f; a.GraceLedgeDir = 0; }
        // The ledge reads the press itself; the normal and dodging states the buffer too.
        if (a.Ledge) { input.JumpPressed = raw.JumpPressed; LedgeFrame(w, ref a, input); }
        else if (a.Dodging) { input.JumpPressed = a.JumpBuffer > 0; DodgeFrame(w, ref a, input, floor); }
        else
        {
            bool wasGround = a.OnGround;
            NormalFrame(ref a, input, floor, w);
            if (input.DodgePressed && !a.DodgeCooldown) EnterDodge(ref a, input, floor);
            else if ((floor & BotWorld.Floor.Coals) != 0) Coals(ref a, input);
            else if (a.JumpBuffer > 0)
            {
                if (a.Grace > 0)
                {
                    // The drop through a jump-through is the ducking state's: the press itself.
                    if (raw.JumpPressed && input.MoveY == 1 && input.MoveX == 0 && a.OnGround && w.OnThru(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f))
                        a.Pos.Y += 3f;
                    else Jump(ref a, input, raw.MoveX == a.GraceLedgeDir ? a.GraceLedgeDir : 0);
                }
                else if (!a.Wings && CanWallJump(w, a.Pos, -1)) WallJump(ref a, 1);
                else if (!a.Wings && CanWallJump(w, a.Pos, 1)) WallJump(ref a, -1);
                else if (a.AirJump == 2) JumpAgain(ref a, input);
                else if (a.Wings) Flap(ref a);
            }
            // The game faces the held move again before moving (a wall jump's facing lasts one frame).
            if (input.MoveX != 0) a.Facing = input.MoveX;
            if (input.Shoot && a.Arrows > 0) a.Aiming = true;
            else if (a.Aiming) { a.Aiming = false; shot = true; a.Arrows--; }
            if (!a.Dodging)
            {
                Move(w, ref a);
                if (!wasGround && !a.Aiming && a.Speed.Y >= 0f && input.MoveX != 0 && input.MoveY <= 0 && Blocked(w, BotWorld.WrapX(a.Pos.X + 2 * input.MoveX), a.Pos.Y))
                    for (int i = 0; i < 10; i++)
                        if (CanGrabLedge(w, a.Pos, (int)a.Pos.Y - i, input.MoveX)) { GrabLedge(w, ref a, (int)a.Pos.Y - i, input.MoveX); break; }
            }
        }
        a.Ducking = !a.Dodging && !a.Ledge && a.OnGround && input.MoveY == 1 && input.MoveX == 0;
        if (a.CooldownLeft > 0 && --a.CooldownLeft == 0) a.DodgeCooldown = false;
        return shot;
    }

    /// <summary>Player.CanWallJump: a solid 2 px to the <paramref name="dir"/> side, none 5 px under the body.</summary>
    static bool CanWallJump(BotWorld w, Vector2 p, int dir) =>
        !Blocked(w, p.X, p.Y + 5f) && Blocked(w, BotWorld.WrapX(p.X + 2 * dir), p.Y);

    static bool SolidPoint(BotWorld w, float x, float y) => w.SolidAt(BotWorld.WrapX(x), BotWorld.WrapY(y));

    /// <summary>Player.CanGrabLedge: the body free at <paramref name="targetY"/> + 2 and 5 px
    /// down, the wall's corner at (x + 6·dir, targetY) solid with free space just above it.</summary>
    static bool CanGrabLedge(BotWorld w, Vector2 p, int targetY, int dir) =>
        !Blocked(w, p.X, targetY + 2) && !Blocked(w, p.X, p.Y + 5f)
        && !SolidPoint(w, p.X + 6 * dir, targetY - 1) && SolidPoint(w, p.X + 6 * dir, targetY);

    static void GrabLedge(BotWorld w, ref SimArcher a, int targetY, int dir)
    {
        a.Facing = dir;
        a.Pos.Y = targetY + 2;
        for (int k = 0; k < 8 && !Blocked(w, BotWorld.WrapX(a.Pos.X + dir), a.Pos.Y); k++) a.Pos.X = BotWorld.WrapX(a.Pos.X + dir);
        a.Ledge = true; a.Pad = false; a.Aiming = false; a.Speed = Vector2.Zero; a.OnGround = false;
    }

    /// <summary>Player.LedgeGrabUpdate (the archer does not move this frame).</summary>
    static void LedgeFrame(BotWorld w, ref SimArcher a, in SimInput input)
    {
        if (a.Grace > 0) a.Grace--;
        if (input.DodgePressed && !a.DodgeCooldown)
        {
            // The facing stays (the game sets it from the move only in its normal state).
            var d = input; d.MoveX = 0;
            a.Ledge = false; EnterDodge(ref a, d, BotWorld.Floor.Plain);
            return;
        }
        if (input.Shoot && a.Arrows > 0) { a.Ledge = false; a.Aiming = true; return; }
        if (input.MoveY == 1 || Math.Sign(input.MoveX) != a.Facing)
        {
            a.Ledge = false; a.GraceLedgeDir = -a.Facing; a.Grace = LedgeReleaseGrace;
            return;
        }
        if (input.JumpPressed) { a.Ledge = false; Jump(ref a, input); return; }
        if (!CanGrabLedge(w, a.Pos, (int)a.Pos.Y - 2, a.Facing)) a.Ledge = false;
    }

    /// <summary>Player.WingsJump.</summary>
    static void Flap(ref SimArcher a)
    {
        a.Grace = 0; a.JumpBuffer = 0; a.AutoBounce = false; a.Speed.Y = FlapSpeed; a.CanVarJump = true; a.Flap = 1f; a.OnGround = false;
    }

    static void WallJump(ref SimArcher a, int dir)
    {
        a.Grace = 0; a.JumpBuffer = 0; a.AutoBounce = false;
        a.Speed.Y = JumpSpeed; a.Speed.X = dir * WallJumpHSpeed;
        a.CanVarJump = true; a.WallStick = 0f; a.Facing = dir;
        a.AutoMove = dir; a.AutoMoveLeft = WallJumpAutoMove;
        a.OnGround = false;
    }

    static void Jump(ref SimArcher a, in SimInput input, int ledgeDir)
    {
        a.Grace = 0; a.JumpBuffer = 0; a.AutoBounce = false;
        a.Speed.Y = a.Pad ? PadJumpSpeed : JumpSpeed;
        if (ledgeDir != 0) { a.Facing = ledgeDir; a.Speed.X = ledgeDir * MaxRun; a.AutoMove = ledgeDir; a.AutoMoveLeft = LedgeJumpAutoMove; }
        if (input.MoveX != 0 && !a.Aiming) a.Speed.X += JumpHBoost * input.MoveX;
        a.CanVarJump = true;
        a.OnGround = false;
    }

    static void Jump(ref SimArcher a, in SimInput input)
    {
        a.Grace = 0; a.JumpBuffer = 0; a.AutoBounce = false;
        a.Speed.Y = a.Pad ? PadJumpSpeed : JumpSpeed;
        if (input.MoveX != 0 && !a.Aiming) a.Speed.X += JumpHBoost * input.MoveX;
        a.CanVarJump = true;
        a.OnGround = false;
    }

    static void NormalFrame(ref SimArcher a, in SimInput input, BotWorld.Floor floor, BotWorld? walls = null)
    {
        // Approach and Math.Sign inline (each call is interpreted in the browser), same arithmetic.
        bool ground = a.OnGround, aiming = a.Aiming;
        int moveX = input.MoveX;
        if (ground) a.Grace = JumpGrace; else if (a.Grace > 0) a.Grace--;
        float vx = a.Speed.X;
        int signX = vx > 0f ? 1 : vx < 0f ? -1 : 0;
        // Ice (slow to start, no slowing down when it lets go) and mud.
        bool mud = (floor & BotWorld.Floor.Mud) != 0;
        float grip = a.Slip > 0f ? IceGrip + (1f - IceGrip) * (1f - a.Slip) : 1f, run = mud ? MudRun : a.Heavy ? MaxRun - a.Arrows / 2 * 0.25f : MaxRun;
        if (a.Boots) run *= BootsRun;
        if (ground) a.Flap = 0f;
        if (mud ? moveX != signX || aiming : (aiming && ground) || (!aiming && a.Slip <= 0f && moveX != signX))
        {
            float step = mud && moveX != signX ? MudFriction : (ground ? Friction : a.Wings && Math.Abs(vx) <= run ? WingFriction : AirFriction) * grip;
            if (vx < 0f) { vx += step; if (vx > 0f) vx = 0f; } else { vx -= step; if (vx < 0f) vx = 0f; }
            signX = vx > 0f ? 1 : vx < 0f ? -1 : 0;
        }
        if (!aiming && moveX != 0)
        {
            a.Facing = moveX;
            float target = run * moveX;
            float step = Math.Abs(vx) > run && signX == moveX ? 0.03f : (ground ? RunAccel : AirRunAccel) * (a.DodgeCooldown && !a.NoDodge ? 0.8f : 1f) * (a.Boots ? BootsRun : 1f) * grip;
            if (vx < target) { vx += step; if (vx > target) vx = target; } else { vx -= step; if (vx < target) vx = target; }
        }
        a.Speed.X = vx;
        if (!ground)
        {
            float vy = a.Speed.Y;
            if (a.AutoBounce && vy > 0f) a.AutoBounce = false;
            float g = vy <= 1f && (input.Jump || a.AutoBounce) && a.CanVarJump ? Gravity / 2f : Gravity;
            float target = input.MoveY == 1 && vy > 0f ? FastFall : a.Wings && input.Jump && vy >= GlideFrom ? GlideFall : MaxFall;
            if (a.Flap > 0f) { a.Flap = Math.Max(0f, a.Flap - (a.Flap > 0.5f ? 0.012f : 0.048f)); g *= 1f - a.Flap; }
            // Wall slide (Player.CanWallSlide): the fall capped by the wall stick, which grows.
            if (walls != null && !a.Wings && moveX != 0 && !aiming && input.MoveY != 1 && CanWallJump(walls, a.Pos, moveX))
            {
                target = WallStickStart + a.WallStick;
                a.WallStick = Math.Min(a.WallStick + WallStickAdd, WallStickMaxFall - WallStickStart);
            }
            if (vy < target) { vy += g; if (vy > target) vy = target; } else { vy -= g; if (vy < target) vy = target; }
            a.Speed.Y = vy;
        }
    }

    static void EnterDodge(ref SimArcher a, in SimInput input, BotWorld.Floor floor)
    {
        if (input.MoveX != 0) a.Facing = input.MoveX;
        bool mud = (floor & BotWorld.Floor.Mud) != 0;
        a.Sliding = a.OnGround && input.Aim.Y > 0f && (!mud || a.Ducking);
        a.Dodging = true; a.DodgeEnd = DodgeTime; a.DodgeStall = DodgeStallTime;
        if (a.OnGround) a.Grace = DodgeGrace;
        a.Speed = input.Aim == Vector2.Zero ? new Vector2(a.Facing * DodgeSpeed, 0f) : EightWay(input.Aim) * DodgeSpeed;
        if (a.Clumsy && a.Arrows > 0) a.Arrows--;
        if (a.FarDodge) a.Speed *= FarMult; else if (a.Sliding) a.Speed *= SlideMult;
        if (mud) a.Speed *= MudDodge;
        a.CanVarJump = false; a.DodgeCooldown = true; a.CooldownLeft = 0; a.Aiming = false;
    }

    static void DodgeFrame(BotWorld w, ref SimArcher a, in SimInput input, BotWorld.Floor floor)
    {
        // Hot coals end a dodge before it moves.
        if ((floor & BotWorld.Floor.Coals) != 0) { LeaveDodge(ref a); Coals(ref a, input); return; }
        if (a.Held > 0) a.Held--; else Move(w, ref a);
        a.Speed *= DodgeMult;
        if (!a.OnGround && a.Grace > 0) a.Grace--;
        if (a.Walls && input.JumpPressed)
        {
            // Player.DodgingUpdate: a wall within 2 px first (CanDodgeWallJump), then the hyperdash.
            int dir = Blocked(w, BotWorld.WrapX(a.Pos.X - 2f), a.Pos.Y) ? 1 : Blocked(w, BotWorld.WrapX(a.Pos.X + 2f), a.Pos.Y) ? -1 : 0;
            if (dir != 0)
            {
                if (a.DodgeEnd < DodgeWallJumpLimit) { WallJump(ref a, dir); LeaveDodge(ref a); return; }
                // Early in the dodge: it restarts up-diagonal away from the wall (Calc.AngleToVector).
                float angle = -(float)Math.PI / 2f - -(float)Math.PI / 4f * dir;
                a.Speed = new Vector2((float)Math.Cos(angle) * DodgeSpeed, (float)Math.Sin(angle) * DodgeSpeed);
                a.DodgeEnd = DodgeTime; a.WallStick = 0f; a.Facing = dir; a.CanVarJump = true; a.Grace = 0; a.JumpBuffer = 0;
                if (input.DodgePressed) { LeaveDodge(ref a); return; }
                a.DodgeEnd--;
                return;
            }
        }
        if (input.JumpPressed && a.Grace > 0)
        {
            // Hyperdash: a jump out of a ground dodge keeps (part of) the dodge's speed.
            if (a.Sliding) { if (Math.Abs(a.Speed.X) >= 1.75f) a.Speed.X = Math.Sign(a.Speed.X) * 2.8f; }
            else a.Speed.X = Math.Clamp(a.Speed.X, -1.8f, 1.8f);
            LeaveDodge(ref a);
            Jump(ref a, input);
            return;
        }
        if (input.DodgePressed) { LeaveDodge(ref a); return; }
        if (a.DodgeEnd > 0) { a.DodgeEnd--; return; }
        if (a.DodgeStall > 0 && input.DodgeCheck) { a.DodgeStall--; return; }
        LeaveDodge(ref a);
    }

    static void LeaveDodge(ref SimArcher a)
    {
        a.Dodging = false; a.DodgeEnd = 0; a.DodgeStall = 0; a.Held = 0; a.Sliding = false; a.CooldownLeft = DodgeCooldownTime;
    }

    /// <summary>Moves by Speed, axis by axis, stopping against solid tiles; jump-throughs stop a
    /// fall from above only.</summary>
    static void Move(BotWorld w, ref SimArcher a)
    {
        // Floats, not Vector2 (each operator is a call in the browser's interpreter).
        float px = a.Pos.X, py = a.Pos.Y;
        float dx = a.Speed.X;
        if (dx != 0f)
        {
            float tx = BotWorld.WrapX(px + dx);
            if (!w.SolidBox(tx - 4f, py - 6f, tx + 4f, py + 8f)) px = tx;
            else
            {
                int s = Math.Sign(dx);
                for (int k = 1; k <= (int)Math.Abs(dx); k++)
                {
                    float qx = BotWorld.WrapX(px + s);
                    if (w.SolidBox(qx - 4f, py - 6f, qx + 4f, py + 8f)) break;
                    px = qx;
                }
                // A dodge turns its whole speed onto the other axis (the game's dodge collision).
                if (a.Dodging && Math.Abs(a.Speed.Y) > 0.02f) a.Speed.Y = a.Speed.Length() * Math.Sign(a.Speed.Y);
                a.Speed.X = 0f;
            }
        }
        float dy = a.Speed.Y;
        if (dy > 0f && w.ThruCrossed(px - 4f, px + 4f, py + 8f, py + 8f + dy, out float top) && !Blocked(w, px, top - 8f))
        {
            py = top - 8f;
            if (!a.Dodging) Land(w, ref a);
            else if (Math.Abs(a.Speed.X) >= 0.02f) a.Speed.X = a.Speed.Length() * Math.Sign(a.Speed.X);
            a.Speed.Y = 0f;
        }
        else if (dy != 0f)
        {
            float ty = BotWorld.WrapY(py + dy);
            if (!w.SolidBox(px - 4f, ty - 6f, px + 4f, ty + 8f)) py = ty;
            else
            {
                int s = Math.Sign(dy);
                for (int k = 1; k <= (int)Math.Abs(dy) + 1; k++)
                {
                    float qy = BotWorld.WrapY(py + s);
                    if (w.SolidBox(px - 4f, qy - 6f, px + 4f, qy + 8f)) break;
                    py = qy;
                }
                if (!a.Dodging) Land(w, ref a);
                else if (Math.Abs(a.Speed.X) >= 0.02f) a.Speed.X = a.Speed.Length() * Math.Sign(a.Speed.X);
                // Its head on a ceiling after a flap: it bounces off.
                a.Speed.Y = !a.Dodging && dy < 0f && a.Flap > 0f ? HeadBounce : 0f;
            }
        }
        a.Pos.X = px; a.Pos.Y = py;
        a.OnGround = a.Speed.Y >= 0f && (w.SolidBox(px - 4f, py + 8f, px + 4f, py + 9f) || w.OnThru(px - 4f, px + 4f, py + 8f));
    }

    /// <summary>Player.OnCollideV: landing takes up to 60 % of the sideways speed, by the speed of the fall.</summary>
    static void Land(BotWorld w, ref SimArcher a)
    {
        if (a.Speed.Y > 0f && !w.AsLearnt) a.Speed.X *= 1f - LandLoss * a.Speed.Y / MaxFall;
    }

    public static Vector2 EightWay(Vector2 v)
    {
        float angle = (float)Math.Atan2(v.Y, v.X);
        float snapped = (float)(Math.Round(angle / (Math.PI / 4)) * (Math.PI / 4));
        return new Vector2((float)Math.Cos(snapped), (float)Math.Sin(snapped));
    }

    /// <summary>A shot arrow in flight on the tile grid (same motion as ArrowPath: 4 px/frame
    /// straight for 25 frames, then gravity 0.2 to 5.5 and drag 0.03). Returns false once it hits
    /// a solid tile (it sticks there), or a jump-through on its way down (not with BotWorld.AsLearnt).</summary>
    public static bool ArrowStep(BotWorld w, ref Vector2 pos, ref Vector2 speed, ref float counter)
    {
        if (counter > 0f) counter -= 1f;
        if (counter <= 0f)
        {
            float vx = speed.X;
            if (vx < 0f) { vx += 0.03f; if (vx > 0f) vx = 0f; } else { vx -= 0.03f; if (vx < 0f) vx = 0f; }
            speed.X = vx;
            float vy = speed.Y + 0.2f;
            speed.Y = vy < 5.5f ? vy : 5.5f;
        }
        float nx = pos.X + speed.X, ny = pos.Y + speed.Y;
        if (nx >= BotWorld.Width) nx -= BotWorld.Width; else if (nx < 0f) nx += BotWorld.Width;
        if (ny >= BotWorld.Height) ny -= BotWorld.Height; else if (ny < 0f) ny += BotWorld.Height;
        if (w.SolidAt(nx, ny) || speed.Y > 0f && !w.AsLearnt && w.ThruUnder(nx, pos.Y, speed.Y)) return false;
        pos.X = nx; pos.Y = ny;
        return true;
    }

    /// <summary>The archer's hitbox (8 × 14 from -4, -6, or ducking 8 × 6 from -4, 2) meets an
    /// arrow's (2 × 2 centred).</summary>
    public static bool ArrowHits(Vector2 archer, Vector2 arrow, bool ducking = false)
    {
        float dx = BotWorld.Delta(arrow.X - archer.X, BotWorld.Width);
        float dy = BotWorld.Delta(arrow.Y - (archer.Y + (ducking ? 5f : 1f)), BotWorld.Height);
        return Math.Abs(dx) <= 5f && Math.Abs(dy) <= (ducking ? 4f : 8f);
    }

    /// <summary>The dodge's catch hitbox (12 × 16 from -6, -8) meets an arrow.</summary>
    public static bool ArrowCaught(Vector2 archer, Vector2 arrow)
    {
        float dx = BotWorld.Delta(arrow.X - archer.X, BotWorld.Width), dy = BotWorld.Delta(arrow.Y - archer.Y, BotWorld.Height);
        return Math.Abs(dx) <= 7f && Math.Abs(dy) <= 9f;
    }

    /// <summary>Stomp: the two bodies overlap and <paramref name="top"/>'s head was at least 10 px
    /// above <paramref name="under"/>'s while falling (or the other rising): the one under dies.</summary>
    public static bool Stomps(Vector2 top, float topVy, Vector2 under, float underVy) =>
        Stomps(top.X, top.Y, topVy, under.X, under.Y, underVy);

    /// <summary><see cref="Stomps(Vector2, float, Vector2, float)"/> on floats (BotSearch's pair loop).</summary>
    public static bool Stomps(float topX, float topY, float topVy, float underX, float underY, float underVy)
    {
        float dx = BotWorld.Delta(topX - underX, BotWorld.Width), dy = BotWorld.Delta(underY - topY, BotWorld.Height);
        if (Math.Abs(dx) >= 8f || Math.Abs(dy) >= 14f) return false;
        return dy - (underVy - topVy) >= 10f && (topVy >= 0f || underVy < 0f);
    }
}
