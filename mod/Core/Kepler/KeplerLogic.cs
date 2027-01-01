// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/KeplerLogic.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Monocle;
using TowerFall;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// L'agent KEPLER, etape 3 : il construit le graphe des deplacements du niveau, puis le
  /// PARCOURT jusqu'a des cibles tirees au hasard.
  ///
  /// Kepler ne joue pas encore. Au debut de chaque salle, le graphe se construit hors de
  /// l'image ; en attendant, Kepler s'entraine comme a l'etape 2 - enchainer des figures et
  /// verifier leur pose. Des que le graphe est pret, il navigue : une cible lointaine, le
  /// chemin le plus court en images, figure apres figure, corrige a chaque pose (voir
  /// <see cref="Navigator"/>). Le <see cref="Bench"/> continue de comparer chaque pose
  /// prevue a la pose reelle.
  /// </summary>
  internal class KeplerLogic : IAgentLogic
  {
    /// <summary>His "light mode" setting, at its default.</summary>
    private static readonly bool Light = true;

    private const int SAMPLE = 24;
    private const int FALLBACK_SAMPLE = 40;

    /// <summary>En mode leger, l'entrainement - avant le graphe, ou hors de lui - essaie moins de figures.</summary>
    private const int LIGHT_SAMPLE = 10;
    private const int GRACE = 30;
    private const int IDLE_REPORT = 120;

    private static readonly Dictionary<string, List<Move>> byFamily = Moves.All
        .GroupBy(m => m.Family)
        .ToDictionary(g => g.Key, g => g.ToList());

    private int index;
    private Level level;
    private Random random = new Random(1);

    private readonly WorldSnapshot world = new WorldSnapshot();
    private readonly Sensor sensor = new Sensor();
    private readonly Bench bench = new Bench();
    private Navigator navigator = new Navigator(1);

    // --- Le graphe, construit hors de l'image ---
    private Task<MoveGraph> graphTask;
    private CancellationTokenSource graphCancel;
    private bool graphReported;

    private Move current;
    private ArcherState moveStart;
    private readonly Bans bans = new Bans();
    private int moveFrame;
    private int family;

    private bool jumpWasHeld;

    /// <summary>Images avant le prochain tir : le temps que la fleche parte et qu'on revise.</summary>
    private const float SHOOT_COOLDOWN = 40f;

    /// <summary>Au-dela, l'adversaire aura eu le temps de changer d'avis : on ne tire pas.</summary>
    private const int SHOOT_REACH = 30;

    /// <summary>Images de sursis apres l'impact prevu, avant de juger le tir perdu.</summary>
    private const float SHOOT_WATCH = 12f;

    private float shootCooldown;

    /// <summary>Images entre deux changements de fleche : le temps que le carquois se retrie.</summary>
    private const float SWAP_COOLDOWN = 6f;
    private float swapCooldown;

    /// <summary>Mode leger : images entre deux visees qui n'ont rien trouve.</summary>
    private const float AIM_WAIT = 3f;
    private float aimWait;
    private int swaps;
    private int detonations;
    private int shots;
    private int hits;
    private int misses;
    private float watching;
    private int watchedFoes;
    private int watchedHurt;
    private int watchedFlight;
    private int watchedArrows;

    // --- Les reflexes : alertes, gestes joues, fleches rattrapees ---
    private int reflexes;
    private int hopeless;

    // --- La verification des boules a pointes : ou on les attendait, ou elles sont ---
    private const float BALL_CHECK = 30f;
    private bool ballChecked;
    private bool ballPending;
    private float ballElapsed;
    private float ballX;
    private float ballY;

    private int idleFrames;
    private bool idleReported;
    private int tried;
    private int dead;
    private int stranded;
    private int still;

    /// <summary>La duree des images a venir : la MEDIANE des images recentes, pas la moyenne.</summary>
    private float frame = 1f;

    private readonly float[] recent = new float[61];
    private readonly float[] sorted = new float[61];
    private int recentCount;
    private int recentAt;

    public void Initialize(int index)
    {
      this.index = index;
      bench.Owner = index;
      random = new Random(index * 7919 + 13);
      navigator = new Navigator(index * 104729 + 7) { Owner = index, Bans = bans };
    }

    public void SetLevel(Level level)
    {
      FloodRoundOver(alive: tracked);
      this.level = level;
      Abort();
      sensor.Reset();
      bench.Reset();
      idleFrames = 0;
      idleReported = false;

      // Une salle neuve : le graphe de la precedente ne vaut plus rien.
      graphCancel?.Cancel();
      graphTask = null;
      graphReported = false;
      navigator.Reset();
      bans.Clear();
      ballChecked = false;
      ballPending = false;
    }

    public List<int> Update(float step)
    {
      KeplerStep.Mult = step;
      var actions = new List<int>(new int[11]);

      Player me = Me();

      if (me == null && tracked)
      {
        FloodRoundOver(alive: false);
      }

      if (me == null || level == null)
      {
        Gone();
        return actions;
      }

      frame = Median(KeplerStep.Mult);

      // Fige par l'intro de manche : on ne joue pas encore, mais le decor est deja la et
      // ne bouge pas. Le graphe se construit pendant ce temps - sur le niveau double du
      // mod Zoom il lui faut quinze secondes, et l'intro en rend deux ou trois.
      if (me.State == Player.PlayerStates.Frozen)
      {
        if (graphTask == null)
        {
          world.Capture(level, me);
          Graph();
        }

        return actions;
      }

      bool light = Light;
      navigator.Light = light;

      world.Capture(level, me);
      Graph();

      tracked = true;
      lastX = me.X;
      lastY = me.Y;
      floodRound |= world.MiasmaPresent;

      CheckBalls();
      navigator.Tick();
      bans.Tick();
      navigator.Scavenge = me.Arrows == null || me.Arrows.Count == 0;
      Watch();

      ArcherState state = sensor.Read(me, jumpWasHeld);

      bench.Observe(state, world);

      // Une fleche arrive : le geste de sauvegarde passe devant la figure en cours.
      React(me, state);

      ArcherInput input = Next(state, light);

      bench.Sent();
      Write(input, actions);

      // Pendant un reflexe le stick lui appartient : viser le detournerait - se relever
      // d'un accroupi sous la fleche, ou esquiver dans la mauvaise direction.
      if (current == null || current.Family != Reflex.Family)
      {
        Shoot(me, state, input, actions, light);
      }

      return actions;
    }

    /// <summary>
    /// Lance la construction a la premiere image libre de la salle, et recupere le graphe
    /// quand il est pret. La construction tourne sur une COPIE figee du decor : la photo
    /// vivante est reecrite a chaque image pendant qu'elle travaille.
    /// </summary>
    private void Graph()
    {
      if (graphTask == null)
      {
        WorldSnapshot frozen = world.Freeze();
        float dt = frame;

        if (Light)
        {
          graphCancel = null;
          graphTask = Shared(frozen, dt);
          return;
        }

        graphCancel = new CancellationTokenSource();
        CancellationToken token = graphCancel.Token;

        graphTask = Aside(() => MoveGraph.Build(frozen, dt, token));
        return;
      }

      if (graphReported || !graphTask.IsCompleted)
      {
        return;
      }

      graphReported = true;

      if (graphTask.Status == TaskStatus.RanToCompletion)
      {
        navigator.Graph = graphTask.Result;
        Logger.Info($"[Kepler P{index + 1}] graphe : {navigator.Graph.Summary(random)}");
      }
      else if (graphTask.IsFaulted)
      {
        Logger.Info($"[Kepler P{index + 1}] graphe impossible : {graphTask.Exception?.GetBaseException().Message}");
      }
    }

    // --- Mode leger : un seul graphe par manche, quel que soit le nombre de Kepler ---
    private static readonly object sharedLock = new object();
    private static Level sharedLevel;
    private static long sharedKey;
    private static Task<MoveGraph> sharedTask;
    private static CancellationTokenSource sharedCancel;

    /// <summary>
    /// Le graphe de la manche, partage : deux Kepler sur le meme niveau calculaient deux
    /// fois le meme graphe, en meme temps, sur les memes coeurs. Le second reprend celui du
    /// premier si le decor et la glace sont les memes pour lui (voir
    /// <see cref="WorldSnapshot.GraphKey"/>). Un niveau neuf annule celui d'avant.
    /// </summary>
    private Task<MoveGraph> Shared(WorldSnapshot frozen, float dt)
    {
      long key = frozen.GraphKey();

      lock (sharedLock)
      {
        if (sharedTask != null && ReferenceEquals(sharedLevel, level) && sharedKey == key
            && !sharedTask.IsFaulted && !sharedTask.IsCanceled)
        {
          return sharedTask;
        }

        if (!ReferenceEquals(sharedLevel, level))
        {
          sharedCancel?.Cancel();
        }

        sharedCancel = new CancellationTokenSource();
        CancellationToken token = sharedCancel.Token;

        sharedLevel = level;
        sharedKey = key;
        sharedTask = Aside(() => MoveGraph.Build(frozen, dt, token, true));
        return sharedTask;
      }
    }

    /// <summary>The port's: the archer died or is another one. Upstream sees it itself, its loader asking also for the dead.</summary>
    public void Gone()
    {
      Abort();
      bench.Reset();
      sensor.Reset();
    }

    /// <summary>The port's, in place of Task.Run: a thread of its own, so a device without threads refuses at once (no graph, KEPLER
    /// plays its moves without navigating) instead of building the graph on the game's thread.</summary>
    private static Task<MoveGraph> Aside(Func<MoveGraph> build)
    {
      var done = new TaskCompletionSource<MoveGraph>(TaskCreationOptions.RunContinuationsAsynchronously);

      void Run()
      {
        try { done.SetResult(build()); }
        catch (OperationCanceledException) { done.SetCanceled(); }
        catch (Exception e) { done.SetException(e); }
      }

      try { new Thread(Run) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "kepler graph" }.Start(); }
      catch (Exception e)
      {
        done.TrySetException(e);
        Console.WriteLine("[TF.Bots] KEPLER: no other thread here, it plays without its map: " + e.Message);
      }

      return done.Task;
    }

    private ArcherInput Next(ArcherState state, bool light)
    {
      if (current != null)
      {
        if (moveFrame >= current.Script.Length && Landing.Settled(state))
        {
          float gap = bench.Land(state, moveFrame, world);

          if (gap > Bans.MISS)
          {
            Ban($"posee a {gap:0} px de la prevision");
            if (Logger.Verbose)
            {
              Logger.Info($"[Kepler P{index + 1}] {world.Explain(level, state.X, state.Y)}");
            }
          }

          current = null;
        }
        else if (moveFrame >= Moves.MaxFrames + GRACE)
        {
          bench.Lost(moveFrame, state, world);

          if (current.Family != Reflex.Family)
          {
            Ban("jamais posee");
          }

          current = null;
        }
        else
        {
          return current.At(moveFrame++);
        }
      }

      // Libre : une figure tout de suite, pose ou pas. Seule l'esquive se laisse finir.
      if (state.Dodging)
      {
        Idle(state, "esquive en cours");
        return default;
      }

      // Pose et graphe pret : on navigue.
      if (Landing.Settled(state))
      {
        Move next = navigator.Next(state, world, frame, out Outcome plan);

        if (next != null)
        {
          current = next;
          moveStart = state;
          moveFrame = 0;
          bench.Start(state, plan);
          idleFrames = 0;
          idleReported = false;
          return current.At(moveFrame++);
        }

        if (navigator.Waiting)
        {
          return default;
        }
      }

      // Sinon l'entrainement de l'etape 2 : une figure qui se pose vivante ailleurs.
      if (!Choose(state, light ? LIGHT_SAMPLE : SAMPLE) && !Fallback(state, light ? LIGHT_SAMPLE : FALLBACK_SAMPLE))
      {
        Idle(state, "aucune figure vivante");
        return default;
      }

      idleFrames = 0;
      idleReported = false;
      return current.At(moveFrame++);
    }

    /// <summary>
    /// Le reflexe : si la figure en cours mene sous une fleche dans les quatorze images,
    /// dans une explosion, ou sur une boule a pointes, on la remplace par le geste de
    /// sauvegarde qui s'en sort le mieux - une esquive qui RATTRAPE la fleche de
    /// preference (voir <see cref="Reflex"/>).
    /// </summary>
    private void React(Player me, ArcherState state)
    {
      if (!Reflex.Threatened(world, state))
      {
        return;
      }

      bool shielded = me.HasShield;
      Move playing = current;
      int from = moveFrame;
      int left = playing != null ? Math.Max(0, playing.Script.Length - from) : 0;

      Reflex.Verdict keep = Reflex.Play(state,
          f => playing != null ? playing.At(from + f) : default, left, world, frame, shielded);

      bool arrow = keep.Hit && keep.HitFrame <= Reflex.React;

      // Un geste de sauvegarde en cours qui finit a portee d'une fleche a declenchement
      // n'est pas a refaire : on a deja choisi le moins mauvais.
      bool exposed = keep.Exposed && (playing == null || playing.Family != Reflex.Family);

      if (!arrow && !keep.Dead && !exposed)
      {
        return;
      }

      Move best = null;
      Reflex.Verdict bestVerdict = keep;
      float bestScore = Reflex.Score(keep, playing);

      foreach (Move move in Reflex.Moves)
      {
        Reflex.Verdict verdict = Reflex.Play(state, move.At, move.Script.Length, world, frame, shielded);
        float score = Reflex.Score(verdict, move);

        if (score > bestScore)
        {
          bestScore = score;
          best = move;
          bestVerdict = verdict;
        }
      }

      string danger = keep.Hit ? $"fleche dans {keep.HitFrame} images"
          : keep.Blasted ? $"explosion dans {keep.DeadFrame} images"
          : keep.Stomped ? $"ecrase par un adversaire dans {keep.DeadFrame} images"
          : keep.Dead ? $"{Hazard(state, keep)} dans {keep.DeadFrame} images"
          : "a portee d'une fleche a declenchement";

      if (best == null)
      {
        // Rien ne fait mieux que continuer. On ne le dit qu'une fois par menace, ou presque.
        if (hopeless++ % 30 == 0)
        {
          Logger.Detail($"[Kepler P{index + 1}] reflexe : {danger}, aucun geste ne l'evite"
              + $" | etat {$"({state.X:0},{state.Y:0})"}, esquive {(state.Dodging ? "en cours" : state.DodgeCooldown > 0f ? $"dans {state.DodgeCooldown:0} im." : "prete")}");
        }

        return;
      }

      Abort();
      current = best;
      moveStart = state;
      moveFrame = 0;
      bench.Start(state, Landing.Simulate(state, best, world, frame, true));

      // Un reflexe n'est pas une figure mesuree : la fleche attrapee fige l'archer, la
      // pose ne sera pas celle de la simulation sans fleche.
      bench.Unmeasured();
      idleFrames = 0;
      idleReported = false;
      reflexes++;

      string outcome = bestVerdict.Hit ? $"touche quand meme a {bestVerdict.HitFrame}"
          : bestVerdict.Dead ? $"perdu quand meme a {bestVerdict.DeadFrame}"
          : bestVerdict.Stomps > 0 ? "ecrasement de l'adversaire prevu"
          : bestVerdict.Caught > 0 ? "rattrapage prevu"
          : bestVerdict.Exposed ? "toujours a portee"
          : "evite";

      Logger.Detail($"[Kepler P{index + 1}] reflexe : {danger} -> {best.Label} ({outcome})"
          + $" | {reflexes} reflexe(s), {Caught()} fleche(s) rattrapee(s) dans le match");
    }

    // --- Le miasma : manches ou il est venu, et morts dedans ---
    private bool tracked;
    private bool floodRound;
    private float lastX;
    private float lastY;
    private int floodRounds;
    private int floodDeaths;

    /// <summary>
    /// Fin de vie ou fin de manche : si le miasma etait venu, on note si Kepler y est mort.
    /// Une ligne par manche a miasma, meme en mode leger : c'est rare, et c'est ce qui dit
    /// si Kepler le voit.
    /// </summary>
    private void FloodRoundOver(bool alive)
    {
      bool wasTracked = tracked;
      tracked = false;

      if (!floodRound || !wasTracked)
      {
        floodRound = false;
        return;
      }

      floodRound = false;
      floodRounds++;

      bool drowned = !alive && world.Overrun(lastX, lastY, 0f);

      if (drowned)
      {
        floodDeaths++;
      }

      Logger.Info($"[Kepler P{index + 1}] miasma : {(alive ? "en vie a la fin de la manche" : drowned ? $"MORT dans le miasma en ({lastX:0},{lastY:0})" : "mort d'autre chose")}"
          + $" | {floodDeaths} mort(s) dans le miasma sur {floodRounds} manche(s) ou il est venu");
    }

    /// <summary>Ce qui tuerait l'archer a l'endroit ou la simulation l'a vu mourir : pour le journal.</summary>
    private string Hazard(ArcherState state, Reflex.Verdict verdict)
    {
      ArcherState end = verdict.End;

      if (world.Balls > 0 && world.Struck(end.X, end.Y, end.Time)
          && world.NearestBall(end.X, end.Y, end.Time, out float bx, out float by))
      {
        return $"boule a pointes en ({bx:0},{by:0})";
      }

      return $"danger du decor en ({end.X:0},{end.Y:0})";
    }

    /// <summary>
    /// Une fois par salle : la boule a pointes est-elle bien, trente images plus tard, la
    /// ou la photo l'annoncait ? C'est ce qui dit si l'on peut se fier a la prevision pour
    /// la croiser.
    /// </summary>
    private void CheckBalls()
    {
      if (ballChecked || world.Balls == 0)
      {
        return;
      }

      if (!ballPending)
      {
        ballPending = world.BallPosition(0, BALL_CHECK, out ballX, out ballY);
        ballElapsed = 0f;
        return;
      }

      ballElapsed += KeplerStep.Mult;

      if (ballElapsed < BALL_CHECK || !world.BallPosition(0, BALL_CHECK - ballElapsed, out float x, out float y))
      {
        return;
      }

      ballChecked = true;

      float dx = world.DiffX(ballX, x);
      float dy = world.DiffY(ballY, y);

      Logger.Info($"[Kepler P{index + 1}] boules a pointes : {world.Balls} dans la salle | prevue en ({ballX:0.0},{ballY:0.0})"
          + $" a {BALL_CHECK:0} images, trouvee en ({x:0.0},{y:0.0}) : ecart {Math.Sqrt(dx * dx + dy * dy):0.0} px"
          + $" | formule contre jeu a la photo : {world.BallFormulaGap():0.0} px");
    }

    /// <summary>Les fleches rattrapees depuis le debut du match, d'apres le jeu lui-meme.</summary>
    private uint Caught()
    {
      try
      {
        return level.Session.MatchStats[index].ArrowsCaught;
      }
      catch (Exception)
      {
        return 0;
      }
    }

    private bool Choose(ArcherState state, int sample)
    {
      tried = dead = stranded = still = 0;

      for (int tries = 0; tries < Moves.Families.Length; tries++)
      {
        string name = Moves.Families[family % Moves.Families.Length];
        family++;

        if (!byFamily.TryGetValue(name, out List<Move> moves))
        {
          continue;
        }

        var useful = new List<Move>();

        foreach (Move move in Sample(moves, sample))
        {
          if (!Playable(move, state))
          {
            continue;
          }

          Outcome outcome = Landing.Simulate(state, move, world, frame, false);
          Count(state, outcome);

          if (Landing.Useful(state, outcome, world))
          {
            useful.Add(move);
          }
        }

        if (useful.Count > 0)
        {
          Start(state, useful[random.Next(useful.Count)]);
          return true;
        }
      }

      return false;
    }

    /// <summary>
    /// Le repli, quand aucune figure ne se pose vivante ailleurs : n'importe laquelle qui
    /// garde en vie et emmene le plus loin, posee ou non.
    /// </summary>
    private bool Fallback(ArcherState state, int sample)
    {
      Move best = null;
      float bestDistance = 100f;

      foreach (Move move in Sample(Moves.All, sample))
      {
        if (!Playable(move, state))
        {
          continue;
        }

        Outcome outcome = Landing.Simulate(state, move, world, frame, false);

        if (outcome.Dead)
        {
          continue;
        }

        float dx = world.DiffX(state.X, outcome.End.X);
        float dy = world.DiffY(state.Y, outcome.End.Y);
        float distance = dx * dx + dy * dy;

        if (distance >= bestDistance)
        {
          bestDistance = distance;
          best = move;
        }
      }

      if (best == null)
      {
        return false;
      }

      Start(state, best);
      return true;
    }

    private bool Playable(Move move, ArcherState state)
    {
      if (move.FromLedge != state.Hanging || (move.NeedsWings && !state.Wings) || bans.Has(move, state, world))
      {
        return false;
      }

      return !move.UsesDodge || state.DodgeCooldown <= 0f;
    }

    /// <summary>La figure en cours a ete dementie par le jeu : interdite un moment depuis son depart.</summary>
    private void Ban(string why)
    {
      if (current == null)
      {
        return;
      }

      bans.Add(current, moveStart);
      Logger.Detail($"[Kepler P{index + 1}] {current} interdite depuis ({moveStart.X:0},{moveStart.Y:0}) pendant 10 s : {why}"
          + $" ({bans.Count} interdite(s))");
    }

    private void Start(ArcherState state, Move move)
    {
      current = move;
      moveStart = state;
      moveFrame = 0;
      bench.Start(state, Landing.Simulate(state, move, world, frame, true));
    }

    private void Count(ArcherState state, Outcome outcome)
    {
      tried++;

      if (outcome.Dead)
      {
        dead++;
      }
      else if (!outcome.Landed)
      {
        stranded++;
      }
      else if (!Landing.Useful(state, outcome, world))
      {
        still++;
      }
    }

    private void Idle(ArcherState state, string reason)
    {
      if (++idleFrames < IDLE_REPORT || idleReported)
      {
        return;
      }

      idleReported = true;

      Logger.Detail($"[Kepler P{index + 1}] immobile depuis {idleFrames} images : {reason}"
          + $" | etat {$"({state.X:0},{state.Y:0})"}{(state.Hanging ? " suspendu" : "")}"
          + $" | dernier choix : {tried} essayees, {dead} mortes, {stranded} jamais posees,"
          + $" {still} sur place");
    }

    private IEnumerable<Move> Sample(List<Move> moves, int count)
    {
      if (moves.Count <= count)
      {
        return moves;
      }

      return moves.OrderBy(_ => random.Next()).Take(count);
    }

    private float Median(float dt)
    {
      recent[recentAt] = dt;
      recentAt = (recentAt + 1) % recent.Length;
      recentCount = Math.Min(recentCount + 1, recent.Length);

      Array.Copy(recent, sorted, recentCount);
      Array.Sort(sorted, 0, recentCount);

      // A soixante images par seconde le jeu avance d'exactement 1. Une mediane a 0,99999
      // laissait la memoire du saut a +0,00006 au bout de six images : la simulation
      // sautait, le jeu non.
      float median = sorted[recentCount / 2];
      return Math.Abs(median - 1f) < 0.002f ? 1f : median;
    }

    private void Abort()
    {
      if (current != null)
      {
        bench.Abort();
      }

      current = null;
    }

    /// <summary>
    /// Les appuis vers le tableau du chargeur. **L'APPUI se deduit, il ne se recopie
    /// pas** : le chargeur transmet PRESSED tel quel, et le laisser a un tant que le bouton
    /// est tenu, c'est appuyer a chaque image.
    /// </summary>
    private void Write(ArcherInput input, List<int> actions)
    {
      actions[IAgentLogic.X] = input.MoveX;
      actions[IAgentLogic.Y] = input.MoveY;

      actions[IAgentLogic.JUMP_CHECK] = input.Jump ? 1 : 0;
      actions[IAgentLogic.JUMP_PRESSED] = input.Jump && !jumpWasHeld ? 1 : 0;
      jumpWasHeld = input.Jump;

      actions[IAgentLogic.DODGE_CHECK] = input.Dodge || input.DodgeHold ? 1 : 0;
      actions[IAgentLogic.DODGE_PRESSED] = input.Dodge ? 1 : 0;
    }

    /// <summary>
    /// Tirer, quand la fleche simulee rencontre un adversaire.
    ///
    /// **La visee et le deplacement partagent le meme stick.** Detourner la direction d'une
    /// image casse la figure en cours : on le fait quand meme - toucher vaut mieux que se
    /// poser au pixel - mais la figure sort alors du comptage du banc, comme un choc.
    /// </summary>
    private void Shoot(Player me, ArcherState state, ArcherInput input, List<int> actions, bool light)
    {
      // Nos fleches a declenchement : un adversaire est dans leur rayon et pas nous.
      if (Shooter.Detonate(state, world))
      {
        actions[IAgentLogic.ALT_SHOOT_CHECK] = 1;
        actions[IAgentLogic.ALT_SHOOT_PRESSED] = 1;
        detonations++;
        Logger.Detail($"[Kepler P{index + 1}] declenchement : un adversaire dans le rayon ({detonations} depuis le debut)");
        return;
      }

      if (swapCooldown > 0f)
      {
        swapCooldown -= frame;
      }

      if (shootCooldown > 0f)
      {
        shootCooldown -= frame;
        return;
      }

      if (state.Dodging || me.Arrows == null || me.Arrows.Count == 0)
      {
        return;
      }

      // En mode leger, une visee qui n'a rien trouve ne se refait pas avant trois images :
      // l'adversaire n'a pas eu le temps de se mettre a portee.
      if (aimWait > 0f)
      {
        aimWait -= frame;
        return;
      }

      // La fleche qui partira est la premiere du carquois. Si elle ne touche rien d'ici -
      // un jouet, une bombe a bout portant, une fleche qui retombe trop tot - et qu'un
      // autre type du carquois toucherait, on change de fleche au lieu de tirer.
      ArrowTypes type = me.Arrows.Arrows[0];

      if (!Shooter.Aim(state, world, type, out int ax, out int ay, out int flight) || flight > Shooter.Reach(type))
      {
        Swap(me, state, type, actions);
        aimWait = light ? AIM_WAIT : 0f;
        return;
      }

      if (ax != input.MoveX || ay != input.MoveY)
      {
        actions[IAgentLogic.X] = ax;
        actions[IAgentLogic.Y] = ay;

        if (current != null)
        {
          bench.Disturb();
        }
      }

      // CHECK et PRESSED la meme image : le jeu voit un appui, et la fleche part au
      // relachement, a l'image suivante.
      actions[IAgentLogic.SHOOT_CHECK] = 1;
      actions[IAgentLogic.SHOOT_PRESSED] = 1;

      shootCooldown = SHOOT_COOLDOWN;
      shots++;
      lastType = type;

      // On regarde ce que la fleche donne : un adversaire qui disparait ou qui clignote,
      // c'est une touche. Sinon, au bout du vol prevu, c'est un tir perdu. Une bombe ne
      // dit son mot qu'a l'explosion.
      watching = (ArrowKind.Of(type).Fused ? Math.Max(flight, ArrowKind.FuseFrames) : flight) + SHOOT_WATCH;
      watchedFoes = world.Enemies.Count;
      watchedHurt = world.HurtFoes;
      watchedFlight = flight;
      watchedArrows = me.Arrows.Count - 1;
    }

    private ArrowTypes lastType;

    /// <summary>
    /// Changer de fleche quand un AUTRE type du carquois toucherait. Le bouton fait tourner
    /// les types un par un : on appuie, et l'on regarde de nouveau a l'image d'apres.
    /// </summary>
    private void Swap(Player me, ArcherState state, ArrowTypes front, List<int> actions)
    {
      if (swapCooldown > 0f)
      {
        return;
      }

      ArrowTypes tried = front;

      foreach (ArrowTypes other in me.Arrows.Arrows)
      {
        if (other == front || other == tried)
        {
          continue;
        }

        tried = other;

        if (Shooter.Aim(state, world, other, out _, out _, out int flight) && flight <= Shooter.Reach(other))
        {
          actions[IAgentLogic.ARROW_PRESSED] = 1;
          swapCooldown = SWAP_COOLDOWN;
          swaps++;

          if (swaps % 5 == 1)
          {
            Logger.Detail($"[Kepler P{index + 1}] change de fleche : {front} ne touche rien d'ici, {other} oui ({swaps} changement(s))");
          }

          return;
        }
      }
    }

    /// <summary>Le sort du dernier tir : touche, ou perdu.</summary>
    private void Watch()
    {
      if (watching <= 0f)
      {
        return;
      }

      watching -= frame;

      bool touched = world.Enemies.Count < watchedFoes || world.HurtFoes > watchedHurt;

      if (!touched && watching > 0f)
      {
        return;
      }

      watching = 0f;

      if (touched)
      {
        hits++;
      }
      else
      {
        misses++;
      }

      if ((hits + misses) % 5 == 0)
      {
        Logger.Info($"[Kepler P{index + 1}] tirs : {hits} touches sur {hits + misses}"
            + $" | dernier ({lastType}) : impact prevu dans {watchedFlight} images, {(touched ? "touche" : "perdu")},"
            + $" {watchedArrows} fleche(s) restantes");
      }
    }

    private Player Me()
    {
      if (level == null || level.Session == null || level.Session.CurrentLevel == null)
      {
        return null;
      }

      Player me = level.Session.CurrentLevel.GetPlayer(index);
      return me != null && !me.Dead ? me : null;
    }
  }
}
