// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/Navigator.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// Aller jusqu'a une cible, le graphe servant de CARTE DES DISTANCES.
  ///
  /// C'est l'epreuve de l'etape 3 : un graphe juste mene la ou il promet, dans le temps
  /// qu'il promet.
  ///
  /// **Premiere version, abandonnee** : suivre le chemin du graphe arete par arete. Les
  /// poses etaient justes a 96 %, et pourtant chaque cible prenait deux fois le temps
  /// prevu, avec cinq figures corrigees et deux aretes coupees en moyenne. Le graphe est
  /// calcule depuis des etats TYPES - milieu de case, vitesse ronde - et depuis l'etat reel
  /// l'arete prevue n'existe souvent plus.
  ///
  /// **Maintenant**, a chaque pose : toutes les figures sont rejouees depuis l'etat REEL,
  /// et l'on garde celle qui minimise ses images PLUS la distance qui reste, par le graphe,
  /// depuis la ou elle pose. Le graphe ne dit plus quoi jouer ; il dit combien il reste.
  /// </summary>
  internal sealed class Navigator
  {
    /// <summary>Une cible plus proche ne dit rien du graphe.</summary>
    private const float MIN_TARGET = 60f;

    /// <summary>Un bilan toutes les dix cibles.</summary>
    private const int REPORT = 10;

    public MoveGraph Graph;
    public int Owner;

    /// <summary>Les figures dementies par le jeu, qu'on ne propose plus d'ici.</summary>
    public Bans Bans;

    /// <summary>Carquois vide : la cible devient une fleche a terre.</summary>
    public bool Scavenge;

    /// <summary>Un coeur laisse au jeu, et au graphe qui se construit peut-etre en meme temps.</summary>
    private static readonly ParallelOptions parallel = new ParallelOptions
    {
      MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1),
    };

    /// <summary>Mode leger : la moitie des coeurs, pour le rare choix parmi toutes les figures.</summary>
    private static readonly ParallelOptions lightParallel = new ParallelOptions
    {
      MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2),
    };

    /// <summary>Le mode leger : voir <see cref="Shortlist"/>.</summary>
    public bool Light;

    private readonly Random random;

    /// <summary>L'adversaire s'est eloigne d'autant de l'endroit vise : on revise la cible.</summary>
    private const float RETARGET = 30f;

    /// <summary>Assez pres de l'adversaire : on cesse de courir apres.</summary>
    private const float CLOSE = 24f;

    private bool chasing;
    private Vector2 chaseAt;

    /// <summary>Recharge d'esquive assez courte pour l'attendre sur place.</summary>
    private const float WAIT_COOLDOWN = 8f;

    /// <summary>Vrai quand le dernier Next a choisi d'ATTENDRE l'esquive : l'agent reste immobile.</summary>
    public bool Waiting { get; private set; }

    /// <summary>Les endroits deja visites pour la cible en cours : un detour n'y retourne pas.</summary>
    private readonly System.Collections.Generic.HashSet<int> visited = new System.Collections.Generic.HashSet<int>();
    private int detours;
    private int waits;

    private int target = -1;
    private float[] costTo;
    private float planned;
    private int spent;
    private int legs;

    private int targets;
    private int reached;
    private float ratioSum;
    private int deadEnds;
    private int retargets;
    private double decisionMs;
    private double decisionMax;
    private int decisions;

    public Navigator(int seed)
    {
      random = new Random(seed);
    }

    public void Reset()
    {
      Graph = null;
      target = -1;
      costTo = null;
    }

    /// <summary>Une image de plus vers la cible. A chaque image, qu'on navigue ou non.</summary>
    public void Tick()
    {
      if (target >= 0)
      {
        spent++;
      }
    }

    /// <summary>
    /// La figure a jouer depuis cet etat pose, ou null si le graphe ne sait pas quoi
    /// faire d'ici - l'agent retombe alors sur l'entrainement.
    /// </summary>
    public Move Next(ArcherState state, IWorld world, float dt, out Outcome plan)
    {
      plan = default;

      if (Graph == null)
      {
        return null;
      }

      int here = Graph.Find(state);
      bool hunt = Prey(world, state, out Vector2 prey);

      // **La cible, c'est l'adversaire.** Il bouge : des qu'il s'est assez eloigne de
      // l'endroit vise, on revise. Sans adversaire (tous morts, entre deux manches), on
      // reprend les cibles au hasard, qui servaient a mesurer le graphe.
      if (target >= 0 && Graph.SameSpot(state, target))
      {
        Finish(true);
      }
      else if (target >= 0 && chasing && (!hunt || Apart(world, prey, (chaseAt.X, chaseAt.Y)) > RETARGET))
      {
        // Suivre quelqu'un qui bouge, ce n'est pas echouer : on revise, on ne renonce pas.
        Retarget(hunt ? "l'adversaire a bouge" : "plus d'adversaire");
      }
      else if (target >= 0 && spent > planned * 3f + 300f)
      {
        Finish(false);
      }
      else if (target >= 0 && Flooded(world, Graph.Nodes[target].X, Graph.Nodes[target].Y, FLOOD_SOON))
      {
        Retarget("le miasma arrive dessus");
      }

      // Le miasma - ou la lave qui monte - arrive ici : on n'attend pas sur place, quoi
      // qu'on attende. C'est la qu'il prenait Kepler, immobile en position de tir.
      bool flooding = Flooded(world, state.X, state.Y, FLOOD_WAIT);

      // Colle a l'adversaire : on ne court plus apres, on tire. Mais une fleche a terre, il
      // faut aller la TOUCHER : on ne s'arrete pas a vingt-quatre pixels d'elle. Et jamais
      // SOUS lui : c'est la place ou l'on se fait ecraser.
      if (hunt && !Scavenge && !flooding && Apart(world, prey, (state.X, state.Y)) <= CLOSE && !Under(world, state, prey))
      {
        Waiting = true;
        return null;
      }

      // Deja en position de tir : on ne s'approche pas davantage, on laisse partir la
      // fleche. C'est ce qui manquait - Kepler courait jusqu'a vingt-quatre pixels de sa
      // cible et ne tirait qu'a bout portant.
      if (hunt && !Scavenge && !flooding && world is WorldSnapshot view && FiringSpot(view, state.X, state.Y, prey))
      {
        if (target >= 0)
        {
          Finish(true, "en position de tir");
        }

        Waiting = true;
        return null;
      }

      if (target < 0 && (here < 0 || !Pick(here, hunt, prey, world as WorldSnapshot, state)))
      {
        return null;
      }

      var clock = Stopwatch.StartNew();

      // Mode leger : d'abord les seules figures que le graphe donne comme les meilleures
      // d'ici ; toutes, seulement si aucune ne mene nulle part.
      Move detour = null;
      Move best = Light && here >= 0 ? Choose(state, world, dt, here, Shortlist(here), out detour) : null;

      if (best == null && detour == null)
      {
        best = Choose(state, world, dt, here, null, out detour);
      }

      double ms = clock.Elapsed.TotalMilliseconds;
      decisionMs += ms;
      decisionMax = Math.Max(decisionMax, ms);
      decisions++;

      Waiting = false;

      if (best == null && !flooding && state.DodgeCooldown > 0f && state.DodgeCooldown <= WAIT_COOLDOWN && !state.Hanging)
      {
        // L'esquive revient dans un instant : on l'attend plutot que de faire un detour.
        waits++;
        Waiting = true;
        return null;
      }

      best ??= detour;

      if (best == null)
      {
        // Plus rien ne mene nulle part de connu : cible abandonnee, l'entrainement reprend
        // la main le temps de retomber sur le graphe.
        deadEnds++;
        Finish(false);
        return null;
      }

      if (best == detour)
      {
        detours++;
      }

      legs++;
      plan = Landing.Simulate(state, best, world, dt, true, MoveGraph.EdgeFrames);
      return best;
    }

    /// <summary>Mode leger : combien de figures on rejoue depuis l'etat reel.</summary>
    private const int LIGHT_CANDIDATES = 12;

    /// <summary>
    /// Les figures que le graphe donne comme les meilleures d'ici : ses aretes, rangees par
    /// images plus distance restante. Elles ont ete calculees depuis un etat TYPE et non
    /// depuis l'etat reel - c'est pourquoi on les rejoue - mais la bonne figure y est
    /// presque toujours. Rejouer les deux cents figures pour en garder une, c'etait
    /// l'essentiel du calcul de Kepler pendant la partie : 14 ms par choix, 186 au pire.
    /// </summary>
    private List<int> Shortlist(int here)
    {
      var ranked = new List<(int Move, float Score)>();
      var seen = new HashSet<Move>();

      foreach (GraphEdge edge in Graph.Out[here])
      {
        float rest = costTo[edge.To];

        if (!float.IsPositiveInfinity(rest) && seen.Add(edge.Move))
        {
          ranked.Add((Moves.IndexOf(edge.Move), edge.Frames + rest));
        }
      }

      ranked.Sort((a, b) => a.Score.CompareTo(b.Score));

      var list = new List<int>(LIGHT_CANDIDATES);

      for (int i = 0; i < ranked.Count && list.Count < LIGHT_CANDIDATES; i++)
      {
        if (ranked[i].Move >= 0)
        {
          list.Add(ranked[i].Move);
        }
      }

      return list;
    }

    /// <summary>
    /// Rejoue des figures depuis l'etat REEL - toutes, ou celles de la liste - et rend la
    /// meilleure qui rapproche de la cible ; a defaut, dans <paramref name="detour"/>, la
    /// meilleure qui mene dans un endroit pas encore visite.
    /// </summary>
    private Move Choose(ArcherState state, IWorld world, float dt, int here, List<int> only, out Move detour)
    {
      // Toutes les figures a la fois, sur plusieurs coeurs : le decor ne fait que se lire.
      // La courte liste du mode leger se joue sur le fil du jeu : une douzaine de figures ne
      // vaut pas de reveiller d'autres coeurs, que le graphe occupe peut-etre deja.
      var outcomes = new Outcome[only != null ? only.Count : Moves.All.Count];
      ArcherState from = state;

      void Run(int i)
      {
        Move move = Moves.All[only != null ? only[i] : i];

        if (Playable(move, from) && (Bans == null || !Bans.Has(move, from, world)))
        {
          outcomes[i] = Landing.Simulate(from, move, world, dt, false, MoveGraph.EdgeFrames);
        }
      }

      if (only != null)
      {
        for (int i = 0; i < outcomes.Length; i++)
        {
          Run(i);
        }
      }
      else
      {
        Parallel.For(0, outcomes.Length, Light ? lightParallel : parallel, Run);
      }

      // **Il faut se RAPPROCHER.** Le graphe juge un endroit d'apres un etat type ; contre
      // un mur, "courir quatre images" reposait au meme endroit, la case passait pour
      // proche de la cible, et Kepler a couru sur place cent vingt fois.
      float hereCost = here >= 0 ? costTo[here] : float.PositiveInfinity;

      if (here >= 0)
      {
        visited.Add(here);
      }

      // Deux choix : la meilleure figure qui RAPPROCHE ; a defaut, la meilleure qui mene
      // ailleurs, dans un endroit pas encore visite pour cette cible - le detour. Sans le
      // detour, une cible sur trois etait abandonnee des qu'aucune figure ne faisait
      // baisser la distance, souvent pendant la recharge de l'esquive.
      Move best = null;
      float bestScore = float.PositiveInfinity;
      detour = null;
      float detourScore = float.PositiveInfinity;

      foreach (Outcome outcome in outcomes)
      {
        if (outcome.Move == null || !outcome.Landed || outcome.Dead
            || Flooded(world, outcome.End.X, outcome.End.Y, outcome.End.Time + FLOOD_AFTER))
        {
          continue;
        }

        float rest;

        if (Graph.SameSpot(outcome.End, target))
        {
          rest = 0f;
        }
        else
        {
          int node = Graph.Find(outcome.End);
          rest = node >= 0 ? costTo[node] : float.PositiveInfinity;

          if (node == here || float.IsPositiveInfinity(rest))
          {
            continue;
          }

          if (rest >= hereCost)
          {
            if (!visited.Contains(node) && outcome.Frames + rest < detourScore)
            {
              detourScore = outcome.Frames + rest;
              detour = outcome.Move;
            }

            continue;
          }
        }

        float score = outcome.Frames + rest;

        if (score < bestScore)
        {
          bestScore = score;
          best = outcome.Move;
        }
      }

      return best;
    }

    /// <summary>On n'attend pas la ou une nappe sera dans ce delai, en images.</summary>
    private const float FLOOD_WAIT = 45f;

    /// <summary>Une cible ou une position de tir que la nappe aura recouverte dans ce delai ne vaut rien.</summary>
    private const float FLOOD_SOON = 90f;

    /// <summary>Une pose doit tenir au moins ce temps apres l'arrivee : on ne se pose pas au ras de la nappe.</summary>
    private const float FLOOD_AFTER = 30f;

    private static bool Flooded(IWorld world, float x, float y, float time)
    {
      return world is WorldSnapshot snapshot && snapshot.Overrun(x, y, time);
    }

    private static bool Playable(Move move, ArcherState state)
    {
      return move.FromLedge == state.Hanging && (!move.NeedsWings || state.Wings)
          && (!move.UsesDodge || state.DodgeCooldown <= 0f);
    }

    /// <summary>
    /// Ce qu'on vise : une fleche a terre quand le carquois est vide, sinon l'adversaire le
    /// plus proche. Un archer sans fleche n'a rien a faire colle a son adversaire.
    /// </summary>
    private bool Prey(IWorld world, ArcherState state, out Vector2 prey)
    {
      prey = Vector2.Zero;

      if (world is not WorldSnapshot snapshot)
      {
        return false;
      }

      var targets = Scavenge && snapshot.LooseArrows.Count > 0 ? snapshot.LooseArrows : snapshot.Enemies;

      if (targets.Count == 0)
      {
        return false;
      }

      float best = float.PositiveInfinity;

      foreach (Vector2 enemy in targets)
      {
        float dx = snapshot.DiffX(state.X, enemy.X);
        float dy = snapshot.DiffY(state.Y, enemy.Y);
        float distance = dx * dx + dy * dy;

        if (distance < best)
        {
          best = distance;
          prey = enemy;
        }
      }

      return true;
    }

    private static float Apart(IWorld world, Vector2 a, (float X, float Y) b)
    {
      if (world is WorldSnapshot snapshot)
      {
        float dx = snapshot.DiffX(a.X, b.X);
        float dy = snapshot.DiffY(a.Y, b.Y);
        return (float)Math.Sqrt(dx * dx + dy * dy);
      }

      return Vector2.Distance(a, new Vector2(b.X, b.Y));
    }

    /// <summary>
    /// La cible : l'endroit du graphe le plus proche de l'adversaire et joignable d'ici.
    /// Faute d'adversaire, un endroit lointain au hasard - c'est ce qui a servi a mesurer
    /// le graphe pendant tout le point 1.
    /// </summary>
    private bool Pick(int here, bool hunt, Vector2 prey, WorldSnapshot world, ArcherState state)
    {
      // Avec des fleches, on ne va pas SUR l'adversaire : on va la ou l'on peut le tirer,
      // la position de tir la plus proche de soi.
      if (hunt && !Scavenge && world != null)
      {
        foreach (int candidate in FiringSpots(world, prey, state, 12))
        {
          if (Take(here, candidate, $"position de tir sur l'adversaire ({prey.X:0},{prey.Y:0})"))
          {
            chasing = true;
            chaseAt = prey;
            return true;
          }
        }
      }

      if (hunt)
      {
        // Pour un adversaire, les places SOUS lui passent apres les autres : y arriver,
        // c'est lui offrir de nous tomber dessus. Une fleche a terre, elle, se ramasse ou
        // elle est.
        foreach (int candidate in Nearest(prey, 12, !Scavenge))
        {
          if (Flooded(world, Graph.Nodes[candidate].X, Graph.Nodes[candidate].Y, FLOOD_SOON))
          {
            continue;
          }

          if (Take(here, candidate, $"{(Scavenge ? "une fleche a terre" : "l'adversaire")} ({prey.X:0},{prey.Y:0})"))
          {
            chasing = true;
            chaseAt = prey;
            return true;
          }
        }
      }

      for (int tries = 0; tries < 20; tries++)
      {
        int candidate = random.Next(Graph.Nodes.Count);
        GraphNode a = Graph.Nodes[here];
        GraphNode b = Graph.Nodes[candidate];

        float dx = b.X - a.X;
        float dy = b.Y - a.Y;

        if (dx * dx + dy * dy < MIN_TARGET * MIN_TARGET || Flooded(world, b.X, b.Y, FLOOD_SOON))
        {
          continue;
        }

        if (Take(here, candidate, "au hasard"))
        {
          chasing = false;
          return true;
        }
      }

      return false;
    }

    /// <summary>
    /// La distance de tir : assez loin pour avoir le temps de voir venir sa reponse, assez
    /// pres pour que la fleche vole encore droit (vingt-cinq images a quatre pixels, puis
    /// elle retombe).
    /// </summary>
    private const float FIRE_MIN = 40f;
    private const float FIRE_MAX = 100f;

    /// <summary>Ecart tolere a l'axe d'une des huit directions, en pixels.</summary>
    private const float FIRE_SLACK = 6f;

    /// <summary>
    /// D'ici, une fleche tiree dans une des huit directions passe-t-elle sur l'adversaire ?
    /// Aligne a l'horizontale, a la verticale ou en diagonale, a bonne distance, la ligne
    /// libre - et pas sous lui. Le tir lui-meme reste decide par Shooter, qui fait voler la
    /// fleche pour de vrai : ceci ne dit que ou se placer.
    /// </summary>
    private static bool FiringSpot(WorldSnapshot world, float x, float y, Vector2 prey)
    {
      float dx = world.DiffX(x, prey.X);
      float dy = world.DiffY(y, prey.Y);
      float distance = (float)Math.Sqrt(dx * dx + dy * dy);

      if (distance < FIRE_MIN || distance > FIRE_MAX || dy <= -UNDER_GAP && Math.Abs(dx) <= UNDER_SPAN)
      {
        return false;
      }

      float ax = Math.Abs(dx);
      float ay = Math.Abs(dy);
      bool aligned = ay <= FIRE_SLACK || ax <= FIRE_SLACK || Math.Abs(ax - ay) <= FIRE_SLACK * 1.5f;

      return aligned && !world.Overrun(x, y, FLOOD_SOON) && ArrowSim.Clear(world, x, y + Shooter.ArrowUp, dx, dy, 0f);
    }

    /// <summary>Les positions de tir du graphe, de la plus proche de soi a la plus lointaine.</summary>
    private IEnumerable<int> FiringSpots(WorldSnapshot world, Vector2 prey, ArcherState state, int count)
    {
      var order = new List<(int Node, float Distance)>();

      for (int i = 0; i < Graph.Nodes.Count; i++)
      {
        GraphNode node = Graph.Nodes[i];

        if (node.Hanging || !FiringSpot(world, node.X, node.Y, prey))
        {
          continue;
        }

        float dx = world.DiffX(state.X, node.X);
        float dy = world.DiffY(state.Y, node.Y);
        order.Add((i, dx * dx + dy * dy));
      }

      order.Sort((a, b) => a.Distance.CompareTo(b.Distance));

      for (int i = 0; i < Math.Min(count, order.Count); i++)
      {
        yield return order[i].Node;
      }
    }

    /// <summary>Plus bas que l'adversaire d'au moins ce qui fait un ecrasement.</summary>
    private const float UNDER_GAP = 8f;

    /// <summary>Sous lui, a portee de sa chute : a moins de cette largeur de part et d'autre.</summary>
    private const float UNDER_SPAN = 40f;

    /// <summary>Ce qu'une place sous l'adversaire coute de plus qu'une place a son niveau.</summary>
    private const float UNDER_PENALTY = 80f;

    private static bool Under(IWorld world, ArcherState state, Vector2 prey)
    {
      if (world is not WorldSnapshot snapshot)
      {
        return false;
      }

      return snapshot.DiffY(prey.Y, state.Y) >= UNDER_GAP
          && Math.Abs(snapshot.DiffX(prey.X, state.X)) <= UNDER_SPAN;
    }

    /// <summary>
    /// Les noeuds les plus proches d'un point, du plus proche au plus loin - ceux qui sont
    /// sous lui relegues, si on le demande : a distance egale, a son niveau ou au-dessus
    /// passe avant, et une place sous lui ne sert que s'il n'y a rien d'autre.
    /// </summary>
    private IEnumerable<int> Nearest(Vector2 at, int count, bool avoidUnder = false)
    {
      var order = new List<(int Node, float Distance)>(Graph.Nodes.Count);

      for (int i = 0; i < Graph.Nodes.Count; i++)
      {
        float dx = Graph.Nodes[i].X - at.X;
        float dy = Graph.Nodes[i].Y - at.Y;
        float distance = (float)Math.Sqrt(dx * dx + dy * dy);

        if (avoidUnder && dy >= UNDER_GAP && Math.Abs(dx) <= UNDER_SPAN)
        {
          distance += UNDER_PENALTY;
        }

        order.Add((i, distance));
      }

      order.Sort((x, y) => x.Distance.CompareTo(y.Distance));

      for (int i = 0; i < Math.Min(count, order.Count); i++)
      {
        yield return order[i].Node;
      }
    }

    private bool Take(int here, int candidate, string why)
    {
      float[] cost = Graph.CostTo(candidate);

      if (float.IsPositiveInfinity(cost[here]))
      {
        return false;
      }

      GraphNode a = Graph.Nodes[here];
      GraphNode b = Graph.Nodes[candidate];

      target = candidate;
      costTo = cost;
      planned = cost[here];
      spent = 0;
      legs = 0;
      visited.Clear();

      Logger.Detail($"[Kepler P{Owner + 1}] cible ({b.X:0},{b.Y:0}){(b.Hanging ? " suspendu" : "")}"
          + $" depuis ({a.X:0},{a.Y:0}) : {why}, prevu en {planned:0} images");
      return true;
    }

    /// <summary>La cible a change sous nos pieds : on la remplace, sans compter d'echec.</summary>
    private void Retarget(string why)
    {
      GraphNode node = Graph.Nodes[target];

      Logger.Detail($"[Kepler P{Owner + 1}] cible ({node.X:0},{node.Y:0}) revisee apres {spent} images"
          + $" ({legs} figures) : {why}");

      retargets++;
      target = -1;
      costTo = null;
    }

    private void Finish(bool ok, string why = null)
    {
      if (target < 0)
      {
        return;
      }

      GraphNode node = Graph.Nodes[target];

      Logger.Detail($"[Kepler P{Owner + 1}] cible ({node.X:0},{node.Y:0}) {(ok ? "ATTEINTE" : "abandonnee")}"
          + $" en {spent} images (prevu {planned:0}) | {legs} figures{(why != null ? " | " + why : "")}");

      targets++;

      if (ok)
      {
        reached++;
        ratioSum += planned > 0f ? spent / planned : 1f;
      }

      if (targets % REPORT == 0)
      {
        Logger.Info($"[Kepler P{Owner + 1}] bilan de navigation ({targets} cibles) : atteintes {100 * reached / targets} %"
            + $" | temps reel / prevu {(reached > 0 ? ratioSum / reached : 0f):0.00}"
            + $" | revisees {retargets}, sans issue {deadEnds}, detours {detours}, attentes d'esquive {waits}"
            + $" | choix d'une figure {(decisions > 0 ? decisionMs / decisions : 0):0.0} ms en moyenne, {decisionMax:0.0} au pire");
      }

      target = -1;
      costTo = null;
    }
  }
}
