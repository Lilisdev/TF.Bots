// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/Arrows.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using TowerFall;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// Ce qu'un TYPE de fleche change a son vol et a ce qu'elle fait en arrivant - lu dans
  /// les classes du jeu (<c>LaserArrow</c>, <c>BoltArrow</c>, <c>BombArrow</c>...), pas
  /// devine.
  ///
  /// | Type      | Vol                                              | A l'arrivee                         |
  /// |-----------|--------------------------------------------------|-------------------------------------|
  /// | Normal    | 4 px/image, droit 25 images puis chute           | blesse                              |
  /// | Bomb      | comme la normale                                 | EXPLOSE 50 images apres le tir, 35 px |
  /// | SuperBomb | comme la normale                                 | explose en CROIX, 55 px             |
  /// | Laser     | 5 px/image, jamais de chute, 7 rebonds           | blesse                              |
  /// | Bramble   | comme la normale                                 | des ronces poussent autour du mur touche |
  /// | Drill     | comme la normale, TRAVERSE un mur                | blesse                              |
  /// | Bolt      | 4 px/image, jamais de chute, vire a angle droit vers sa cible | blesse ; disparait au mur |
  /// | Feather   | 6 px/image, jamais de chute, cherche trois fois plus fort | blesse                     |
  /// | Trigger   | comme la normale                                 | explose quand son tireur le DECIDE  |
  /// | Prism     | comme la normale                                 | enferme sa cible                    |
  /// | Toy       | comme la normale                                 | rebondit, ne blesse personne        |
  /// </summary>
  internal struct ArrowKind
  {
    public float Speed;

    /// <summary>Elle retombe apres vingt-cinq images de vol. Laser, eclair et plume : jamais.</summary>
    public bool Falls;

    /// <summary>Le virage vers sa cible, en radians par image, et dans quelles limites.</summary>
    public float Seek;
    public float SeekRadiusSq;
    public float SeekMaxAngle;

    /// <summary>Rebonds sur les murs avant de s'y planter (laser).</summary>
    public int Bounces;

    /// <summary>Elle traverse le premier mur qu'elle rencontre (foreuse).</summary>
    public bool Drills;

    /// <summary>L'eclair : faute de cible devant, il vire d'un coup vers une cible sur le cote.</summary>
    public bool Snaps;

    /// <summary>Rayon dans lequel son explosion TUE ; zero si elle n'explose pas.</summary>
    public float Blast;

    /// <summary>L'explosion ne part que dans les quatre directions (super bombe).</summary>
    public bool Cross;

    /// <summary>Elle explose toute seule, cinquante images apres le tir.</summary>
    public bool Fused;

    /// <summary>Elle explose quand son tireur appuie (tir secondaire).</summary>
    public bool Remote;

    /// <summary>Elle ne blesse personne (jouet).</summary>
    public bool Harmless;

    public const float FuseFrames = 50f;

    public static ArrowKind Of(ArrowTypes type)
    {
      var kind = new ArrowKind
      {
        Speed = 4f,
        Falls = true,
        Seek = 0.034906585f,
        SeekRadiusSq = 4900f,
        SeekMaxAngle = 0.6981317f,
      };

      switch (type)
      {
        case ArrowTypes.Bomb:
          kind.Blast = 35f;
          kind.Fused = true;
          break;

        case ArrowTypes.SuperBomb:
          kind.Blast = 55f;
          kind.Cross = true;
          kind.Fused = true;
          break;

        case ArrowTypes.Trigger:
          kind.Blast = 35f;
          kind.Remote = true;
          break;

        case ArrowTypes.Laser:
          kind.Speed = 5f;
          kind.Falls = false;
          kind.Seek = 0.017453292f;
          kind.Bounces = 7;
          break;

        case ArrowTypes.Bolt:
          kind.Falls = false;
          kind.Seek = 0.017453292f;
          kind.SeekRadiusSq = 6400f;
          kind.SeekMaxAngle = 0.5235988f;
          kind.Snaps = true;
          break;

        case ArrowTypes.Feather:
          kind.Speed = 6f;
          kind.Falls = false;
          kind.Seek = 0.05235988f;
          break;

        case ArrowTypes.Drill:
          kind.Drills = true;
          break;

        case ArrowTypes.Toy:
          kind.Harmless = true;
          break;
      }

      return kind;
    }
  }

  /// <summary>Une fleche en vol dans la simulation.</summary>
  internal struct Flight
  {
    public float X;
    public float Y;
    public float VX;
    public float VY;
    public ArrowKind Kind;

    /// <summary>Images de vol droit qui lui restent (si elle retombe).</summary>
    public float Straight;

    /// <summary>Son virage reel par image : zero quand elle ne cherche pas cette cible.</summary>
    public float Seek;

    public int Bounces;
    public bool Drilled;
    public bool InWall;

    /// <summary>Images avant qu'un eclair puisse virer.</summary>
    public float Snap;

    /// <summary>Encore en vol : sinon plantee, ou disparue.</summary>
    public bool Flying;

    /// <summary>Images avant l'explosion ; negatif s'il n'y en a pas de prevue.</summary>
    public float Fuse;

    /// <summary>Sa derniere direction : l'explosion part dix pixels en arriere de la pointe.</summary>
    public float DirX;
    public float DirY;
  }

  /// <summary>Une cible pour la fleche simulee : une boite, et le point qu'elle cherche.</summary>
  internal struct Box
  {
    public float X;
    public float Y;
    public float HalfWidth;

    /// <summary>Haut et bas de la boite, relatifs a Y.</summary>
    public float Top;
    public float Bottom;

    /// <summary>Le point que les fleches cherchent est plus bas sur un archer accroupi.</summary>
    public float SeekDown;
  }

  /// <summary>
  /// Le vol d'une fleche, image par image, tel que le jeu le calcule - le meme code pour
  /// celles qu'on tire (<see cref="Shooter"/>) et celles qu'on recoit (<see cref="Reflex"/>).
  /// </summary>
  internal static class ArrowSim
  {
    public const float Gravity = 0.2f;
    public const float Drag = 0.03f;
    public const float MaxFall = 5.5f;
    public const int StraightFrames = 25;

    /// <summary>
    /// Une image de vol. Rend l'indice de la boite touchee en chemin, ou -1. Le trajet est
    /// regarde par pas de deux pixels : une fleche avance de quatre a six par image, un
    /// archer fait huit de large.
    /// </summary>
    /// <param name="seekAt">La boite que la fleche cherche, ou -1.</param>
    public static int Step(ref Flight a, WorldSnapshot world, float dt, float time, Box[] boxes, int count,
        int seekAt)
    {
      if (!a.Flying)
      {
        return -1;
      }

      bool straight = !a.Kind.Falls || a.Straight > 0f;

      if (straight)
      {
        if (a.Kind.Falls)
        {
          // La chute ne commence qu'a l'image suivant la fin du compteur.
          a.Straight -= dt;
        }

        if (seekAt >= 0 && seekAt < count && a.Seek > 0f)
        {
          Box target = boxes[seekAt];
          bool turned = Turn(ref a, target, world, dt, time);

          if (!turned && a.Kind.Snaps)
          {
            Snap(ref a, target, world, dt, time);
          }
        }
      }
      else
      {
        a.VX = Approach(a.VX, 0f, Drag * dt);
        a.VY = Math.Min(a.VY + Gravity * dt, MaxFall);
      }

      float dx = a.VX * dt;
      float dy = a.VY * dt;

      // Le laser rebondit : l'axe qui bute s'inverse, comme MoveH puis MoveV dans le jeu.
      if (a.Bounces > 0 && straight)
      {
        if (world.PointSolid(world.WrapX(a.X + dx), a.Y, time))
        {
          a.VX = -a.VX;
          dx = -dx;
          a.Bounces--;
        }

        if (a.Bounces > 0 && world.PointSolid(world.WrapX(a.X + dx), world.WrapY(a.Y + dy), time))
        {
          a.VY = -a.VY;
          dy = -dy;
          a.Bounces--;
        }
      }

      float length = (float)Math.Sqrt(a.VX * a.VX + a.VY * a.VY);

      if (length > 0.01f)
      {
        a.DirX = a.VX / length;
        a.DirY = a.VY / length;
      }

      int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) / 2f));
      float fromX = a.X;
      float fromY = a.Y;

      for (int i = 1; i <= steps; i++)
      {
        float x = world.WrapX(fromX + dx * i / steps);
        float y = world.WrapY(fromY + dy * i / steps);

        for (int b = 0; b < count; b++)
        {
          if (Inside(world, boxes[b], x, y))
          {
            a.X = x;
            a.Y = y;
            return b;
          }
        }

        if (world.PointSolid(x, y, time))
        {
          if (a.Kind.Drills && !a.Drilled)
          {
            // La foreuse entre dans le mur et continue ; elle ne forera plus apres en etre sortie.
            a.InWall = true;
          }
          else
          {
            // Plantee : elle reste juste avant le mur.
            a.Flying = false;
            return -1;
          }
        }
        else if (a.InWall)
        {
          a.InWall = false;
          a.Drilled = true;
        }

        a.X = x;
        a.Y = y;
      }

      return -1;
    }

    /// <summary>L'explosion de cette fleche, la ou elle est, tue-t-elle un archer place la ?</summary>
    public static bool BlastKills(WorldSnapshot world, Flight a, float px, float py, float time)
    {
      if (a.Kind.Blast <= 0f)
      {
        return false;
      }

      BlastCentre(world, a, time, out float ex, out float ey);
      return InBlast(world, a.Kind, ex, ey, px, py, time, 8f);
    }

    /// <summary>Le centre de l'explosion : dix pixels en arriere de la pointe, sauf dans un mur.</summary>
    public static void BlastCentre(WorldSnapshot world, Flight a, float time, out float ex, out float ey)
    {
      ex = world.WrapX(a.X - a.DirX * 10f);
      ey = world.WrapY(a.Y - a.DirY * 10f);

      if (world.PointSolid(ex, ey, time))
      {
        ex = a.X;
        ey = a.Y;
      }
    }

    /// <summary>
    /// Le jeu teste les quatre coins de l'archer, vue degagee : a moins de 35 pixels du
    /// centre (55 pour la super bombe, et seulement dans une croix de trente pixels de
    /// large), il meurt. La marge couvre la distance du centre de l'archer a ses coins.
    /// </summary>
    public static bool InBlast(WorldSnapshot world, ArrowKind kind, float ex, float ey, float px, float py,
        float time, float margin)
    {
      float dx = world.DiffX(ex, px);
      float dy = world.DiffY(ey, py + 1f);
      float reach = kind.Blast + margin;

      if (dx * dx + dy * dy > reach * reach)
      {
        return false;
      }

      if (kind.Cross && Math.Abs(dx) > 15f + margin && Math.Abs(dy) > 15f + margin)
      {
        return false;
      }

      return Clear(world, ex, ey, dx, dy, time);
    }

    /// <summary>Le virage progressif vers la cible. Faux si la fleche ne la cherche pas.</summary>
    private static bool Turn(ref Flight a, Box target, WorldSnapshot world, float dt, float time)
    {
      float dx = world.DiffX(a.X, target.X);
      float dy = world.DiffY(a.Y, target.Y + target.SeekDown);
      float distanceSq = dx * dx + dy * dy;

      if (distanceSq >= a.Kind.SeekRadiusSq)
      {
        return false;
      }

      float direction = (float)Math.Atan2(a.VY, a.VX);
      float diff = Wrap((float)Math.Atan2(dy, dx) - direction);

      if (Math.Abs(diff) > a.Kind.SeekMaxAngle || !Clear(world, a.X, a.Y, dx, dy, time))
      {
        return false;
      }

      float turn = a.Seek * dt;
      float speed = (float)Math.Sqrt(a.VX * a.VX + a.VY * a.VY);

      direction += Math.Max(-turn, Math.Min(turn, diff));
      a.VX = (float)Math.Cos(direction) * speed;
      a.VY = (float)Math.Sin(direction) * speed;
      return true;
    }

    /// <summary>
    /// L'eclair sans cible devant lui : il regarde a quatre-vingt-dix degres de chaque cote,
    /// et si une cible s'y trouve - a moins de 160 pixels, dans un cone de 24 degres, vue
    /// degagee - il vire droit sur elle. Cinq images entre deux virages.
    /// </summary>
    private static void Snap(ref Flight a, Box target, WorldSnapshot world, float dt, float time)
    {
      if (a.Snap > 0f)
      {
        a.Snap -= dt;
        return;
      }

      float dx = world.DiffX(a.X, target.X);
      float dy = world.DiffY(a.Y, target.Y + target.SeekDown);
      float distanceSq = dx * dx + dy * dy;

      if (distanceSq < 100f || distanceSq >= 25600f)
      {
        return;
      }

      float direction = (float)Math.Atan2(a.VY, a.VX);
      float to = (float)Math.Atan2(dy, dx);

      foreach (float side in new[] { 1.5707964f, -1.5707964f })
      {
        if (Math.Abs(Wrap(to - (direction + side))) > 0.41887903f || !Clear(world, a.X, a.Y, dx, dy, time))
        {
          continue;
        }

        float speed = (float)Math.Sqrt(a.VX * a.VX + a.VY * a.VY);
        a.VX = (float)Math.Cos(to) * speed;
        a.VY = (float)Math.Sin(to) * speed;
        a.Snap = 5f;
        return;
      }
    }

    /// <summary>Rien de solide sur le segment parti de (x, y) et long de (dx, dy).</summary>
    public static bool Clear(WorldSnapshot world, float x, float y, float dx, float dy, float time)
    {
      float distance = (float)Math.Sqrt(dx * dx + dy * dy);
      int steps = Math.Max(1, (int)(distance / 5f));

      for (int i = 1; i < steps; i++)
      {
        float t = i / (float)steps;

        if (world.PointSolid(world.WrapX(x + dx * t), world.WrapY(y + dy * t), time))
        {
          return false;
        }
      }

      return true;
    }

    private static bool Inside(WorldSnapshot world, Box box, float x, float y)
    {
      float dx = world.DiffX(box.X, x);
      float dy = world.DiffY(box.Y, y);

      return Math.Abs(dx) <= box.HalfWidth && dy >= box.Top && dy <= box.Bottom;
    }

    private static float Approach(float value, float target, float amount)
    {
      return value < target ? Math.Min(value + amount, target) : Math.Max(value - amount, target);
    }

    public static float Wrap(float angle)
    {
      while (angle > Math.PI) { angle -= (float)(2 * Math.PI); }
      while (angle < -Math.PI) { angle += (float)(2 * Math.PI); }
      return angle;
    }
  }
}
