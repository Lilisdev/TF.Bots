// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/Reflex.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// La couche REFLEXE : esquiver les fleches, les rattraper, fuir une explosion, laisser
  /// passer une boule a pointes.
  ///
  /// **Le meme principe que les deplacements et le tir : on rejoue la physique.** A chaque
  /// image ou quelque chose menace, on fait avancer ensemble l'archer - sur la figure
  /// qu'il est en train de jouer - et les fleches, image par image. S'il y laisse la vie,
  /// on essaie a la place une poignee de gestes de sauvegarde, chacun rejoue contre les
  /// memes menaces, et l'on joue celui qui s'en sort le mieux.
  ///
  /// **Rattraper, c'est esquiver au bon moment.** Le jeu n'a pas de bouton pour ca : un
  /// archer en esquive ATTRAPE toute fleche qui le touche, et sa boite d'esquive est plus
  /// large que lui (12 x 16 au lieu de 8 x 14). Une esquive qui dure encore quand la
  /// fleche arrive est donc un rattrapage ; la simulation le voit et le prefere a un
  /// simple pas de cote, puisqu'il rend une fleche au carquois - et qu'une bombe attrapee
  /// n'explose pas.
  ///
  /// **Chaque type de fleche vole a sa facon** (<see cref="ArrowKind"/>) : le laser
  /// rebondit, l'eclair vire, la plume ne retombe pas, la foreuse traverse un mur. Et les
  /// bombes : l'esquive ne protege PAS d'une explosion. La seule parade est d'etre a plus
  /// de trente-cinq pixels, ou derriere un mur, quand la meche arrive au bout.
  /// </summary>
  internal static class Reflex
  {
    /// <summary>Images rejouees : une esquive entiere (vingt, vingt-cinq tenue) et un peu plus.</summary>
    public const int Horizon = 30;

    /// <summary>Avec une bombe dont la meche court, on regarde jusqu'a l'explosion.</summary>
    public const int BlastHorizon = 56;

    /// <summary>On reagit quand la fleche touche dans ce delai : une esquive lancee couvre vingt images.</summary>
    public const int React = 14;

    public const string Family = "reflexe";

    /// <summary>Marge autour de l'archer : une fleche qui frole est comptee comme une touche.</summary>
    private const float HurtMargin = 2.5f;

    /// <summary>La boite d'esquive du jeu (12 x 16, centree) plus la demi-fleche.</summary>
    private const float CatchHalfWidth = 7f;
    private const float CatchHalfHeight = 9f;

    /// <summary>Ce qu'une suite d'appuis donne contre ce qui menace.</summary>
    public struct Verdict
    {
      /// <summary>Touche par une fleche hors esquive.</summary>
      public bool Hit;

      /// <summary>L'image de la touche, ou l'horizon.</summary>
      public int HitFrame;

      /// <summary>Fleches rattrapees en esquive.</summary>
      public int Caught;

      /// <summary>Mort autrement : boule a pointes, lave, ronces, ecrasement - ou explosion.</summary>
      public bool Dead;
      public int DeadFrame;
      public bool Blasted;

      /// <summary>Mort ECRASE : un adversaire nous est tombe dessus (ou l'on a saute sous lui).</summary>
      public bool Stomped;

      /// <summary>Adversaires qu'on ecrase, nous, en leur tombant dessus.</summary>
      public int Stomps;

      /// <summary>A la fin, a portee d'une fleche a declenchement qu'un adversaire peut faire sauter.</summary>
      public bool Exposed;

      /// <summary>Pose a la fin : au sol ou suspendu, hors esquive.</summary>
      public bool Settled;

      public ArcherState End;

      public bool Lost => Hit || Dead;
    }

    private struct Threat
    {
      public Flight Flight;

      /// <summary>Elle ne peut pas nous toucher en vol (la notre) - mais son explosion, si.</summary>
      public bool Spares;

      /// <summary>Armee par un adversaire : il la fera sauter quand il voudra.</summary>
      public bool Remote;

      public bool Gone;
    }

    /// <summary>
    /// Une nappe qui avance a moins de cette distance (marge comprise) : elle peut nous
    /// atteindre dans l'horizon. Le miasma avance d'un tiers de pixel par image au plus.
    /// </summary>
    private const float FloodReach = 30f;

    /// <summary>Les gestes de sauvegarde, essayes tous a chaque alerte.</summary>
    public static readonly List<Move> Moves = Build();

    /// <summary>
    /// Quelque chose peut nous atteindre : une fleche, une explosion, une boule a pointes,
    /// un adversaire qui peut nous tomber dessus, le miasma qui se referme sur nous.
    /// </summary>
    public static bool Threatened(WorldSnapshot world, ArcherState me)
    {
      if (world.Balls > 0 || RivalNear(world, me) || world.FloodNear(me.X, me.Y, FloodReach))
      {
        return true;
      }

      foreach (ThreatArrow arrow in world.Arrows)
      {
        if ((arrow.Dangerous && !arrow.Harmless) || arrow.Fuse >= 0f || (arrow.Armed && !arrow.Ours))
        {
          return true;
        }
      }

      return false;
    }

    /// <summary>
    /// Ecart de hauteur qui fait un ecrasement, comme Player.PlayerOnPlayer : au contact,
    /// celui dont le haut etait au moins dix pixels plus haut l'emporte.
    /// </summary>
    private const float StompGap = 10f;

    /// <summary>Un adversaire assez pres pour nous tomber dessus dans l'horizon.</summary>
    private const float RivalReachX = 70f;
    private const float RivalReachUp = 110f;
    private const float RivalReachDown = 30f;

    private static bool RivalNear(WorldSnapshot world, ArcherState me)
    {
      foreach (ArcherState rival in world.Rivals)
      {
        float dx = Math.Abs(world.DiffX(me.X, rival.X));
        float dy = world.DiffY(me.Y, rival.Y);

        if (dx <= RivalReachX && dy >= -RivalReachUp && dy <= RivalReachDown)
        {
          return true;
        }
      }

      return false;
    }

    private static float TopOf(ArcherState s)
    {
      return s.Y + (s.Ducking || s.Sliding ? ArcherPhysics.DuckTop : ArcherPhysics.BoxTop);
    }

    /// <summary>
    /// Le contact de deux archers, tel que le jeu le tranche (Player.PlayerOnPlayer) :
    /// +1 si l'on ecrase l'autre, -1 s'il nous ecrase, 0 sinon (pas de contact, ou simple
    /// rebond de cote). Le jeu compare les hauts a l'image d'avant, soit Top - Speed.Y, et
    /// celui du dessus gagne s'il ne monte pas - ou si celui du dessous monte. Sauter sous
    /// un adversaire, c'est donc mourir, qu'il tombe ou non.
    ///
    /// La boite de l'adversaire est elargie avec le temps : on prolonge sa trajectoire
    /// sans connaitre ses appuis, et un humain corrige sa chute vers sa cible.
    /// </summary>
    private static int Contact(WorldSnapshot world, ArcherState me, ArcherState rival, int frame)
    {
      float margin = 1f + Math.Min(6f, frame * 0.25f);

      if (Math.Abs(world.DiffX(me.X, rival.X)) >= 2f * ArcherPhysics.BoxRight + margin)
      {
        return 0;
      }

      float myTop = TopOf(me);
      float itsTop = TopOf(rival);
      float myBottom = me.Y + ArcherPhysics.BoxBottom;
      float itsBottom = rival.Y + ArcherPhysics.BoxBottom;
      float dy = world.DiffY(myTop, itsTop);

      if (dy >= myBottom - myTop + margin || -dy >= itsBottom - itsTop + margin)
      {
        return 0;
      }

      float gap = world.DiffY(myTop - me.SpeedY, itsTop - rival.SpeedY);

      if (gap <= -StompGap && (rival.SpeedY >= 0f || me.SpeedY < 0f))
      {
        return -1;
      }

      if (gap >= StompGap && (me.SpeedY >= 0f || rival.SpeedY < 0f))
      {
        return 1;
      }

      return 0;
    }

    /// <summary>La simulation d'une fleche de la photo.</summary>
    public static Flight FlightOf(ThreatArrow arrow)
    {
      ArrowKind kind = ArrowKind.Of(arrow.Type);
      float length = arrow.Speed.Length();

      return new Flight
      {
        X = arrow.Position.X,
        Y = arrow.Position.Y,
        VX = arrow.Speed.X,
        VY = arrow.Speed.Y,
        Kind = kind,
        Straight = arrow.Straight,
        Seek = arrow.Seek,
        Bounces = Math.Max(0, kind.Bounces - arrow.Bounced),
        Drilled = arrow.Drilled,
        Flying = arrow.Flying,
        Fuse = arrow.Fuse,
        DirX = length > 0.01f ? arrow.Speed.X / length : 1f,
        DirY = length > 0.01f ? arrow.Speed.Y / length : 0f,
      };
    }

    /// <summary>
    /// Joue ces appuis depuis cet etat, contre ce qui menace sur la photo.
    /// </summary>
    /// <param name="script">
    /// Longueur de la partie ecrite de la figure : une fois celle-ci jouee et l'archer
    /// pose, il s'arrete - en vrai il choisira alors une autre figure. Sans cela, la
    /// simulation tenait la direction de la chute trente images de trop et voyait l'archer
    /// courir dans la lave.
    /// </param>
    /// <param name="shielded">
    /// Avec un bouclier, l'esquive ne rattrape pas : la fleche casse le bouclier. Tout
    /// contact compte alors comme une touche.
    /// </param>
    public static Verdict Play(ArcherState start, Func<int, ArcherInput> at, int script, WorldSnapshot world,
        float dt, bool shielded)
    {
      var threats = new List<Threat>(world.Arrows.Count);
      int horizon = Horizon;

      foreach (ThreatArrow arrow in world.Arrows)
      {
        bool flies = arrow.Dangerous && !arrow.Harmless;
        bool fused = arrow.Fuse >= 0f;
        bool remote = arrow.Armed && !arrow.Ours;

        if (!flies && !fused && !remote)
        {
          continue;
        }

        threats.Add(new Threat
        {
          Flight = FlightOf(arrow),
          Spares = !flies,
          Remote = remote,
        });

        if (fused)
        {
          horizon = Math.Max(horizon, Math.Min(BlastHorizon, (int)arrow.Fuse + 3));
        }
      }

      var verdict = new Verdict { HitFrame = horizon, DeadFrame = horizon };
      ArcherState s = start;
      s.Escaping = world.IsDeadly(start.X, start.Y, start.Time);

      var boxes = new Box[1];
      bool settled = false;

      // Les adversaires proches, prolonges sans appui : ils tombent, glissent, s'arretent.
      var rivals = new List<ArcherState>(world.Rivals.Count);

      foreach (ArcherState rival in world.Rivals)
      {
        if (Math.Abs(world.DiffX(start.X, rival.X)) <= RivalReachX + 20f)
        {
          rivals.Add(rival);
        }
      }

      var stomped = new bool[rivals.Count];

      for (int f = 0; f < horizon; f++)
      {
        if (!settled && f >= script && Landing.Settled(s))
        {
          settled = true;
        }

        s = ArcherPhysics.Step(s, settled ? default : at(f), world, dt);

        if (s.Dead)
        {
          verdict.Dead = true;
          verdict.DeadFrame = f;
          verdict.End = s;
          return verdict;
        }

        for (int r = 0; r < rivals.Count; r++)
        {
          if (stomped[r])
          {
            continue;
          }

          ArcherState rival = ArcherPhysics.Step(rivals[r], default, world, dt);
          rivals[r] = rival;

          int contact = Contact(world, s, rival, f);

          if (contact < 0 && !shielded)
          {
            verdict.Dead = true;
            verdict.Stomped = true;
            verdict.DeadFrame = f;
            verdict.End = s;
            return verdict;
          }

          if (contact > 0)
          {
            stomped[r] = true;
            verdict.Stomps++;
          }
        }

        bool catching = s.Dodging && !shielded;
        boxes[0] = BoxOf(s, catching);

        for (int i = 0; i < threats.Count; i++)
        {
          Threat t = threats[i];

          if (t.Gone)
          {
            continue;
          }

          if (t.Flight.Flying)
          {
            int touched = ArrowSim.Step(ref t.Flight, world, dt, s.Time, boxes, t.Spares ? 0 : 1, t.Spares ? -1 : 0);

            if (touched >= 0)
            {
              if (catching)
              {
                // Attrapee : elle sort du jeu - une bombe attrapee est desamorcee - et
                // l'archer reste fige dix images.
                t.Gone = true;
                threats[i] = t;
                s.CatchFreeze = ArcherPhysics.CatchFreezeFrames;
                verdict.Caught++;
                continue;
              }

              verdict.Hit = true;
              verdict.HitFrame = f;
              verdict.End = s;
              return verdict;
            }
          }

          if (t.Flight.Fuse >= 0f)
          {
            t.Flight.Fuse -= dt;

            if (t.Flight.Fuse <= 0f)
            {
              if (ArrowSim.BlastKills(world, t.Flight, s.X, s.Y, s.Time))
              {
                verdict.Dead = true;
                verdict.Blasted = true;
                verdict.DeadFrame = f;
                verdict.End = s;
                return verdict;
              }

              t.Gone = true;
            }
          }

          threats[i] = t;
        }
      }

      foreach (Threat t in threats)
      {
        if (!t.Gone && t.Remote && !t.Flight.Flying && ArrowSim.BlastKills(world, t.Flight, s.X, s.Y, s.Time))
        {
          verdict.Exposed = true;
        }
      }

      verdict.Settled = Landing.Settled(s);
      verdict.End = s;
      return verdict;
    }

    private static Box BoxOf(ArcherState s, bool catching)
    {
      if (catching)
      {
        return new Box
        {
          X = s.X,
          Y = s.Y,
          HalfWidth = CatchHalfWidth,
          Top = -CatchHalfHeight,
          Bottom = CatchHalfHeight,
          SeekDown = s.Ducking ? 5f : 0f,
        };
      }

      return new Box
      {
        X = s.X,
        Y = s.Y,
        HalfWidth = ArcherPhysics.BoxRight + HurtMargin,
        Top = (s.Ducking || s.Sliding ? ArcherPhysics.DuckTop : ArcherPhysics.BoxTop) - HurtMargin,
        Bottom = ArcherPhysics.BoxBottom + HurtMargin,
        SeekDown = s.Ducking ? 5f : 0f,
      };
    }

    /// <summary>
    /// Ce qu'un geste vaut : vivant d'abord, puis les fleches rattrapees, hors de portee
    /// d'une fleche a declenchement, pose - et, a egalite, garder son esquive pour la
    /// fleche suivante.
    /// </summary>
    public static float Score(Verdict verdict, Move move)
    {
      if (verdict.Lost)
      {
        // Perdu quoi qu'on fasse : le plus tard possible, il reste une chance.
        return -1000f + (verdict.Hit ? verdict.HitFrame : verdict.DeadFrame);
      }

      // Ecraser un adversaire le tue : rien ne vaut mieux.
      float score = 50f * verdict.Caught + 80f * verdict.Stomps;

      if (verdict.Exposed)
      {
        score -= 30f;
      }

      if (verdict.Settled)
      {
        score += 10f;
      }

      if (move == null || !move.UsesDodge)
      {
        score += 4f;
      }

      return score;
    }

    private static List<Move> Build()
    {
      var moves = new List<Move>();

      // Esquiver, dans les huit directions et sur place (elle part alors devant soi),
      // lachee ou tenue : tenue, elle dure cinq images de plus.
      for (int y = -1; y <= 1; y++)
      {
        for (int x = -1; x <= 1; x++)
        {
          int dx = x;
          int dy = y;

          foreach (bool hold in new[] { false, true })
          {
            moves.Add(Make($"esquive {Name(dx, dy)}{(hold ? " tenue" : "")}", 26,
                f => new ArcherInput
                {
                  MoveX = f == 0 ? dx : 0,
                  MoveY = f == 0 ? dy : 0,
                  Dodge = f == 0,
                  DodgeHold = hold,
                },
                default));
          }

          // Esquiver et continuer a courir : pour sortir du rayon d'une bombe.
          if (dx != 0)
          {
            moves.Add(Make($"esquive {Name(dx, dy)} puis course", 50,
                f => new ArcherInput
                {
                  MoveX = dx,
                  MoveY = f == 0 ? dy : 0,
                  Dodge = f == 0,
                },
                new ArcherInput { MoveX = dx }));
          }
        }
      }

      // Se baisser : la boite passe de quatorze pixels a six, une fleche a hauteur de
      // tete passe au-dessus.
      moves.Add(Make("se baisser", 16, f => new ArcherInput { MoveY = 1 }, default));

      // Sauter par-dessus.
      foreach (int h in new[] { 4, 14 })
      {
        foreach (int air in new[] { -1, 0, 1 })
        {
          int side = air;

          moves.Add(Make($"saut h{h} {Name(side, 0)}", h,
              f => new ArcherInput { MoveX = side, Jump = true },
              new ArcherInput { MoveX = side }));
        }
      }

      // Un pas de cote, une vraie fuite, ou s'arreter net quand c'est la figure en cours
      // qui menait au danger.
      foreach (int side in new[] { -1, 1 })
      {
        int d = side;

        foreach (int n in new[] { 14, 45 })
        {
          moves.Add(Make($"{(n > 20 ? "fuite" : "pas")} {Name(d, 0)}", n,
              f => new ArcherInput { MoveX = d }, default));
        }
      }

      moves.Add(Make("arret", 10, f => default, default));

      return moves;
    }

    private static Move Make(string label, int length, Func<int, ArcherInput> at, ArcherInput tail)
    {
      var script = new ArcherInput[length];

      for (int f = 0; f < length; f++)
      {
        script[f] = at(f);
      }

      return new Move
      {
        Family = Family,
        Label = label,
        Script = script,
        Tail = tail,
      };
    }

    private static string Name(int x, int y)
    {
      string h = x < 0 ? "gauche" : (x > 0 ? "droite" : "");
      string v = y < 0 ? "haut" : (y > 0 ? "bas" : "");

      if (h.Length == 0 && v.Length == 0)
      {
        return "sur place";
      }

      return h.Length > 0 && v.Length > 0 ? $"{v}-{h}" : h + v;
    }
  }
}
