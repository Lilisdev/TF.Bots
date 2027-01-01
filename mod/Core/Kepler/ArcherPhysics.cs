// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/ArcherPhysics.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// L'etat d'un archer, reduit a ce qui decide de l'image suivante.
  /// </summary>
  internal struct ArcherState
  {
    /// <summary>Position : des pixels ENTIERS chez le jeu, la fraction attend dans Rem.</summary>
    public float X;
    public float Y;

    /// <summary>La fraction de pixel en attente (<c>Actor.counter</c>).</summary>
    public float RemX;
    public float RemY;

    public float SpeedX;
    public float SpeedY;

    /// <summary>-1 ou 1 : l'esquive sans direction, la glissade accroupie et l'accroche partent par la.</summary>
    public int Facing;

    public bool OnGround;
    public bool Ducking;
    public bool Dodging;

    /// <summary>L'etat LedgeGrab : suspendu, immobile, tant que le stick pousse vers le mur.</summary>
    public bool Hanging;

    public float DodgeEnd;
    public float Stall;
    public float CatchFreeze;

    /// <summary>Images avant de pouvoir re-esquiver. Enorme pendant l'esquive.</summary>
    public float DodgeCooldown;

    public bool Sliding;

    /// <summary>Images avant qu'un archer accroupi au bord ne glisse vers le vide.</summary>
    public float DuckSlip;

    public bool CanVarJump;

    /// <summary>Sur des braises, au sol : elles font rebondir (calcule a chaque image).</summary>
    public bool OnCoals;

    /// <summary>
    /// La glissade sur glace, 1 - <c>slipperyControl</c> : 0 sol normal, 1 sur la glace.
    /// Inversee pour que l'etat par defaut soit le sol normal.
    /// </summary>
    public float Slip;

    public bool Wings;
    public bool Boots;

    /// <summary>La derniere plateforme touchee est un tremplin (<c>lastPlatform</c>).</summary>
    public bool OnPad;

    /// <summary>1 - <c>flapGravity</c> : 1 juste apres un battement (gravite coupee), 0 normal.</summary>
    public float Flap;

    /// <summary><c>flapBounceCounter</c> : pas de battement tant qu'on rebondit d'un plafond.</summary>
    public float FlapBounce;

    /// <summary>Rebond de braises en cours : la montee se fait comme saut tenu (<c>autoBounce</c>).</summary>
    public bool AutoBounce;
    public bool JumpHeld;
    public float JumpBuffer;
    public float JumpGrace;
    public int GraceLedgeDir;
    public float WallStick;
    public int Cling;
    public int AutoMove;
    public float AutoMoveLeft;

    /// <summary>Images ecoulees depuis la photo du niveau : ce qui place les plateformes mobiles.</summary>
    public float Time;

    /// <summary>
    /// Parti d'une zone mortelle : on ne meurt pas d'y etre, seulement d'y RENTRER une fois
    /// sorti. Sans cela, une figure qui fuit un bloc sur le point de tomber etait jugee
    /// morte des sa premiere image, et l'on restait dessous faute de figure "vivante".
    /// </summary>
    public bool Escaping;

    /// <summary>Vrai des qu'on a heurte quelque chose de mortel pendant la simulation.</summary>
    public bool Dead;
  }

  /// <summary>Ce qu'on appuie a une image donnee.</summary>
  internal struct ArcherInput
  {
    public int MoveX;
    public int MoveY;

    /// <summary>Le bouton de saut TENU. L'appui s'en deduit, image contre image.</summary>
    public bool Jump;

    /// <summary>Un APPUI sur l'esquive. Pendant une esquive, il l'annule : c'est l'hyper.</summary>
    public bool Dodge;

    /// <summary>Le bouton d'esquive TENU : il prolonge l'esquive de cinq images a sa fin.</summary>
    public bool DodgeHold;
  }

  /// <summary>
  /// La physique de l'archer, recopiee de <c>Player</c>, <c>Actor</c> et <c>Solid</c>
  /// decompiles - et corrigee sur les chiffres du banc, pas sur des suppositions.
  ///
  /// **Etape 1** : pas de temps variable, boite 8 sur 14 decentree, positions entieres,
  /// ordre de NormalUpdate, atterrissage qui freine, demi-tour, glissade accroupie.
  ///
  /// **Etape 2** : l'accrochage aux rebords ; les plateformes traversables et mobiles ;
  /// puis, apres la quatrieme partie d'entrainement, ce qui en tue ou en ralentit -
  /// les solides mobiles qui POUSSENT et ecrasent contre un mur, et la BOUE.
  ///
  /// **Etape 3** : ce que fait l'esquive contre un mur ou un sol (coins contournes de
  /// deux pixels, glissade sous un passage bas), et l'archer accroupi (ramper sous un
  /// plafond, glisser au bord, rester baisse faute de place).
  ///
  /// **Ensuite** : la glace (aucun freinage, acceleration a 35 %), les braises qui font
  /// rebondir (elles ne tuent pas), et le saut plus haut qui part d'un tremplin.
  ///
  /// Et les ailes (battement a -1,4, plane a 0,8, pas de saut mural) et les bottes (x1,4).
  /// </summary>
  internal static class ArcherPhysics
  {
    public const float MaxRun = 1.5f;
    public const float RunAccelGround = 0.15f;
    public const float RunAccelAir = 0.1f;
    public const float OverMaxDecel = 0.03f;
    public const float FrictionGround = 0.2f;
    public const float FrictionAir = 0.14f;

    /// <summary>
    /// La boue : course a 40 % au sol (<c>MaxRunSpeed</c>), freinage de 0,1 par image -
    /// SANS le pas de temps, le jeu l'a oublie la - des que le stick ne suit pas la
    /// vitesse, esquive a 40 % et jamais en glissade.
    /// </summary>
    public const float MudRun = 0.4f;
    public const float MudBrake = 0.1f;
    public const float MudDodge = 0.4f;

    public const float Gravity = 0.3f;
    public const float GravityHeld = 0.15f;
    public const float MaxFall = 2.8f;
    public const float FastFall = 3.5f;

    public const float WallStickStart = 0.5f;
    public const float WallStickEnd = 1.6f;
    public const float WallStickRate = 0.01f;

    public const float JumpSpeed = -3.2f;
    public const float PadJumpSpeed = -4.3f;
    public const float CoalsBounce = -2.24f;
    public const float CoalsBounceHeld = -2.88f;
    public const float CoalsPush = 0.3f;
    public const float CoalsMaxX = 3f;

    /// <summary>Sur la glace : aucun freinage au sol, et l'acceleration a 35 %.</summary>
    public const float SlipControl = 0.35f;
    public const float SlipRecover = 0.1f;

    /// <summary>Ailes : battement, plane, retour de la gravite, rebond au plafond.</summary>
    public const float FlapSpeed = -1.4f;
    public const float GlideFall = 0.8f;
    public const float FlapRecoverSlow = 0.012f;
    public const float FlapRecoverFast = 0.048f;
    public const float FlapCeilingBounce = 1.5f;
    public const int FlapBounceFrames = 4;

    /// <summary>Bottes de vitesse : course et acceleration x1,4.</summary>
    public const float BootsBoost = 1.4f;
    public const float JumpBoostX = 0.5f;
    public const float WallJumpX = 2f;
    public const float LedgeJumpX = 1.5f;

    public const float LandingBrake = 0.6f;
    public const float DuckFriction = 0.4f;
    public const float CrawlSpeed = 0.8f;
    public const int DuckSlipFrames = 4;

    public const int JumpBufferFrames = 6;
    public const int JumpGraceFrames = 6;
    public const int LongGraceFrames = 12;

    public const float DodgeSpeed = 5.5f;
    public const int DodgeFrames = 20;
    public const int DodgeCooldownFrames = 25;
    public const float DodgeDecay = 0.85f;
    public const int StallFrames = 5;
    public const int CatchFreezeFrames = 10;
    public const float SlideBoost = 1.4f;
    public const float DodgeJumpMaxX = 1.8f;
    public const float SlideJumpX = 2.8f;
    public const float SlideJumpMin = 1.75f;
    public const int DodgeWallJumpMin = 12;

    public const int AutoMoveWallJump = 12;
    public const int AutoMoveSlideJump = 16;
    public const int AutoMoveLedgeJump = 6;

    public const float DodgeLockout = 1000f;
    public const float JumpThruPop = -2f;

    // --- La boite de l'archer : WrapHitbox(8, 14, -4, -6), accroupi (8, 6, -4, 2) ---
    public const float BoxLeft = -4f;
    public const float BoxRight = 4f;
    public const float BoxTop = -6f;
    public const float BoxBottom = 8f;
    public const float DuckTop = 2f;

    private enum Hit
    {
      Normal,
      Dodge,
      None,
    }

    /// <summary>
    /// Avance l'etat d'UNE image de duree <paramref name="dt"/> (<c>Engine.TimeMult</c>).
    ///
    /// Les plateformes mobiles se mettent a jour AVANT les archers : aux images suivant
    /// la photo, elles avancent d'abord - emportant qui s'y tient, poussant ce qu'elles
    /// touchent, ecrasant ce qui ne peut pas reculer - puis l'archer joue son image.
    /// </summary>
    public static ArcherState Step(ArcherState s, ArcherInput input, IWorld world, float dt = 1f)
    {
      if (s.Dead)
      {
        return s;
      }

      if (s.Time > 0f)
      {
        Box(s, s.X, s.Y, out float bl, out float bt, out float br, out float bb);

        // --- La plateforme sous les pieds a bouge depuis l'image precedente ---
        if (world.Carry(bl, bt, br, bb, s.Time - dt, dt, out int cx, out int cy))
        {
          s.X = world.WrapX(s.X + cx);
          s.Y = world.WrapY(s.Y + cy);
        }

        // --- Un solide mobile est entre dans la boite : il pousse, ou il ecrase ---
        Box(s, s.X, s.Y, out bl, out bt, out br, out bb);

        if (world.Pushed(bl, bt, br, bb, s.Time, out int px, out int py))
        {
          s.X = world.WrapX(s.X + px);
          s.Y = world.WrapY(s.Y + py);

          if (Blocked(world, s, s.X, s.Y))
          {
            // Pousse contre un mur : Actor.OnSquish, et l'archer meurt.
            s.Dead = true;
            return s;
          }
        }
      }

      // --- Player.Update, avant l'etat ---
      s.OnGround = OnGroundAt(world, s, s.X, s.Y);

      Box(s, s.X, s.Y, out float ml, out float mt, out float mr, out float mb);
      bool inMud = world.BoxMud(ml, mt, mr, mb, s.Time);
      s.OnCoals = s.OnGround && world.HotCoalsBelow(ml, mt, mr, mb);

      // **La derniere plateforme touchee** (lastPlatform) : elle ne change qu'au sol. Un
      // saut pris juste apres avoir quitte un tremplin part quand meme a -4,3.
      if (s.OnGround)
      {
        s.OnPad = world.JumpPadBelow(ml, mt, mr, mb);
      }

      // La glace : au sol, glissant ou non ; en l'air, la prise revient d'un dixieme par
      // image - SANS le pas de temps, comme dans le jeu.
      if (s.OnGround)
      {
        s.Slip = world.SlipperyBelow(ml, mt, mr, mb) ? 1f : 0f;
      }
      else
      {
        // Dix pas de 0,1 : le jeu retombe pile sur 1 (Math.Min), on retombe pile sur 0.
        s.Slip = s.Slip - SlipRecover < 0.001f ? 0f : s.Slip - SlipRecover;
      }

      bool pressed = input.Jump && !s.JumpHeld;
      s.JumpHeld = input.Jump;

      s.JumpBuffer -= dt;

      if (pressed)
      {
        s.JumpBuffer = JumpBufferFrames;
      }

      int moveX = s.AutoMove != 0 ? s.AutoMove : input.MoveX;
      int moveY = input.MoveY;

      if (s.OnGround && s.SpeedY > -0.02f)
      {
        s.JumpGrace = Math.Max(s.JumpGrace, JumpGraceFrames);
        s.WallStick = WallStickStart;
        s.GraceLedgeDir = 0;
        s.Flap = 0f;
      }
      else
      {
        s.JumpGrace -= dt;
      }

      // Le rebond d'un battement contre un plafond (flapBounceCounter) : fini des qu'on remonte.
      if (s.FlapBounce > 0f)
      {
        s.FlapBounce = s.SpeedY <= 0f ? 0f : s.FlapBounce - dt;
      }

      if (!s.Dodging && s.DodgeCooldown > 0f)
      {
        s.DodgeCooldown -= dt;
      }

      if (s.AutoMove != 0)
      {
        s.AutoMoveLeft -= dt;

        if (s.AutoMoveLeft <= 0f)
        {
          s.AutoMove = 0;
          s.AutoMoveLeft = 0f;
        }
      }

      if (s.Dodging)
      {
        DodgeFrame(ref s, input, moveX, moveY, world, dt);
      }
      else if (s.Hanging)
      {
        LedgeFrame(ref s, input, pressed, moveX, moveY, world, inMud);
      }
      else if (s.Ducking)
      {
        DuckFrame(ref s, input, pressed, moveX, moveY, world, dt, inMud);
      }
      else
      {
        NormalFrame(ref s, input, moveX, moveY, world, dt, inMud);
      }

      // **OnGround n'est PAS recalcule apres le deplacement.** Le jeu le calcule en tete de
      // Player.Update, AVANT de bouger : ce qu'on lit a l'image suivante dit si l'on etait
      // au sol a la position PRECEDENTE. La simulation le recalculait apres, et jugeait
      // "pose" une image trop tot a l'atterrissage, et "en l'air" au bord d'un vide ou le
      // jeu disait encore "au sol" - une course posee a 186 pour le jeu, tombee a 212
      // pour la simulation.

      if (world.IsDeadly(s.X, s.Y, s.Time))
      {
        // Parti de la marge de securite, on a le droit d'en sortir - pas d'entrer dans la
        // nappe elle-meme. Kepler, au bord du miasma, choisissait des figures qui s'y
        // enfoncaient : tant qu'il n'avait pas quitte la marge, rien ne le tuait.
        if (!s.Escaping || world.InsideFlood(s.X, s.Y, s.Time))
        {
          s.Dead = true;
        }
      }
      else
      {
        s.Escaping = false;
      }

      s.Time += dt;
      return s;
    }

    private static void NormalFrame(ref ArcherState s, ArcherInput input, int moveX, int moveY,
        IWorld world, float dt, bool inMud)
    {
      if (!s.OnCoals && s.OnGround && moveX == 0 && moveY == 1)
      {
        s.Ducking = true;
        s.DuckSlip = DuckSlipFrames;
        return;
      }

      // MaxRunSpeed : bottes x1,4, boue au sol x0,4.
      float maxRun = MaxRun * (s.Boots ? BootsBoost : 1f) * (s.OnGround && inMud ? MudRun : 1f);

      // --- Horizontal : freiner des que le stick ne suit pas la vitesse, PUIS accelerer ---
      if (inMud && s.OnGround && moveX != Math.Sign(s.SpeedX))
      {
        s.SpeedX = Approach(s.SpeedX, 0f, MudBrake);
      }
      else if (s.Slip == 0f && moveX != Math.Sign(s.SpeedX))
      {
        // Sur la glace - et dans les dix images qui suivent -, AUCUN freinage.
        // Avec des ailes, le freinage ne depend plus du sol mais de l'exces de vitesse.
        float friction = s.Wings
            ? (Math.Abs(s.SpeedX) > maxRun ? FrictionAir : FrictionGround)
            : (s.OnGround ? FrictionGround : FrictionAir);

        s.SpeedX = Approach(s.SpeedX, 0f, friction * dt);
      }

      if (moveX != 0)
      {
        if (Math.Abs(s.SpeedX) > maxRun && Math.Sign(s.SpeedX) == moveX)
        {
          s.SpeedX = Approach(s.SpeedX, maxRun * moveX, OverMaxDecel * dt);
        }
        else
        {
          float accel = s.OnGround ? RunAccelGround : RunAccelAir;
          accel *= SlipControl + (1f - SlipControl) * (1f - s.Slip);

          if (s.DodgeCooldown > 0f)
          {
            accel *= 0.8f;
          }

          if (s.Boots)
          {
            accel *= BootsBoost;
          }

          s.SpeedX = Approach(s.SpeedX, maxRun * moveX, accel * dt);
        }
      }

      // --- Vertical ---
      s.Cling = 0;

      if (!s.OnGround)
      {
        // Apres un battement d'ailes, la gravite revient lentement puis vite (flapGravity).
        float flapGravity = 1f - s.Flap;
        flapGravity = Approach(flapGravity, 1f, (flapGravity < 0.5f ? FlapRecoverSlow : FlapRecoverFast) * dt);
        s.Flap = 1f - flapGravity;

        if (s.AutoBounce && s.SpeedY > 0f)
        {
          s.AutoBounce = false;
        }

        float g = (s.SpeedY <= 1f && (input.Jump || s.AutoBounce) && s.CanVarJump) ? GravityHeld : Gravity;
        g *= flapGravity;
        float target = MaxFall;

        if (moveX != 0 && input.MoveY != 1 && CanWallJump(world, s, moveX))
        {
          target = s.WallStick;
          s.WallStick = Approach(s.WallStick, WallStickEnd, WallStickRate * dt);
          s.Cling = moveX;
        }
        else if (input.MoveY == 1 && s.SpeedY > 0f)
        {
          target = FastFall;
        }
        else if (input.Jump && s.Wings && s.SpeedY >= -1f)
        {
          // Le plane : saut tenu avec des ailes.
          target = GlideFall;
        }

        s.SpeedY = Approach(s.SpeedY, target, g * dt);
      }

      // --- Esquive : elle part, et l'image s'arrete la ---
      if (s.DodgeCooldown <= 0f && input.Dodge)
      {
        if (moveX != 0)
        {
          s.Facing = moveX;
        }

        EnterDodge(ref s, input, false, inMud);
        return;
      }

      // --- Saut : la grace d'abord, les murs ensuite ; sur les braises, le rebond a la place ---
      if (s.OnCoals)
      {
        HotCoalsBounce(ref s, input);
      }
      else if (s.JumpBuffer > 0f)
      {
        if (s.JumpGrace > 0f)
        {
          int ledge = input.MoveX == s.GraceLedgeDir ? s.GraceLedgeDir : 0;
          Jump(ref s, world, moveX, ledge);
        }
        else if (CanWallJump(world, s, -1))
        {
          WallJump(ref s, 1);
        }
        else if (CanWallJump(world, s, 1))
        {
          WallJump(ref s, -1);
        }
        else if (s.Wings && s.FlapBounce <= 0f)
        {
          WingsJump(ref s);
        }
      }

      float pop = 0f;

      if (s.SpeedY < -1f && s.SpeedY > JumpSpeed && input.Jump && InJumpThru(world, s, s.X, s.Y))
      {
        pop = JumpThruPop;
      }

      if (moveX != 0)
      {
        s.Facing = moveX;
      }

      bool startedOnGround = s.OnGround;

      MoveH(ref s, s.SpeedX * dt, world, Hit.Normal);
      MoveV(ref s, (s.SpeedY + pop) * dt, world, Hit.Normal);

      // --- L'accrochage : en tombant contre un rebord, stick vers lui ---
      if (!startedOnGround && s.SpeedY >= 0f && moveX != 0 && input.MoveY <= 0
          && Blocked(world, s, s.X + moveX * 2f, s.Y))
      {
        for (int i = 0; i < 10; i++)
        {
          int target = (int)s.Y - i;

          if (CanGrabLedge(world, s, target, moveX))
          {
            GrabLedge(ref s, target, moveX, world);
            return;
          }
        }
      }
    }

    private static void LedgeFrame(ref ArcherState s, ArcherInput input, bool pressed, int moveX,
        int moveY, IWorld world, bool inMud)
    {
      if (s.DodgeCooldown <= 0f && input.Dodge)
      {
        s.Hanging = false;
        EnterDodge(ref s, input, false, inMud);
        return;
      }

      if (moveY >= 1 || Math.Sign(moveX) != s.Facing)
      {
        s.GraceLedgeDir = -s.Facing;
        s.JumpGrace = LongGraceFrames;
        s.Hanging = false;
        return;
      }

      if (pressed)
      {
        if (moveX == -s.Facing)
        {
          Jump(ref s, world, moveX, -s.Facing);
        }
        else if (!(moveX == 0 && moveY == 1))
        {
          Jump(ref s, world, moveX, 0);
        }

        s.Hanging = false;
        return;
      }

      if (!CanGrabLedge(world, s, (int)s.Y - 2, s.Facing))
      {
        s.Hanging = false;
      }
    }

    /// <summary>
    /// Accroupi. **Sous un plafond bas, on reste accroupi** (<c>CanUnduck</c>) : ni esquive,
    /// ni saut, ni releve tant que la boite debout ne tient pas.
    /// </summary>
    private static void DuckFrame(ref ArcherState s, ArcherInput input, bool pressed, int moveX,
        int moveY, IWorld world, float dt, bool inMud)
    {
      bool canUnduck = CanUnduck(world, s);

      if (canUnduck && s.DodgeCooldown <= 0f && input.Dodge)
      {
        s.Ducking = false;
        EnterDodge(ref s, input, true, inMud);
        return;
      }

      if (pressed && InJumpThru(world, s, s.X, s.Y + 1f) && !Blocked(world, s, s.X, s.Y + 3f))
      {
        s.JumpBuffer = 0f;
        s.JumpGrace = 0f;
        s.Y += 3f;
        s.Ducking = false;
        return;
      }

      if (canUnduck)
      {
        if (s.OnCoals)
        {
          s.Ducking = false;
          HotCoalsBounce(ref s, input);
          return;
        }

        if (pressed && s.JumpGrace > 0f)
        {
          s.Ducking = false;
          Jump(ref s, world, moveX, 0);
          return;
        }

        if (!s.OnGround || moveY != 1)
        {
          s.Ducking = false;
          return;
        }
      }

      // Sous un plafond bas on RAMPE, a 0,8 ; sinon on freine.
      s.SpeedX = Approach(s.SpeedX, canUnduck ? 0f : CrawlSpeed * input.MoveX, DuckFriction * dt);

      if (!s.OnGround)
      {
        s.SpeedY = Approach(s.SpeedY, MaxFall, Gravity * dt);
      }

      MoveH(ref s, s.SpeedX * dt, world, Hit.Normal);
      MoveV(ref s, s.SpeedY * dt, world, Hit.Normal);

      if (Math.Sign(moveX) == -s.Facing)
      {
        s.Facing = -s.Facing;
      }

      // Accroupi au bord, le corps glisse d'un pixel par image vers le vide (duckSlipCounter).
      if (s.DuckSlip > 0f)
      {
        s.DuckSlip -= dt;
      }
      else if (s.OnGround)
      {
        int slip = !GroundBelow(world, s, -3) ? -1 : (!GroundBelow(world, s, 3) ? 1 : 0);

        if (slip != 0)
        {
          MoveH(ref s, slip * dt, world, Hit.None);

          if (!GroundBelow(world, s, 0))
          {
            MoveV(ref s, 1f, world, Hit.None);
          }
        }
      }
    }

    /// <summary><c>Actor.CheckBelow</c> : du sol sous la boite decalee de <paramref name="dx"/>.</summary>
    private static bool GroundBelow(IWorld world, ArcherState s, int dx)
    {
      Box(s, s.X, s.Y, out float l, out float t, out float r, out float b);

      return world.BoxSolid(l + dx, t + 1f, r + dx, b + 1f, s.Time)
          || world.JumpThruOutside(l, t, r, b, dx, 1f, s.Time);
    }

    /// <summary><c>CanUnduck</c> : la boite DEBOUT tient-elle ici ?</summary>
    private static bool CanUnduck(IWorld world, ArcherState s)
    {
      ArcherState standing = s;
      standing.Ducking = false;
      standing.Sliding = false;
      return !Blocked(world, standing, s.X, s.Y);
    }

    private static void EnterDodge(ref ArcherState s, ArcherInput input, bool fromDucking, bool inMud)
    {
      if (fromDucking || (s.OnGround && input.MoveY > 0 && !inMud))
      {
        s.Sliding = true;
      }

      s.DodgeEnd = DodgeFrames;
      s.Stall = StallFrames;

      if (s.OnGround)
      {
        s.JumpGrace = LongGraceFrames;
      }

      if (fromDucking || (input.MoveX == 0 && input.MoveY == 0))
      {
        s.SpeedX = s.Facing * DodgeSpeed;
        s.SpeedY = 0f;
      }
      else
      {
        float len = (float)Math.Sqrt(input.MoveX * input.MoveX + input.MoveY * input.MoveY);
        s.SpeedX = input.MoveX / len * DodgeSpeed;
        s.SpeedY = input.MoveY / len * DodgeSpeed;
      }

      if (s.Sliding)
      {
        s.SpeedX *= SlideBoost;
        s.SpeedY *= SlideBoost;
      }

      if (inMud)
      {
        s.SpeedX *= MudDodge;
        s.SpeedY *= MudDodge;
      }

      s.CanVarJump = false;
      s.Dodging = true;
      s.Ducking = false;
      s.Hanging = false;
      s.CatchFreeze = 0f;
      s.DodgeCooldown = DodgeLockout;
    }

    private static void DodgeFrame(ref ArcherState s, ArcherInput input, int moveX, int moveY,
        IWorld world, float dt)
    {
      if (s.SpeedY < -0.5f && InJumpThru(world, s, s.X, s.Y))
      {
        MoveV(ref s, -2f * dt, world, Hit.None);
      }
      else if (s.SpeedY == 0f && InJumpThru(world, s, s.X, s.Y) && !InJumpThru(world, s, s.X, s.Y - 5f))
      {
        MoveV(ref s, -1f * dt, world, Hit.None);
      }

      // Sur les braises, l'esquive s'arrete net et l'on rebondit (DodgingUpdate).
      if (s.OnCoals && (!s.Sliding || CanUnduck(world, s)))
      {
        HotCoalsBounce(ref s, input);
        s.Sliding = false;
        ExitDodge(ref s, moveX, moveY, world);
        return;
      }

      if (s.CatchFreeze > 0f)
      {
        s.CatchFreeze -= dt;
      }
      else
      {
        // Le jeu regarde AVANT de bouger : contre un mur, la collision peut encore tourner
        // en glissade sous un passage bas, ou decaler de deux pixels pour passer un coin.
        if (s.SpeedX != 0f)
        {
          if (Math.Abs(s.SpeedX) > 0.02f && Blocked(world, s, s.X + Math.Sign(s.SpeedX), s.Y))
          {
            DodgeHitWall(ref s, world, dt, true);
          }

          MoveH(ref s, s.SpeedX * dt, world, Hit.Dodge);
        }

        if (s.SpeedY > 0f)
        {
          if (s.SpeedY > 0.02f && (Blocked(world, s, s.X, s.Y + 1f) || JumpThruUnder(world, s, s.X, s.Y)))
          {
            DodgeHitFloor(ref s, world, dt, true);
          }

          MoveV(ref s, s.SpeedY * dt, world, Hit.Dodge);
        }
        else if (s.SpeedY < 0f)
        {
          if (s.SpeedY < -0.02f && Blocked(world, s, s.X, s.Y - 1f))
          {
            DodgeHitFloor(ref s, world, dt, true);
          }

          MoveV(ref s, s.SpeedY * dt, world, Hit.Dodge);
        }
      }

      float decay = (float)Math.Pow(DodgeDecay, dt);
      s.SpeedX *= decay;
      s.SpeedY *= decay;

      if (s.JumpBuffer > 0f && (!s.Sliding || CanUnduck(world, s)))
      {
        if (CanDodgeWallJump(world, s, -1))
        {
          if (!DodgeWallJump(ref s, 1))
          {
            ExitDodge(ref s, moveX, moveY, world);
            return;
          }
        }
        else if (CanDodgeWallJump(world, s, 1))
        {
          if (!DodgeWallJump(ref s, -1))
          {
            ExitDodge(ref s, moveX, moveY, world);
            return;
          }
        }
        else if (s.JumpGrace > 0f)
        {
          if (s.Sliding)
          {
            s.Sliding = false;
            s.AutoMove = Math.Sign(s.SpeedX);
            s.AutoMoveLeft = AutoMoveSlideJump;

            if (Math.Abs(s.SpeedX) >= SlideJumpMin)
            {
              s.SpeedX = Math.Sign(s.SpeedX) * SlideJumpX;
            }
          }
          else
          {
            s.SpeedX = Math.Max(-DodgeJumpMaxX, Math.Min(DodgeJumpMaxX, s.SpeedX));
          }

          Jump(ref s, world, moveX, 0);
          ExitDodge(ref s, moveX, moveY, world);
          return;
        }
      }

      if (s.Sliding && s.JumpGrace <= 0f && CanUnduck(world, s))
      {
        s.Sliding = false;
      }

      if (input.Dodge)
      {
        ExitDodge(ref s, moveX, moveY, world);
        return;
      }

      if (s.DodgeEnd > 0f)
      {
        s.DodgeEnd -= dt;
        return;
      }

      if (s.Stall > 0f && input.DodgeHold)
      {
        s.Stall -= dt;
        return;
      }

      ExitDodge(ref s, moveX, moveY, world);
    }

    /// <summary>
    /// <c>GetDodgeExitState</c> puis <c>LeaveDodge</c> : une glissade finit accroupie si le
    /// stick le demande, ou si la place manque pour se relever.
    /// </summary>
    private static void ExitDodge(ref ArcherState s, int moveX, int moveY, IWorld world)
    {
      bool duck = s.Sliding && ((s.OnGround && moveX == 0 && moveY == 1) || !CanUnduck(world, s));

      s.Dodging = false;
      s.Sliding = false;
      s.DodgeEnd = 0f;
      s.Stall = 0f;
      s.CatchFreeze = 0f;
      s.DodgeCooldown = DodgeCooldownFrames;
      s.Ducking = duck;

      if (duck)
      {
        s.DuckSlip = DuckSlipFrames;
      }
    }

    /// <summary>
    /// <c>OnCollideHDodging</c>. Au sol, une esquive qui heurte un mur se change en
    /// glissade si la boite accroupie passe ; sinon, un coin a moins de cinq pixels se
    /// contourne de deux (seulement quand le jeu regarde avant de bouger,
    /// <paramref name="nudge"/>) ; sinon l'elan passe a la verticale.
    /// </summary>
    private static void DodgeHitWall(ref ArcherState s, IWorld world, float dt, bool nudge)
    {
      int dir = Math.Sign(s.SpeedX);

      if (s.OnGround && !s.Sliding)
      {
        s.Sliding = true;

        if (!Blocked(world, s, s.X + dir, s.Y))
        {
          s.X = world.WrapX(s.X + dir);
          s.SpeedX *= SlideBoost;
          s.SpeedY *= SlideBoost;
          return;
        }

        s.Sliding = false;
      }

      if (!Blocked(world, s, s.X + dir, s.Y - 5f))
      {
        if (nudge)
        {
          MoveV(ref s, -2f * dt, world, Hit.None);
        }

        return;
      }

      if (!Blocked(world, s, s.X + dir, s.Y + 5f))
      {
        if (nudge)
        {
          MoveV(ref s, 2f * dt, world, Hit.None);
        }

        return;
      }

      if (Math.Abs(s.SpeedY) > 0.02f)
      {
        float len = (float)Math.Sqrt(s.SpeedX * s.SpeedX + s.SpeedY * s.SpeedY);
        s.SpeedY = len * Math.Sign(s.SpeedY);
        s.SpeedX = 0f;
      }
    }

    /// <summary>
    /// <c>OnCollideVDodging</c>. Une esquive oblique qui touche sol ou plafond passe a
    /// l'horizontale ; une esquive VERTICALE contourne le bord a moins de cinq pixels.
    /// </summary>
    private static void DodgeHitFloor(ref ArcherState s, IWorld world, float dt, bool nudge)
    {
      if (Math.Abs(s.SpeedX) >= 0.02f)
      {
        float len = (float)Math.Sqrt(s.SpeedX * s.SpeedX + s.SpeedY * s.SpeedY);
        s.SpeedX = len * Math.Sign(s.SpeedX);
        s.SpeedY = 0f;
        return;
      }

      if (!nudge)
      {
        return;
      }

      float dy = s.SpeedY > 0f ? 1f : -1f;

      for (int dir = -1; dir <= 1; dir += 2)
      {
        bool open = !Blocked(world, s, s.X + 5f * dir, s.Y + dy) || !Blocked(world, s, s.X + 3f * dir, s.Y + dy);

        if (s.SpeedY > 0f)
        {
          Box(s, s.X, s.Y, out float l, out float t, out float r, out float b);
          open = open && (!world.JumpThruOutside(l, t, r, b, 5f * dir, 1f, s.Time)
              || !world.JumpThruOutside(l, t, r, b, 3f * dir, 1f, s.Time));
        }

        if (open)
        {
          MoveH(ref s, 2f * dir * dt, world, Hit.None);
          return;
        }
      }
    }

    private static void Jump(ref ArcherState s, IWorld world, int moveX, int ledgeDir)
    {
      s.JumpBuffer = 0f;
      s.JumpGrace = 0f;
      s.AutoBounce = false;

      // Sur un tremplin - ou juste apres en avoir quitte un -, le saut part a -4,3.
      Box(s, s.X, s.Y, out float l, out float t, out float r, out float b);
      s.SpeedY = s.OnPad || world.JumpPadBelow(l, t, r, b) ? PadJumpSpeed : JumpSpeed;

      if (ledgeDir != 0)
      {
        s.Facing = ledgeDir;
        s.SpeedX = ledgeDir * LedgeJumpX;
        s.AutoMove = ledgeDir;
        s.AutoMoveLeft = AutoMoveLedgeJump;
      }

      if (moveX != 0)
      {
        s.SpeedX += JumpBoostX * moveX;
      }

      s.CanVarJump = true;
    }

    /// <summary>
    /// <c>HotCoalsBounce</c> : au sol sur des braises, l'archer rebondit - plus haut saut
    /// tenu -, gagne un peu d'elan dans le sens du stick, et monte comme un saut tenu
    /// (<c>autoBounce</c>) jusqu'a redescendre.
    /// </summary>
    private static void HotCoalsBounce(ref ArcherState s, ArcherInput input)
    {
      if (s.SpeedY < 0f)
      {
        return;
      }

      s.SpeedY = input.Jump ? CoalsBounceHeld : CoalsBounce;

      if (input.MoveX != 0)
      {
        s.SpeedX += input.MoveX * CoalsPush;
      }

      s.SpeedX = Math.Max(-CoalsMaxX, Math.Min(CoalsMaxX, s.SpeedX));
      s.AutoBounce = true;
      s.CanVarJump = true;
      s.JumpGrace = 0f;
    }

    /// <summary><c>WingsJump</c> : un battement en l'air, et la gravite coupee un moment.</summary>
    private static void WingsJump(ref ArcherState s)
    {
      s.AutoBounce = false;
      s.JumpBuffer = 0f;
      s.JumpGrace = 0f;
      s.SpeedY = FlapSpeed;
      s.CanVarJump = true;
      s.Flap = 1f;
    }

    private static void WallJump(ref ArcherState s, int dir)
    {
      s.JumpBuffer = 0f;
      s.JumpGrace = 0f;
      s.Flap = 0f;
      s.SpeedY = JumpSpeed;
      s.SpeedX = dir * WallJumpX;
      s.CanVarJump = true;
      s.WallStick = WallStickStart;
      s.Facing = dir;
      s.AutoMove = dir;
      s.AutoMoveLeft = AutoMoveWallJump;
    }

    private static bool DodgeWallJump(ref ArcherState s, int dir)
    {
      if (s.DodgeEnd < DodgeWallJumpMin)
      {
        WallJump(ref s, dir);
        return false;
      }

      s.JumpBuffer = 0f;
      s.JumpGrace = 0f;

      double angle = -Math.PI / 2 + Math.PI / 4 * dir;
      s.SpeedX = (float)Math.Cos(angle) * DodgeSpeed;
      s.SpeedY = (float)Math.Sin(angle) * DodgeSpeed;

      s.DodgeEnd = DodgeFrames;
      s.WallStick = WallStickStart;
      s.Flap = 0f;
      s.Facing = dir;
      s.AutoMove = dir;
      s.AutoMoveLeft = AutoMoveWallJump;
      return true;
    }

    private static bool CanGrabLedge(IWorld world, ArcherState s, int targetY, int dir)
    {
      float cornerX = s.X + 6f * dir;

      return !Blocked(world, s, s.X, targetY + 2f)
          && !Blocked(world, s, s.X, s.Y + 5f)
          && !world.PointSolid(cornerX, targetY - 1f, s.Time)
          && world.PointSolid(cornerX, targetY, s.Time);
    }

    private static void GrabLedge(ref ArcherState s, int targetY, int dir, IWorld world)
    {
      s.Facing = dir;
      s.Y = targetY + 2f;

      for (int i = 0; i < 10 && !Blocked(world, s, s.X + dir, s.Y); i++)
      {
        s.X = world.WrapX(s.X + dir);
      }

      s.SpeedX = 0f;
      s.SpeedY = 0f;
      s.Flap = 0f;
      s.Hanging = true;
    }

    private static bool CanWallJump(IWorld world, ArcherState s, int dir)
    {
      // Pas de saut mural ni de glissade contre un mur avec des ailes.
      return !s.Wings && !Blocked(world, s, s.X, s.Y + 5f) && Blocked(world, s, s.X + 2f * dir, s.Y);
    }

    private static bool CanDodgeWallJump(IWorld world, ArcherState s, int dir)
    {
      return Blocked(world, s, s.X + 2f * dir, s.Y);
    }

    private static void MoveH(ref ArcherState s, float amount, IWorld world, Hit hit)
    {
      s.RemX += amount;
      int n = (int)Math.Round((double)s.RemX);

      if (n == 0)
      {
        return;
      }

      int step = Math.Sign(n);
      s.RemX -= n;

      while (n != 0)
      {
        if (Blocked(world, s, s.X + step, s.Y))
        {
          s.RemX = 0f;

          if (hit == Hit.Dodge)
          {
            DodgeHitWall(ref s, world, 0f, false);
          }
          else if (hit == Hit.Normal)
          {
            s.SpeedX = 0f;
          }

          return;
        }

        s.X = world.WrapX(s.X + step);
        n -= step;
      }
    }

    private static void MoveV(ref ArcherState s, float amount, IWorld world, Hit hit)
    {
      s.RemY += amount;
      int n = (int)Math.Round((double)s.RemY);

      if (n == 0)
      {
        return;
      }

      int step = Math.Sign(n);
      s.RemY -= n;

      while (n != 0)
      {
        bool stopped = Blocked(world, s, s.X, s.Y + step)
            || (step > 0 && JumpThruUnder(world, s, s.X, s.Y));

        if (stopped)
        {
          s.RemY = 0f;

          if (hit == Hit.Dodge)
          {
            DodgeHitFloor(ref s, world, 0f, false);
          }
          else if (hit == Hit.Normal)
          {
            if (s.SpeedY > 0f)
            {
              s.SpeedX += (0f - s.SpeedX) * (LandingBrake * (s.SpeedY / MaxFall));
            }
            else if (s.Flap > 0f && s.SpeedY < 0f)
            {
              // Un battement contre le plafond renvoie vers le bas (OnCollideV).
              s.SpeedY = FlapCeilingBounce;
              s.FlapBounce = FlapBounceFrames;
              return;
            }

            s.SpeedY = 0f;
          }

          return;
        }

        s.Y = world.WrapY(s.Y + step);
        n -= step;
      }
    }

    /// <summary>
    /// Peut-on se tenir debout ici ? Le corps libre, le sol dessous - solide ou
    /// traversable - et rien de mortel. Ce sont les graines du graphe.
    /// </summary>
    public static bool CanStand(IWorld world, float x, float y)
    {
      var s = new ArcherState();
      return !Blocked(world, s, x, y) && OnGroundAt(world, s, x, y) && !world.IsDeadly(x, y);
    }

    private static bool OnGroundAt(IWorld world, ArcherState s, float x, float y)
    {
      return Blocked(world, s, x, y + 1f) || JumpThruUnder(world, s, x, y);
    }

    private static bool JumpThruUnder(IWorld world, ArcherState s, float x, float y)
    {
      Box(s, x, y, out float l, out float t, out float r, out float b);
      return world.JumpThruBelow(l, t, r, b, s.Time);
    }

    private static bool InJumpThru(IWorld world, ArcherState s, float x, float y)
    {
      Box(s, x, y, out float l, out float t, out float r, out float b);
      return world.BoxJumpThru(l, t, r, b, s.Time);
    }

    private static bool Blocked(IWorld world, ArcherState s, float x, float y)
    {
      Box(s, x, y, out float l, out float t, out float r, out float b);
      return world.BoxSolid(l, t, r, b, s.Time);
    }

    private static void Box(ArcherState s, float x, float y, out float left, out float top,
        out float right, out float bottom)
    {
      left = x + BoxLeft;
      right = x + BoxRight;
      top = y + (s.Ducking || s.Sliding ? DuckTop : BoxTop);
      bottom = y + BoxBottom;
    }

    private static float Approach(float value, float target, float amount)
    {
      if (value < target)
      {
        return Math.Min(value + amount, target);
      }

      return Math.Max(value - amount, target);
    }
  }
}
