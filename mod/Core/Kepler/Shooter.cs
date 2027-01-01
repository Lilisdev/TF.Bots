// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/Shooter.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using Microsoft.Xna.Framework;
using TowerFall;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// OU tirer, calcule en faisant voler la fleche - CELLE qu'on a sous la main.
  ///
  /// **C'est le meme principe que les deplacements, applique au tir.** Jimmy et Nova
  /// visent la ou l'adversaire EST : ils tirent dans sa direction, a huit directions, et
  /// la fleche arrive ou il etait. Kepler simule la fleche (<see cref="ArrowSim"/>) contre
  /// un adversaire qui CONTINUE a sa vitesse. La direction retenue est celle dont la
  /// fleche le rencontre, le plus tot.
  ///
  /// **Et chaque type se tire a sa facon** (<see cref="ArrowKind"/>) :
  ///
  /// - le **laser** ne retombe pas et rebondit sept fois : un tir dans un mur peut toucher
  ///   derriere un angle - et revenir sur son tireur, ce que la simulation refuse ;
  /// - l'**eclair** et la **plume** ne retombent pas : ils portent plus loin, tout droit ;
  /// - la **foreuse** traverse le premier mur : un adversaire a couvert n'est plus a l'abri ;
  /// - les **bombes** et la fleche **a declenchement** n'ont pas besoin de toucher : plantees
  ///   a moins de trente pixels de l'adversaire, vue degagee, elles le tuent. Mais jamais
  ///   a bout portant : l'explosion ne fait pas le tri ;
  /// - le **jouet** ne blesse personne : on ne le tire pas, on change de fleche.
  ///
  /// Le jeu aide de son cote : sous trente-six pixels et a moins de soixante-cinq degres,
  /// il redresse la fleche vers la cible (<c>FindAutoLockAngle</c>). De pres, viser large
  /// suffit donc, et c'est ce que fait <see cref="Locked"/>.
  /// </summary>
  internal static class Shooter
  {
    /// <summary>Au-dela, la fleche qui retombe est trop loin ou trop basse : ce n'est plus un tir.</summary>
    public const int MaxFrames = 45;

    /// <summary>Une fleche qui ne retombe pas porte plus loin.</summary>
    public const int MaxFramesStraight = 70;

    /// <summary>Le verrouillage du jeu : trente-six pixels, soixante-cinq degres.</summary>
    public const float LockRange = 36f;
    public const float LockAngle = 1.134464f;

    /// <summary>La fleche part un pixel au-dessus du centre de l'archer.</summary>
    public const float ArrowUp = -1f;

    /// <summary>Marge sur la boite de l'adversaire : une fleche qui frole touche.</summary>
    private const float HitMargin = 2f;

    /// <summary>Tant d'images apres le tir, la fleche peut toucher son tireur (rebond, retombee).</summary>
    private const int SelfHitAfter = 6;

    /// <summary>Une explosion a moins de (rayon + cette marge) du tireur : on ne tire pas.</summary>
    private const float BlastSafety = 22f;

    /// <summary>Une fleche explosive plantee a moins de (rayon - cette marge) de l'adversaire le tue.</summary>
    private const float BlastSure = 6f;

    /// <summary>
    /// La direction a huit pans qui touche, ou (0,0) si rien ne touche.
    /// </summary>
    /// <param name="type">La fleche qui partira : la premiere du carquois.</param>
    /// <param name="frames">Images avant l'impact, quand il y en a un.</param>
    public static bool Aim(ArcherState me, WorldSnapshot world, ArrowTypes type, out int ax, out int ay,
        out int frames)
    {
      ax = 0;
      ay = 0;
      frames = 0;

      ArrowKind kind = ArrowKind.Of(type);

      if (world == null || world.Foes.Count == 0 || kind.Harmless)
      {
        return false;
      }

      int best = int.MaxValue;

      for (int dy = -1; dy <= 1; dy++)
      {
        for (int dx = -1; dx <= 1; dx++)
        {
          if (dx == 0 && dy == 0)
          {
            continue;
          }

          if (Flies(me, world, kind, dx, dy, out int hit) && hit < best)
          {
            best = hit;
            ax = dx;
            ay = dy;
          }
        }
      }

      frames = best;
      return best < int.MaxValue;
    }

    /// <summary>Jusqu'ou l'on accepte de tirer avec ce type : plus loin quand la fleche ne retombe pas.</summary>
    public static int Reach(ArrowTypes type)
    {
      // 38 images pour une fleche qui retombe : vingt-cinq droites, puis le debut de la
      // chute, que la simulation suit. Avant (30), Kepler ne tirait qu'a bout portant.
      return ArrowKind.Of(type).Falls ? 38 : 55;
    }

    /// <summary>
    /// La fleche tiree dans cette direction rencontre-t-elle un adversaire ? Le decor
    /// l'arrete (ou la renvoie, ou la laisse passer, selon son type), l'adversaire continue
    /// a sa vitesse.
    /// </summary>
    private static bool Flies(ArcherState me, WorldSnapshot world, ArrowKind kind, int dx, int dy, out int frames)
    {
      frames = 0;

      float angle = (float)Math.Atan2(dy, dx);
      float x = me.X;
      float y = me.Y + ArrowUp;

      // Le verrouillage du jeu : de pres et a peu pres dans l'axe, la fleche part droit
      // sur l'adversaire, quelle que soit la direction exacte.
      if (Locked(world, x, y, angle, out int locked, out float lockedAt))
      {
        // Une bombe a bout portant emporte aussi celui qui la tire.
        if (kind.Blast > 0f && lockedAt < kind.Blast + BlastSafety)
        {
          return false;
        }

        frames = locked;
        return true;
      }

      var flight = new Flight
      {
        X = x,
        Y = y,
        VX = (float)Math.Cos(angle) * kind.Speed,
        VY = Math.Abs(dy) == 0 ? 0f : (float)Math.Sin(angle) * kind.Speed,
        Kind = kind,
        Straight = ArrowSim.StraightFrames,
        Bounces = kind.Bounces,
        Flying = true,
        Fuse = -1f,
        DirX = (float)Math.Cos(angle),
        DirY = (float)Math.Sin(angle),
      };

      int foes = world.Foes.Count;
      var boxes = new Box[foes + 1];
      int max = kind.Falls ? MaxFrames : MaxFramesStraight;

      for (int f = 1; f <= max; f++)
      {
        for (int i = 0; i < foes; i++)
        {
          boxes[i] = FoeBox(world, i, f);
        }

        // Le tireur lui-meme : un laser qui rebondit, une fleche tiree en l'air qui retombe.
        boxes[foes] = new Box
        {
          X = me.X,
          Y = me.Y,
          HalfWidth = ArcherPhysics.BoxRight + HitMargin,
          Top = ArcherPhysics.BoxTop - HitMargin,
          Bottom = ArcherPhysics.BoxBottom + HitMargin,
        };

        int hit = ArrowSim.Step(ref flight, world, 1f, 0f, boxes, f > SelfHitAfter ? foes + 1 : foes, -1);

        if (hit == foes)
        {
          return false;
        }

        if (hit >= 0)
        {
          if (kind.Blast > 0f && Endangers(world, flight, me))
          {
            return false;
          }

          frames = f;
          return true;
        }

        if (!flight.Flying)
        {
          // Plantee. Une fleche ordinaire est perdue ; une explosive fait encore son
          // oeuvre si l'adversaire est dans son rayon, et nous hors de portee.
          if (kind.Blast > 0f && !Endangers(world, flight, me) && Blasts(world, flight, kind, f))
          {
            frames = f;
            return true;
          }

          return false;
        }
      }

      return false;
    }

    /// <summary>L'explosion de la fleche plantee la atteindrait-elle son tireur ?</summary>
    private static bool Endangers(WorldSnapshot world, Flight flight, ArcherState me)
    {
      ArrowSim.BlastCentre(world, flight, 0f, out float ex, out float ey);
      return ArrowSim.InBlast(world, flight.Kind, ex, ey, me.X, me.Y, 0f, BlastSafety);
    }

    /// <summary>
    /// Un adversaire dans le rayon de la fleche plantee - la ou il est maintenant ET la ou
    /// il sera : une bombe met cinquante images a exploser, un adversaire qui file sera
    /// loin.
    /// </summary>
    private static bool Blasts(WorldSnapshot world, Flight flight, ArrowKind kind, int frames)
    {
      ArrowSim.BlastCentre(world, flight, 0f, out float ex, out float ey);

      int later = kind.Fused ? (int)ArrowKind.FuseFrames : frames + 10;

      for (int i = 0; i < world.Foes.Count; i++)
      {
        Box now = FoeBox(world, i, frames);
        Box then = FoeBox(world, i, later);

        if (ArrowSim.InBlast(world, kind, ex, ey, now.X, now.Y, 0f, -BlastSure)
            && ArrowSim.InBlast(world, kind, ex, ey, then.X, then.Y, 0f, 0f))
        {
          return true;
        }
      }

      return false;
    }

    /// <summary>Faut-il faire sauter nos fleches a declenchement : un adversaire dans le rayon, et pas nous.</summary>
    public static bool Detonate(ArcherState me, WorldSnapshot world)
    {
      bool any = false;

      foreach (ThreatArrow arrow in world.Arrows)
      {
        if (!arrow.Ours || !arrow.Armed)
        {
          continue;
        }

        Flight flight = Reflex.FlightOf(arrow);
        ArrowSim.BlastCentre(world, flight, 0f, out float ex, out float ey);

        // TOUTES nos fleches sautent ensemble : une seule trop pres de nous suffit a renoncer.
        if (ArrowSim.InBlast(world, flight.Kind, ex, ey, me.X, me.Y, 0f, BlastSafety - 8f))
        {
          return false;
        }

        foreach (var foe in world.Foes)
        {
          if (ArrowSim.InBlast(world, flight.Kind, ex, ey, foe.At.X, foe.At.Y, 0f, 0f))
          {
            any = true;
          }
        }
      }

      return any;
    }

    /// <summary>La boite d'un adversaire, la ou il sera dans <paramref name="frames"/> images.</summary>
    private static Box FoeBox(WorldSnapshot world, int index, int frames)
    {
      var foe = world.Foes[index];

      return new Box
      {
        X = world.WrapX(foe.At.X + foe.Speed.X * frames),
        Y = world.WrapY(foe.At.Y + foe.Speed.Y * frames),
        HalfWidth = ArcherPhysics.BoxRight + HitMargin,
        Top = (foe.Ducking ? ArcherPhysics.DuckTop : ArcherPhysics.BoxTop) - HitMargin,
        Bottom = ArcherPhysics.BoxBottom + HitMargin,
      };
    }

    /// <summary>Le verrouillage automatique : la fleche ira droit au but, ligne degagee.</summary>
    private static bool Locked(WorldSnapshot world, float x, float y, float angle, out int frames, out float distance)
    {
      frames = 0;
      distance = 0f;

      foreach (var foe in world.Foes)
      {
        float dx = world.DiffX(x, foe.At.X);
        float dy = world.DiffY(y, foe.At.Y);
        float apart = (float)Math.Sqrt(dx * dx + dy * dy);

        if (apart > LockRange)
        {
          continue;
        }

        float toFoe = (float)Math.Atan2(dy, dx);
        float diff = Math.Abs(ArrowSim.Wrap(toFoe - angle));

        if (diff > LockAngle || !ArrowSim.Clear(world, x, y, dx, dy, 0f))
        {
          continue;
        }

        frames = Math.Max(1, (int)(apart / 4f));
        distance = apart;
        return true;
      }

      return false;
    }
  }
}
