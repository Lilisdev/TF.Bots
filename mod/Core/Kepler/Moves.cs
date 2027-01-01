// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/Moves.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// Une figure CONCRETE : un modele, un sens, des reglages - et ses appuis.
  ///
  /// Deux parties. Le <see cref="Script"/> est ce qui est ecrit image par image : le
  /// saut tenu tant d'images, l'esquive a telle image. La <see cref="Tail"/> est ce qu'on
  /// tient ENSUITE jusqu'a se poser : la direction dans laquelle on pilote la chute. Une
  /// figure ne dit donc jamais ou elle arrive - c'est la simulation qui le dit, depuis
  /// l'etat reel.
  /// </summary>
  internal sealed class Move
  {
    /// <summary>La famille : ce qui se compare d'un essai a l'autre.</summary>
    public string Family;

    /// <summary>Les reglages, lisibles : "h14 air+ droite".</summary>
    public string Label;

    public int Direction;

    public ArcherInput[] Script;

    public ArcherInput Tail;

    /// <summary>Ne se joue que depuis un rebord (vrai), ou que hors rebord (faux).</summary>
    public bool FromLedge;

    /// <summary>Ne compte que si la simulation a vraiment fait un saut mural.</summary>
    public bool NeedsWall;

    /// <summary>Ne se joue qu'avec des ailes : sans elles, ce n'est qu'un saut de plus.</summary>
    public bool NeedsWings;

    public ArcherInput At(int frame)
    {
      return frame < Script.Length ? Script[frame] : Tail;
    }

    /// <summary>
    /// La figure appuie-t-elle sur l'esquive ? Elle ne se joue alors qu'esquive
    /// disponible : a la frontiere de la recharge, une image d'incertitude decale
    /// l'annulation d'un hyper, et la pose de trente pixels.
    /// </summary>
    public bool UsesDodge => Array.Exists(Script, i => i.Dodge);

    public override string ToString()
    {
      return $"{Family} {Label}";
    }
  }

  /// <summary>
  /// Les MODELES de figures, et toutes leurs variantes.
  ///
  /// **C'est la bibliotheque de Jimmy, reecrite en modeles.** Jimmy avait dix-huit
  /// "sauts par-dessus un trou", de deux a neuf cases, chacun mesure a la main, depart
  /// arrete ; ici c'est UN modele - tenir le saut tant d'images, piloter la chute dans tel
  /// sens - dont chaque reglage est une variante. Ou elle atterrit, et en combien
  /// d'images, n'est ecrit nulle part : la simulation le calcule depuis l'etat reel,
  /// vitesse comprise. Arriver en courant ou arrete ne donne plus la meme case, et c'est
  /// tout le propos.
  ///
  /// La correspondance avec Jimmy :
  ///
  /// | Jimmy                                  | Kepler                          |
  /// |----------------------------------------|---------------------------------|
  /// | runleft/rightm8, m12, m16              | course, n images                |
  /// | jumpleft/rightholem2 .. m9, jumpup     | saut, tenu h images, pilote     |
  /// | jumpleft/rightsurblocm1m1 .. m9        | saut (vers un bloc plus haut)   |
  /// | jumpholem7m0doubledash, m8/m9dash      | saut-esquive                    |
  /// | dashleft/right/up, dashleft/rightup    | esquive                         |
  /// | hyperjumpleft/rightm21, m29            | hyper, avec saut                |
  /// | duckdashleftm1 / rightp1               | glissade                        |
  /// | walljumpleftm3 / rightp3               | saut-mural                      |
  /// | jumpup11, jumpup14                     | escalade                        |
  /// | ledgegrableft/rightout                 | rebord                          |
  ///
  /// Les reglages sont volontairement GROS : ils servent a couvrir l'espace, la
  /// simulation affinera. Deux cents variantes, pas deux mille : chacune sera rejouee
  /// depuis chaque case debout du niveau a l'etape suivante.
  /// </summary>
  internal static class Moves
  {
    /// <summary>Au-dela, une figure qui ne s'est pas posee est jugee perdue.</summary>
    public const int MaxFrames = 150;

    public static readonly string[] Families =
    [
      "course", "saut", "saut-esquive", "esquive", "hyper", "glissade",
      "saut-mural", "escalade", "rebord", "vol",
    ];

    public static readonly List<Move> All = Build();

    private static readonly Dictionary<Move, int> indexes = Index();

    /// <summary>La place d'une figure dans <see cref="All"/>, ou -1.</summary>
    public static int IndexOf(Move move)
    {
      return move != null && indexes.TryGetValue(move, out int i) ? i : -1;
    }

    private static Dictionary<Move, int> Index()
    {
      var map = new Dictionary<Move, int>(All.Count);

      for (int i = 0; i < All.Count; i++)
      {
        map[All[i]] = i;
      }

      return map;
    }

    private static List<Move> Build()
    {
      var moves = new List<Move>();

      foreach (int d in new[] { 1, -1 })
      {
        Run(moves, d);
        Jumps(moves, d);
        JumpDodges(moves, d);
        Dodges(moves, d);
        Hypers(moves, d, false);
        Hypers(moves, d, true);
        WallJumps(moves, d);
        Climbs(moves, d);
        Ledges(moves, d);
        Flights(moves, d);
      }

      return moves;
    }

    /// <summary>Courir n images, puis se laisser tomber si le sol manque.</summary>
    private static void Run(List<Move> moves, int d)
    {
      foreach (int n in new[] { 4, 8, 12, 16, 24, 32, 40 })
      {
        foreach (int air in new[] { d, 0 })
        {
          moves.Add(Make("course", $"n{n} {Air(air, d)}", d, n,
              f => new ArcherInput { MoveX = d },
              new ArcherInput { MoveX = air }));
        }
      }
    }

    /// <summary>Sauter en tenant h images, en pilotant la chute : avant, neutre, arriere.</summary>
    private static void Jumps(List<Move> moves, int d)
    {
      foreach (int h in new[] { 1, 4, 8, 14, 22, 30 })
      {
        foreach (int air in new[] { d, 0, -d })
        {
          // Le saut vertical ne depend pas du sens : une seule fois.
          if (air == 0 && d < 0)
          {
            continue;
          }

          moves.Add(Make("saut", $"h{h} {Air(air, d)}", d, h,
              f => new ArcherInput { MoveX = air, Jump = true },
              new ArcherInput { MoveX = air }));
        }
      }
    }

    /// <summary>Sauter, puis esquiver en l'air a l'image k, dans une des quatre directions utiles.</summary>
    private static void JumpDodges(List<Move> moves, int d)
    {
      var dashes = new (int x, int y, string name)[]
      {
        (d, 0, "cote"), (0, -1, "haut"), (d, -1, "diag-haut"), (d, 1, "diag-bas"),
      };

      foreach (int h in new[] { 4, 12 })
      {
        foreach (int k in new[] { 6, 12 })
        {
          foreach (var dash in dashes)
          {
            foreach (int air in new[] { d, 0 })
            {
              if (dash.x == 0 && air == 0 && d < 0)
              {
                continue;
              }

              int hold = Math.Min(h, k);

              moves.Add(Make("saut-esquive", $"h{h} k{k} {dash.name} {Air(air, d)}", d, k + 1,
                  f => f < k
                      ? new ArcherInput { MoveX = air, Jump = f < hold }
                      : new ArcherInput { MoveX = dash.x, MoveY = dash.y, Dodge = true },
                  new ArcherInput { MoveX = air }));
            }
          }
        }
      }
    }

    /// <summary>Esquiver depuis le sol : de cote, en diagonale haute, vers le haut ; tenue ou non.</summary>
    private static void Dodges(List<Move> moves, int d)
    {
      var dashes = new (int x, int y, string name)[] { (d, 0, "cote"), (d, -1, "diag-haut"), (0, -1, "haut") };

      foreach (var dash in dashes)
      {
        foreach (bool hold in new[] { false, true })
        {
          foreach (int air in new[] { d, 0 })
          {
            if (dash.x == 0 && air == 0 && d < 0)
            {
              continue;
            }

            moves.Add(Make("esquive", $"{dash.name}{(hold ? " tenue" : "")} {Air(air, d)}", d, 26,
                f => new ArcherInput
                {
                  MoveX = f == 0 ? dash.x : air,
                  MoveY = f == 0 ? dash.y : 0,
                  Dodge = f == 0,
                  DodgeHold = hold,
                },
                new ArcherInput { MoveX = air }));
          }
        }
      }
    }

    /// <summary>
    /// L'hyper : esquiver, annuler c images plus tard, et sauter aussitot - ou non. Avec
    /// <paramref name="slide"/>, l'esquive part en diagonale vers le sol : la glissade.
    /// </summary>
    private static void Hypers(List<Move> moves, int d, bool slide)
    {
      foreach (int c in new[] { 1, 2 })
      {
        foreach (int h in new[] { 0, 8, 20 })
        {
          moves.Add(Make(slide ? "glissade" : "hyper", $"c{c} {(h == 0 ? "sans saut" : $"saut h{h}")}",
              d, c + 1 + h,
              f => new ArcherInput
              {
                MoveX = d,
                MoveY = slide && f == 0 ? 1 : 0,
                Dodge = f == 0 || f == c,

                // Le saut APRES l'annulation, jamais pendant : pendant l'esquive il
                // bride l'elan a 1,8.
                Jump = h > 0 && f > c && f <= c + h,
              },
              new ArcherInput { MoveX = d }));
        }
      }
    }

    /// <summary>
    /// Sauter vers un mur, puis rappuyer a l'image k : si le mur est la, c'est un saut
    /// mural. La simulation le verifie - sans mur, la variante ne compte pas.
    /// </summary>
    private static void WallJumps(List<Move> moves, int d)
    {
      foreach (int h in new[] { 10, 20 })
      {
        foreach (int k in new[] { 8, 12, 16, 22 })
        {
          foreach (int air in new[] { -d, 0 })
          {
            int first = Math.Min(h, k - 1);

            // **On REAPPUIE toutes les trois images au lieu de tenir.** Le jeu ne garde un
            // appui que six images, et sa duree d'image varie (0,2 a 1,0) : arrive au mur,
            // l'appui etait parfois encore vivant pour le jeu et deja mort pour la
            // simulation, ou l'inverse - quatre-vingts pixels d'ecart. Un appui frais tous
            // les trois images rend la figure insensible a ce hasard.
            Move move = Make("saut-mural", $"h{h} k{k} {Air(air, d)}", d, k + 14,
                f => f < k
                    ? new ArcherInput { MoveX = d, Jump = f < first }
                    : new ArcherInput { MoveX = air, Jump = (f - k) % 3 != 2 },
                new ArcherInput { MoveX = air });

            move.NeedsWall = true;
            moves.Add(move);
          }
        }
      }
    }

    /// <summary>
    /// L'escalade : sauter, esquiver vers le haut, annuler aussitot, recommencer des que
    /// l'esquive revient - un ou deux cycles.
    /// </summary>
    private static void Climbs(List<Move> moves, int d)
    {
      const int fire = 4;

      // **Deux images de marge, pas une.** La recharge de l'esquive s'acheve selon le pas de
      // temps reel du jeu : en tirant pile a l'echeance, l'esquive partait parfois une image
      // plus tard, et c'est alors l'ANNULATION qui la declenchait - elle partait de cote au
      // lieu de monter.
      const int period = ArcherPhysics.DodgeCooldownFrames + 2;

      foreach (int cycles in new[] { 1, 2 })
      {
        foreach (int side in new[] { 0, d })
        {
          if (side == 0 && d < 0)
          {
            continue;
          }

          int length = fire + (cycles - 1) * period + 2;

          moves.Add(Make("escalade", $"x{cycles} {(side == 0 ? "vertical" : "biais")}", d, length,
              f =>
              {
                int since = f - fire;
                bool fires = since >= 0 && since % period == 0 && since / period < cycles;
                bool cancels = since >= 1 && (since - 1) % period == 0 && (since - 1) / period < cycles;

                return new ArcherInput
                {
                  MoveX = side,
                  MoveY = fires ? -1 : 0,
                  Jump = f < fire,
                  Dodge = fires || cancels,
                };
              },
              new ArcherInput { MoveX = side }));
        }
      }
    }

    /// <summary>
    /// Depuis un rebord : sauter (vers le mur pour se hisser, ou en s'en eloignant), ou
    /// lacher prise. Ne se joue que suspendu.
    /// </summary>
    private static void Ledges(List<Move> moves, int d)
    {
      foreach (int h in new[] { 4, 14 })
      {
        foreach (int air in new[] { d, 0, -d })
        {
          if (air == 0 && d < 0)
          {
            continue;
          }

          Move jump = Make("rebord", $"saut h{h} {Air(air, d)}", d, h,
              f => new ArcherInput { MoveX = air, Jump = true },
              new ArcherInput { MoveX = air });

          jump.FromLedge = true;
          moves.Add(jump);
        }
      }

      foreach (int air in new[] { -d, 0 })
      {
        if (air == 0 && d < 0)
        {
          continue;
        }

        Move drop = Make("rebord", $"lacher {Air(air, d)}", d, 4,
            f => new ArcherInput { MoveX = air, MoveY = 1 },
            new ArcherInput { MoveX = air });

        drop.FromLedge = true;
        moves.Add(drop);
      }
    }

    /// <summary>
    /// Avec des ailes : battre n fois, toutes les p images - le saut relache une image entre
    /// deux battements, tenu sinon pour planer -, puis planer jusqu'a se poser.
    /// </summary>
    private static void Flights(List<Move> moves, int d)
    {
      foreach (int p in new[] { 10, 18 })
      {
        foreach (int n in new[] { 2, 4, 6 })
        {
          foreach (int air in new[] { d, 0 })
          {
            if (air == 0 && d < 0)
            {
              continue;
            }

            Move flight = Make("vol", $"x{n} tous les {p} {Air(air, d)}", d, n * p,
                f => new ArcherInput { MoveX = air, Jump = f % p != p - 1 },
                new ArcherInput { MoveX = air, Jump = true });

            flight.NeedsWings = true;
            moves.Add(flight);
          }
        }
      }
    }

    private static Move Make(string family, string label, int d, int length,
        Func<int, ArcherInput> at, ArcherInput tail)
    {
      var script = new ArcherInput[Math.Max(1, length)];

      for (int f = 0; f < script.Length; f++)
      {
        script[f] = at(f);
      }

      return new Move
      {
        Family = family,
        Label = $"{label} {(d > 0 ? "droite" : "gauche")}",
        Direction = d,
        Script = script,
        Tail = tail,
      };
    }

    /// <summary>Le pilotage de la chute, relatif au sens : avant, neutre ou arriere.</summary>
    private static string Air(int air, int d)
    {
      return air == 0 ? "air0" : (air == d ? "air+" : "air-");
    }
  }
}
