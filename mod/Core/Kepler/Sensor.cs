// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/Sensor.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// Lit l'etat REEL d'un archer, dans les unites de la simulation.
  ///
  /// **Presque tout ce qui decide du mouvement suivant est prive** : la fraction de pixel
  /// en attente, ce qui reste de l'esquive et de sa prolongation, le delai de grace,
  /// l'appui de saut garde en memoire, le droit de prolonger un saut, la vitesse de
  /// glissade contre un mur, la direction imposee apres un saut mural. Une prevision qui
  /// les ignore part d'un etat faux. On les lit par reflexion, une fois par image et par
  /// archer - jamais dans une boucle de simulation.
  ///
  /// Un champ introuvable rend zero ou faux : l'etat le plus neutre, pas une invention.
  /// </summary>
  internal sealed class Sensor
  {
    private const float NEVER = 1000f;

    /// <summary>
    /// Temps ecoule depuis la derniere image passee en esquive, en images de soixantieme.
    ///
    /// Le jeu ne publie de la recharge qu'un drapeau, <c>dodgeCooldown</c>, que son
    /// planificateur baisse vingt-cinq images plus tard : il dit SI l'on attend, ce compte
    /// dit COMBIEN de temps encore. Il s'ecoule de TimeMult, comme le planificateur.
    /// </summary>
    private float sinceDodge = NEVER;

    /// <summary>Idem pour l'elan force : le jeu ne dit pas quand il finira.</summary>
    private float sinceAuto = NEVER;
    private int lastAuto;

    public void Reset()
    {
      sinceDodge = NEVER;
      sinceAuto = NEVER;
      lastAuto = 0;
    }

    /// <param name="jumpHeld">
    /// Le saut etait-il tenu a l'image precedente. Le jeu ne le garde nulle part de
    /// lisible, mais qui l'a envoye le sait - et c'est ce qui separe un APPUI d'un
    /// maintien dans la simulation.
    /// </param>
    public ArcherState Read(Player me, bool jumpHeld)
    {
      float dt = KeplerStep.Mult;
      bool dodging = me.State == Player.PlayerStates.Dodging;

      if (dodging)
      {
        sinceDodge = 0f;
      }
      else if (sinceDodge < NEVER)
      {
        sinceDodge += dt;
      }

      int auto = Int(me, ref autoMoveField, "autoMove");

      if (auto != 0 && auto != lastAuto)
      {
        sinceAuto = 0f;
      }
      else if (auto != 0 && sinceAuto < NEVER)
      {
        sinceAuto += dt;
      }

      lastAuto = auto;

      Vector2 rem = Vec(me, ref counterField, "counter");

      return new ArcherState
      {
        X = me.X,
        Y = me.Y,
        RemX = rem.X,
        RemY = rem.Y,
        SpeedX = me.Speed.X,
        SpeedY = me.Speed.Y,
        Facing = (int)me.Facing < 0 ? -1 : 1,
        OnGround = me.OnGround,
        Ducking = me.State == Player.PlayerStates.Ducking,
        Dodging = dodging,

        DodgeEnd = dodging ? Count(me, ref endCounter, "dodgeEndCounter") : 0f,
        Stall = dodging ? Count(me, ref stallCounter, "dodgeStallCounter") : 0f,
        CatchFreeze = dodging ? Count(me, ref catchCounter, "dodgeCatchCounter") : 0f,
        DodgeCooldown = CooldownLeft(me, dodging),
        Sliding = me.DodgeSliding,
        DuckSlip = Float(me, ref duckSlipField, "duckSlipCounter", 0f),

        CanVarJump = Flag(me, ref varJumpFlag, "canVarJump"),
        AutoBounce = Flag(me, ref autoBounceFlag, "autoBounce"),
        Slip = 1f - Float(me, ref slipperyField, "slipperyControl", 1f),
        Wings = me.HasWings,
        OnPad = Named(me, ref lastPlatformField, "lastPlatform", "JumpPad"),
        Boots = me.HasSpeedBoots,
        Flap = 1f - Float(me, ref flapGravityField, "flapGravity", 1f),
        FlapBounce = Count(me, ref flapBounceCounter, "flapBounceCounter"),
        JumpHeld = jumpHeld,
        JumpBuffer = Count(me, ref bufferCounter, "jumpBufferCounter"),
        JumpGrace = Count(me, ref graceCounter, "jumpGraceCounter"),

        WallStick = Float(me, ref wallStickField, "wallStickMax"),
        Cling = me.Cling,

        // Suspendu, et le saut de rebord en attente apres avoir lache.
        Hanging = me.State == Player.PlayerStates.LedgeGrab,
        GraceLedgeDir = Int(me, ref graceLedgeField, "graceLedgeDir"),

        // Douze images apres un saut mural - six apres un saut de rebord, seize apres un
        // saut de glissade : on ne sait pas lequel, on prend le plus courant.
        AutoMove = auto,
        AutoMoveLeft = auto != 0 ? Math.Max(0.5f, ArcherPhysics.AutoMoveWallJump - sinceAuto) : 0f,
      };
    }

    private float CooldownLeft(Player me, bool dodging)
    {
      if (dodging)
      {
        return ArcherPhysics.DodgeLockout;
      }

      if (!Flag(me, ref cooldownFlag, "dodgeCooldown"))
      {
        return 0f;
      }

      if (sinceDodge >= NEVER)
      {
        return ArcherPhysics.DodgeCooldownFrames;
      }

      // **Vingt-cinq, plus l'image en cours, moins le temps ecoule.** LeaveDodge planifie
      // la fin a vingt-cinq PENDANT la mise a jour de l'etat, apres le planificateur de
      // l'image : le premier decompte tombe a l'image suivante. Notre compte, lui, inclut
      // deja la duree de l'image qu'on s'apprete a jouer - on la rend.
      //
      // Une constante ne suffit pas, et c'est la troisieme partie mesuree qui l'a montre :
      // avec vingt-six, le planificateur avait encore 0,05 a ecouler quand la simulation
      // croyait l'esquive revenue. Le pas est variable ; a la frontiere, le centieme compte.
      //
      // Jamais zero tant que le drapeau est leve : c'est lui qui juge de la fin.
      return Math.Max(0.01f, ArcherPhysics.DodgeCooldownFrames + KeplerStep.Mult - sinceDodge);
    }

    private static float Count(Player me, ref FieldInfo field, string name)
    {
      try
      {
        field ??= AccessTools.Field(typeof(Player), name);

        if (field?.GetValue(me) is Counter counter)
        {
          return counter.Value;
        }
      }
      catch (Exception)
      {
      }

      return 0f;
    }

    /// <summary>Le champ contient-il un objet de ce type ? (<c>lastPlatform is JumpPad</c>)</summary>
    private static bool Named(Player me, ref FieldInfo field, string name, string type)
    {
      try
      {
        field ??= AccessTools.Field(typeof(Player), name);
        return field?.GetValue(me)?.GetType().Name == type;
      }
      catch (Exception)
      {
        return false;
      }
    }

    private static bool Flag(Player me, ref FieldInfo field, string name)
    {
      try
      {
        field ??= AccessTools.Field(typeof(Player), name);
        return field?.GetValue(me) is bool value && value;
      }
      catch (Exception)
      {
        return false;
      }
    }

    private static int Int(Player me, ref FieldInfo field, string name)
    {
      try
      {
        field ??= AccessTools.Field(typeof(Player), name);
        return field?.GetValue(me) is int value ? value : 0;
      }
      catch (Exception)
      {
        return 0;
      }
    }

    private static float Float(Player me, ref FieldInfo field, string name,
        float fallback = ArcherPhysics.WallStickStart)
    {
      try
      {
        field ??= AccessTools.Field(typeof(Player), name);
        return field?.GetValue(me) is float value ? value : fallback;
      }
      catch (Exception)
      {
        return fallback;
      }
    }

    private static Vector2 Vec(Player me, ref FieldInfo field, string name)
    {
      try
      {
        // Le champ est declare par Actor : AccessTools remonte la hierarchie.
        field ??= AccessTools.Field(typeof(Player), name);
        return field?.GetValue(me) is Vector2 value ? value : Vector2.Zero;
      }
      catch (Exception)
      {
        return Vector2.Zero;
      }
    }

    private static FieldInfo endCounter;
    private static FieldInfo stallCounter;
    private static FieldInfo graceCounter;
    private static FieldInfo catchCounter;
    private static FieldInfo bufferCounter;
    private static FieldInfo varJumpFlag;
    private static FieldInfo cooldownFlag;
    private static FieldInfo autoMoveField;
    private static FieldInfo wallStickField;
    private static FieldInfo counterField;
    private static FieldInfo graceLedgeField;
    private static FieldInfo duckSlipField;
    private static FieldInfo autoBounceFlag;
    private static FieldInfo slipperyField;
    private static FieldInfo flapGravityField;
    private static FieldInfo flapBounceCounter;
    private static FieldInfo lastPlatformField;
  }
}
