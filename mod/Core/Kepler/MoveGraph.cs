// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/MoveGraph.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace TF.Bots.Core.Kepler
{
  /// <summary>Un endroit d'ou l'on repart : debout, a une vitesse donnee, ou suspendu.</summary>
  internal struct GraphNode
  {
    public long Key;

    /// <summary>Position representative - celle de la premiere pose qui l'a revele.</summary>
    public float X;
    public float Y;

    /// <summary>Tranche de vitesse : -1 lance a gauche, 0 arrete, 1 lance a droite.</summary>
    public int Band;

    public bool Hanging;
    public int Facing;
  }

  /// <summary>Une figure qui mene d'un endroit a un autre, et ce qu'elle coute.</summary>
  internal struct GraphEdge
  {
    public int To;
    public Move Move;
    public int Frames;
  }

  /// <summary>
  /// Le graphe des deplacements, CALCULE par la simulation.
  ///
  /// C'est la bibliotheque de Jimmy telle qu'elle aurait du etre : Jimmy disait "ce saut
  /// mene vingt-neuf cases plus loin", mesure a la main, depart arrete, et son A* s'y
  /// fiait. Ici chaque arete est une figure REJOUEE depuis le noeud, et elle mene la ou
  /// la physique dit - plateformes, rebords et murs compris.
  ///
  /// **Un noeud n'est pas une case, c'est une case ET une vitesse.** Arriver arrete ou
  /// lance ne donne pas le meme saut : c'etait tout le defaut de Jimmy, dont chaque figure
  /// supposait un depart arrete. Trois tranches - lance a gauche, arrete, lance a droite -
  /// plus les rebords, ou l'on est suspendu d'un cote ou de l'autre.
  ///
  /// **On le construit hors de l'image**, sur une copie figee du decor et sur plusieurs
  /// coeurs : deux cents figures depuis chaque noeud, cela fait des centaines de milliers
  /// de simulations, et le jeu ne doit pas en sentir une. On part des endroits ou l'on
  /// tient debout, puis de chaque pose nouvelle, couche par couche, jusqu'a ce que plus
  /// rien de nouveau n'apparaisse.
  /// </summary>
  internal sealed class MoveGraph
  {
    private const int CELL = 10;

    /// <summary>
    /// Plafond de securite pour un ecran de 320 x 240 : au-dela, le niveau est inhabituel et
    /// l'on s'arrete. Un niveau plus grand (WiderSet, Zoom x2) a droit a proportion de sa
    /// surface - le niveau double du mod Zoom en fait quatre.
    /// </summary>
    public const int MaxNodes = 1500;

    private int limit = MaxNodes;

    /// <summary>Au-dela de ce pas, on court : c'est la frontiere des tranches de vitesse.</summary>
    public const float RunBand = 0.75f;

    /// <summary>La plus grande vitesse d'un archer (glissade) : l'heuristique ne surestime jamais.</summary>
    private const float TOP_SPEED = 8f;

    public readonly List<GraphNode> Nodes = new List<GraphNode>();
    public readonly List<List<GraphEdge>> Out = new List<List<GraphEdge>>();

    private readonly Dictionary<long, int> index = new Dictionary<long, int>();
    private readonly WorldSnapshot world;

    /// <summary>
    /// Une arete plus longue ne sert pas : on la remplace par deux plus courtes. Et les
    /// figures qui ne se posent jamais - chutes qui bouclent - coutaient jusqu'a cent
    /// cinquante images chacune.
    /// </summary>
    public const int EdgeFrames = 90;

    public int Simulated;
    public long Steps;
    public long BuildMs;
    public bool Truncated;

    private MoveGraph(WorldSnapshot world)
    {
      this.world = world;
    }

    public static int Band(float speedX)
    {
      return speedX <= -RunBand ? -1 : (speedX >= RunBand ? 1 : 0);
    }

    // ------------------------------------------------------------------------------
    //  Construction
    // ------------------------------------------------------------------------------

    /// <param name="light">
    /// Mode leger : la moitie des coeurs seulement, en priorite basse. La construction dure
    /// plus longtemps, mais le jeu garde la main - avec tous les coeurs moins un, une
    /// machine modeste perdait des images a chaque debut de manche.
    /// </param>
    public static MoveGraph Build(WorldSnapshot world, float dt, CancellationToken token, bool light = false)
    {
      var graph = new MoveGraph(world);
      graph.limit = (int)(MaxNodes * Math.Max(1f, world.Width * world.Height / (320f * 240f)));
      var clock = Stopwatch.StartNew();
      var frontier = new List<int>();

      // --- Les graines : tous les endroits ou l'on tient debout, colonne par colonne ---
      int columns = (int)Math.Ceiling(world.Width / CELL);

      for (int cx = 0; cx < columns; cx++)
      {
        float x = world.Origin.X + cx * CELL + CELL / 2f;

        for (float y = world.Origin.Y; y < world.Origin.Y + world.Height; y++)
        {
          if (!ArcherPhysics.CanStand(world, x, y))
          {
            continue;
          }

          int node = graph.Add(new ArcherState { X = x, Y = y, OnGround = true, Facing = 1 }, out bool added);

          if (added)
          {
            frontier.Add(node);
          }

          // La hauteur d'un corps : on ne se tient pas debout deux fois de suite.
          y += 13f;
        }
      }

      var options = new ParallelOptions
      {
        CancellationToken = token,
        MaxDegreeOfParallelism = Math.Max(1, light ? Environment.ProcessorCount / 2 : Environment.ProcessorCount - 1),
      };

      // --- Couche par couche : chaque pose nouvelle devient un noeud a explorer ---
      while (frontier.Count > 0)
      {
        token.ThrowIfCancellationRequested();

        int[] layer = frontier.ToArray();
        var results = new List<Outcome>[layer.Length];

        Parallel.For(0, layer.Length, options, i =>
        {
          // Les fils sont ceux du pool, partages : on rend la priorite en sortant.
          Thread thread = Thread.CurrentThread;
          ThreadPriority priority = thread.Priority;

          if (light)
          {
            thread.Priority = ThreadPriority.BelowNormal;
          }

          try
          {
            Explore(graph, world, dt, layer, results, i);
          }
          finally
          {
            if (light)
            {
              thread.Priority = priority;
            }
          }
        });

        // La fusion, elle, est sequentielle : c'est la que les noeuds naissent.
        var next = new List<int>();

        for (int i = 0; i < layer.Length; i++)
        {
          int from = layer[i];
          var best = new Dictionary<int, GraphEdge>();

          foreach (Outcome outcome in results[i])
          {
            int to = graph.Add(outcome.End, out bool added);

            if (to < 0 || to == from)
            {
              continue;
            }

            if (added)
            {
              next.Add(to);
            }

            // Vers chaque destination, la figure la plus rapide : c'est la seule qu'une
            // recherche du plus court chemin prendra jamais.
            if (!best.TryGetValue(to, out GraphEdge edge) || outcome.Frames < edge.Frames)
            {
              best[to] = new GraphEdge { To = to, Move = outcome.Move, Frames = outcome.Frames };
            }
          }

          graph.Out[from].AddRange(best.Values);
        }

        frontier = next;
      }

      graph.BuildMs = clock.ElapsedMilliseconds;
      return graph;
    }

    /// <summary>Toutes les figures depuis un noeud de la couche : celles qui se posent vivantes.</summary>
    private static void Explore(MoveGraph graph, WorldSnapshot world, float dt, int[] layer, List<Outcome>[] results, int i)
    {
      ArcherState start = graph.StateOf(layer[i]);
      var landed = new List<Outcome>();
      int count = 0;
      long steps = 0;

      foreach (Move move in Moves.All)
      {
        // Le graphe decrit le niveau pour un archer sans ailes : les vols n'y entrent pas.
        if (move.FromLedge != start.Hanging || move.NeedsWings)
        {
          continue;
        }

        count++;
        Outcome outcome = Landing.Simulate(start, move, world, dt, false, EdgeFrames);
        steps += outcome.Frames;

        if (outcome.Landed && !outcome.Dead)
        {
          landed.Add(outcome);
        }
      }

      results[i] = landed;
      Interlocked.Add(ref graph.Simulated, count);
      Interlocked.Add(ref graph.Steps, steps);
    }

    /// <summary>L'etat de depart qu'un noeud represente : pose, a la vitesse de sa tranche.</summary>
    public ArcherState StateOf(int node)
    {
      GraphNode n = Nodes[node];

      return new ArcherState
      {
        X = n.X,
        Y = n.Y,
        Facing = n.Facing != 0 ? n.Facing : 1,
        OnGround = !n.Hanging,
        Hanging = n.Hanging,
        SpeedX = n.Hanging ? 0f : n.Band * ArcherPhysics.MaxRun,
        JumpGrace = n.Hanging ? 0f : ArcherPhysics.JumpGraceFrames,
        WallStick = ArcherPhysics.WallStickStart,
      };
    }

    private int Add(ArcherState s, out bool added)
    {
      long key = KeyOf(s);

      if (index.TryGetValue(key, out int existing))
      {
        added = false;
        return existing;
      }

      if (Nodes.Count >= limit)
      {
        Truncated = true;
        added = false;
        return -1;
      }

      Nodes.Add(new GraphNode
      {
        Key = key,
        X = s.X,
        Y = s.Y,
        Band = s.Hanging ? 0 : Band(s.SpeedX),
        Hanging = s.Hanging,
        Facing = s.Facing == 0 ? 1 : s.Facing,
      });

      Out.Add(new List<GraphEdge>());
      index[key] = Nodes.Count - 1;
      added = true;
      return Nodes.Count - 1;
    }

    // ------------------------------------------------------------------------------
    //  Lecture
    // ------------------------------------------------------------------------------

    /// <summary>La case, sans la vitesse : ce qui dit "au meme endroit".</summary>
    private long Spot(float x, float y)
    {
      int cx = (int)Math.Floor(world.WrapX(x - world.Origin.X) / CELL);
      int cy = (int)Math.Floor(world.WrapY(y - world.Origin.Y) / CELL);

      return (cx + 1000L) * 100000L + (cy + 1000L) * 10L;
    }

    /// <summary>Case et tranche : 0 a 2 debout selon la vitesse, 3 et 4 suspendu selon le cote.</summary>
    private long KeyOf(ArcherState s)
    {
      int slot = s.Hanging ? (s.Facing > 0 ? 4 : 3) : Band(s.SpeedX) + 1;
      return Spot(s.X, s.Y) + slot;
    }

    /// <summary>Le noeud de cet etat ; a defaut, le meme endroit a une autre vitesse ; sinon -1.</summary>
    public int Find(ArcherState s)
    {
      if (index.TryGetValue(KeyOf(s), out int exact))
      {
        return exact;
      }

      long spot = Spot(s.X, s.Y);
      int first = s.Hanging ? 3 : 0;
      int last = s.Hanging ? 4 : 2;

      for (int slot = first; slot <= last; slot++)
      {
        if (index.TryGetValue(spot + slot, out int near))
        {
          return near;
        }
      }

      return -1;
    }

    /// <summary>Cet etat est-il pose au meme endroit que ce noeud, quelle que soit sa vitesse ?</summary>
    public bool SameSpot(ArcherState s, int node)
    {
      GraphNode n = Nodes[node];
      return s.Hanging == n.Hanging && Spot(s.X, s.Y) == Spot(n.X, n.Y);
    }

    /// <summary>
    /// Le plus court chemin EN IMAGES - pas en cases : c'etait l'autre defaut de Jimmy, dont
    /// l'A* comparait des secondes a des cases, si bien que l'estimation ecrasait le cout
    /// et que la recherche se reduisait a "aller tout droit".
    /// </summary>
    public List<GraphEdge> Path(int from, int to, out float cost)
    {
      cost = 0f;

      if (from < 0 || to < 0)
      {
        return null;
      }

      if (from == to)
      {
        return new List<GraphEdge>();
      }

      var best = new Dictionary<int, float> { [from] = 0f };
      var cameBy = new Dictionary<int, (int From, GraphEdge Edge)>();
      var open = new PriorityQueue<int, float>();
      var closed = new HashSet<int>();

      open.Enqueue(from, Estimate(from, to));

      while (open.Count > 0)
      {
        int node = open.Dequeue();

        if (node == to)
        {
          break;
        }

        if (!closed.Add(node))
        {
          continue;
        }

        foreach (GraphEdge edge in Out[node])
        {
          float through = best[node] + edge.Frames;

          if (!best.TryGetValue(edge.To, out float known) || through < known)
          {
            best[edge.To] = through;
            cameBy[edge.To] = (node, edge);
            open.Enqueue(edge.To, through + Estimate(edge.To, to));
          }
        }
      }

      if (!best.TryGetValue(to, out cost))
      {
        return null;
      }

      var path = new List<GraphEdge>();

      for (int at = to; at != from; at = cameBy[at].From)
      {
        path.Add(cameBy[at].Edge);
      }

      path.Reverse();
      return path;
    }

    /// <summary>
    /// La distance EN IMAGES de chaque noeud jusqu'a la cible, par le graphe - Dijkstra a
    /// rebours. Infini la ou la cible est hors d'atteinte. C'est la carte qui sert a juger
    /// une figure jouee depuis l'etat reel : ses images, plus ce qu'il reste d'ou elle pose.
    /// </summary>
    public float[] CostTo(int target)
    {
      if (incoming == null)
      {
        incoming = new List<(int From, int Frames)>[Nodes.Count];

        for (int from = 0; from < Out.Count; from++)
        {
          foreach (GraphEdge edge in Out[from])
          {
            (incoming[edge.To] ??= new List<(int, int)>()).Add((from, edge.Frames));
          }
        }
      }

      var cost = new float[Nodes.Count];
      Array.Fill(cost, float.PositiveInfinity);
      cost[target] = 0f;

      var open = new PriorityQueue<int, float>();
      open.Enqueue(target, 0f);

      while (open.TryDequeue(out int node, out float at))
      {
        if (at > cost[node] || incoming[node] == null)
        {
          continue;
        }

        foreach (var (from, frames) in incoming[node])
        {
          float through = at + frames;

          if (through < cost[from])
          {
            cost[from] = through;
            open.Enqueue(from, through);
          }
        }
      }

      return cost;
    }

    private List<(int From, int Frames)>[] incoming;

    /// <summary>Retire les aretes d'un noeud vers un autre : elles ne tiennent plus, vues du jeu.</summary>
    public void Cut(int from, int to)
    {
      if (from >= 0 && from < Out.Count)
      {
        Out[from].RemoveAll(e => e.To == to);
        incoming = null;
      }
    }

    /// <summary>Combien de noeuds on peut atteindre depuis celui-ci.</summary>
    public int Reachable(int from)
    {
      var seen = new HashSet<int> { from };
      var queue = new Queue<int>();
      queue.Enqueue(from);

      while (queue.Count > 0)
      {
        foreach (GraphEdge edge in Out[queue.Dequeue()])
        {
          if (seen.Add(edge.To))
          {
            queue.Enqueue(edge.To);
          }
        }
      }

      return seen.Count;
    }

    public string Summary(Random random)
    {
      int edges = 0;
      int hanging = 0;

      for (int i = 0; i < Nodes.Count; i++)
      {
        edges += Out[i].Count;

        if (Nodes[i].Hanging)
        {
          hanging++;
        }
      }

      // Depuis quelques noeuds pris au hasard : un graphe troue en ilots se voit la.
      float reach = 0f;
      int samples = Math.Min(10, Nodes.Count);

      for (int i = 0; i < samples; i++)
      {
        reach += Reachable(random.Next(Nodes.Count)) / (float)Nodes.Count;
      }

      return $"monde {world.Width:0}x{world.Height:0} depuis ({world.Origin.X:0},{world.Origin.Y:0})"
          + $"{(world.Wraps ? ", boucle" : ", sans boucle")} | "
          + $"{Nodes.Count} noeuds ({hanging} suspendus), {edges} aretes, {Simulated} figures simulees"
          + $" ({(Simulated > 0 ? (float)Steps / Simulated : 0f):0} images chacune)"
          + $" en {BuildMs} ms, {Environment.ProcessorCount} coeurs{(Truncated ? " (tronque)" : "")}"
          + $" | atteignable depuis un noeud : {(samples > 0 ? 100f * reach / samples : 0f):0} %";
    }

    private float Estimate(int a, int b)
    {
      float dx = world.DiffX(Nodes[a].X, Nodes[b].X);
      float dy = world.DiffY(Nodes[a].Y, Nodes[b].Y);

      return (float)Math.Sqrt(dx * dx + dy * dy) / TOP_SPEED;
    }
  }
}
