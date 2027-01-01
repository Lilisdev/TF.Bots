// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/Bench.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;
using System.Text;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// Le banc des FIGURES : ou la simulation dit qu'une figure se pose, contre ou elle se
  /// pose vraiment.
  ///
  /// C'est la question de l'etape 2, et c'est exactement ce que l'etape 3 consommera :
  /// le graphe de deplacements ne retiendra de chaque figure que son point de pose, son
  /// cout en images et sa vitesse d'arrivee. Une figure dont la pose est juste a deux
  /// pixels pres est une arete sur laquelle on peut compter.
  ///
  /// **Chaque figure part de l'etat reel, vitesse comprise** : l'agent enchaine sans
  /// s'arreter, si bien que les departs lances, en l'air apres un rebond ou suspendus
  /// sont mesures autant que les departs arretes. C'etait tout le defaut de Jimmy.
  /// </summary>
  internal sealed class Bench
  {
    /// <summary>Une pose a moins de deux pixels est une pose reussie.</summary>
    private const float GOOD = 2f;

    /// <summary>Un bilan toutes les vingt figures.</summary>
    private const int REPORT = 20;

    /// <summary>Au-dela, la pose est ratee et l'on detaille pourquoi, image par image.</summary>
    private const float MISS = 6f;

    /// <summary>Detail limite par salle : quelques cas suffisent, le journal doit rester lisible.</summary>
    private const int DUMPS_PER_ROOM = 5;

    private const int DUMP_FRAMES = 45;

    /// <summary>Un saut de vitesse que nul appui ne produit : c'est qu'on a ete touche.</summary>
    private const float SHOCK = 2.5f;

    /// <summary>Encore au bon endroit quand la vitesse saute : la figure allait bien jusque-la.</summary>
    private const float SHOCK_GAP = 3f;

    public int Owner;

    private bool running;
    private Outcome plan;
    private ArcherState start;
    private int sent;
    private float pathSum;
    private float pathMax;
    private int pathCount;

    /// <summary>Les etats reels de la figure en cours, image par image, depart compris.</summary>
    private readonly List<ArcherState> real = new List<ArcherState>(160);
    private bool disturbed;
    private bool byShot;
    private bool unmeasured;
    private int shocks;
    private int dumps;

    private readonly Dictionary<string, Summary> summaries = new Dictionary<string, Summary>();
    private int done;

    public void Reset()
    {
      running = false;
      dumps = 0;
    }

    public void Start(ArcherState from, Outcome predicted)
    {
      running = true;
      plan = predicted;
      start = from;
      sent = 0;
      pathSum = 0f;
      pathMax = 0f;
      pathCount = 0;

      // L'etat de depart est deja observe quand la figure commence : sans lui, la liste
      // restait decalee d'une image et ne se remplissait jamais.
      real.Clear();
      real.Add(from);
      disturbed = false;
      byShot = false;
      unmeasured = false;
    }

    /// <summary>L'etat reel de cette image, contre la trajectoire prevue. AVANT les appuis.</summary>
    public void Observe(ArcherState state, IWorld world)
    {
      if (!running)
      {
        return;
      }

      if (real.Count == sent)
      {
        real.Add(state);
      }

      if (plan.Path == null || sent >= plan.Path.Length)
      {
        return;
      }

      float gap = Gap(plan.Path[sent], state, world);

      // **Un choc exterieur, ce n'est pas une erreur de physique.** Une fleche, une
      // explosion, un bloc de verre qui eclate : la vitesse saute d'un coup alors que la
      // position colle encore. La figure ne compte plus - ni au banc, ni comme dementi.
      float shockX = Math.Abs(state.SpeedX - plan.Path[sent].SpeedX);
      float shockY = Math.Abs(state.SpeedY - plan.Path[sent].SpeedY);

      if (gap <= SHOCK_GAP && (shockX > SHOCK || shockY > SHOCK))
      {
        disturbed = true;
      }

      pathSum += gap;
      pathMax = Math.Max(pathMax, gap);
      pathCount++;
    }

    /// <summary>
    /// La figure en cours a ete perturbee volontairement - un tir qui detourne la
    /// direction : elle ne compte plus, comme un choc.
    /// </summary>
    public void Disturb()
    {
      disturbed = true;
      byShot = true;
    }

    /// <summary>
    /// La figure en cours est un reflexe : elle se joue contre une fleche, qui fige
    /// l'archer quand il l'attrape. Sa pose ne dit rien de la physique - ni compte, ni
    /// dementi, ni ligne au journal.
    /// </summary>
    public void Unmeasured()
    {
      unmeasured = true;
    }

    /// <summary>Un appui de plus envoye. APRES les avoir choisis.</summary>
    public void Sent()
    {
      if (running)
      {
        sent++;
      }
    }

    /// <summary>La figure s'est posee pour de vrai : on compare la pose.</summary>
    /// <returns>L'ecart de pose en pixels (0 si aucune figure n'etait suivie).</returns>
    public float Land(ArcherState real, int frames, IWorld world)
    {
      if (!running)
      {
        return 0f;
      }

      running = false;

      if (unmeasured)
      {
        return 0f;
      }

      float gap = Gap(plan.End, real, world);
      int late = frames - plan.Frames;

      if (disturbed)
      {
        shocks++;
        Logger.Detail($"[Kepler P{Owner + 1}] {plan.Move} perturbee par {(byShot ? "un tir" : "un choc (fleche, explosion)")} :"
            + $" posee a {gap:0} px de la prevision, hors comptage ({shocks} depuis le debut)");
        return 0f;
      }

      Summary summary = SummaryOf(plan.Move.Family);

      summary.Runs++;
      summary.GapSum += gap;
      summary.Worst = Math.Max(summary.Worst, gap);
      summary.FrameSum += Math.Abs(late);

      if (gap <= GOOD)
      {
        summary.Good++;
      }

      Logger.Detail($"[Kepler P{Owner + 1}] {plan.Move} depuis v({start.SpeedX:0.00},{start.SpeedY:0.00})"
          + $"{Where(start)} : prevu {Pos(plan.End)} en {plan.Frames} im. | reel {Pos(real)} en {frames} im."
          + $" | pose a {gap:0.0} px, {late:+0;-0;0} im. | trajet moyen {Mean():0.00} max {pathMax:0.0}");

      if (gap > MISS)
      {
        Dump(real, world);
      }

      Tick();
      return gap;
    }

    /// <summary>La figure ne s'est pas posee dans le temps imparti.</summary>
    public void Lost(int frames, ArcherState now, IWorld world)
    {
      if (!running)
      {
        return;
      }

      running = false;

      if (unmeasured)
      {
        return;
      }

      if (disturbed)
      {
        shocks++;
        Logger.Detail($"[Kepler P{Owner + 1}] {plan.Move} perturbee par {(byShot ? "un tir" : "un choc")}, jamais posee, hors comptage");
        return;
      }

      SummaryOf(plan.Move.Family).Lost++;

      Logger.Detail($"[Kepler P{Owner + 1}] {plan.Move} : prevu posee en {plan.Frames} im.,"
          + $" toujours en l'air apres {frames} | trajet moyen {Mean():0.00} max {pathMax:0.0}");

      Dump(now, world);
      Tick();
    }

    /// <summary>
    /// Le detail d'une pose ratee : image par image, ce qui etait appuye, l'etat prevu et
    /// l'etat reel - position, vitesse, drapeaux - puis le decor autour. C'est ce qui dit
    /// A QUELLE IMAGE la simulation et le jeu se separent, et dans quel etat.
    /// </summary>
    private void Dump(ArcherState end, IWorld world)
    {
      if (!Logger.Verbose || dumps >= DUMPS_PER_ROOM || plan.Path == null)
      {
        return;
      }

      dumps++;

      var text = new StringBuilder($"[Kepler P{Owner + 1}] detail de {plan.Move}"
          + " (drapeaux : G sol, K accroupi, D esquive, S glissade, H suspendu, r recharge ; ! = ecart > 1 px) :");

      int frames = Math.Min(DUMP_FRAMES, Math.Max(plan.Path.Length, real.Count));

      for (int f = 0; f < frames; f++)
      {
        ArcherState? p = f < plan.Path.Length ? plan.Path[f] : null;
        ArcherState? r = f < real.Count ? real[f] : null;
        bool apart = p.HasValue && r.HasValue && Gap(p.Value, r.Value, world) > 1f;

        text.Append($"\n  {(apart ? '!' : ' ')}{f:00} {Keys(plan.Move.At(f))} | prevu {State(p)} | reel {State(r)}");
      }

      if (world is WorldSnapshot snapshot)
      {
        float left = Math.Min(start.X, Math.Min(plan.End.X, end.X)) - 30f;
        float right = Math.Max(start.X, Math.Max(plan.End.X, end.X)) + 30f;
        float top = Math.Min(start.Y, Math.Min(plan.End.Y, end.Y)) - 30f;
        float bottom = Math.Max(start.Y, Math.Max(plan.End.Y, end.Y)) + 20f;

        text.Append("\n").Append(snapshot.Map(left, top, right, bottom,
            (start.X, start.Y, 'o'), (plan.End.X, plan.End.Y, 'P'), (end.X, end.Y, 'R')));
        text.Append("\n  o depart, P pose prevue, R etat reel");
      }

      Logger.Info(text.ToString());
    }

    private static string Keys(ArcherInput i)
    {
      return $"{(i.MoveX < 0 ? "<" : i.MoveX > 0 ? ">" : " ")}{(i.MoveY < 0 ? "^" : i.MoveY > 0 ? "v" : " ")}"
          + $"{(i.Jump ? "J" : " ")}{(i.Dodge ? "E" : i.DodgeHold ? "e" : " ")}";
    }

    private static string State(ArcherState? state)
    {
      if (!state.HasValue)
      {
        return "-".PadRight(34);
      }

      ArcherState s = state.Value;
      string flags = $"{(s.OnGround ? "G" : "")}{(s.Ducking ? "K" : "")}{(s.Dodging ? "D" : "")}"
          + $"{(s.Sliding ? "S" : "")}{(s.Hanging ? "H" : "")}{(s.DodgeCooldown > 0f && !s.Dodging ? "r" : "")}";

      return $"({s.X,3:0},{s.Y,3:0}) v({s.SpeedX,5:0.00},{s.SpeedY,5:0.00}) {flags,-4}";
    }

    /// <summary>Interrompue - mort, fin de manche. Rien a en conclure.</summary>
    public void Abort()
    {
      if (running && !unmeasured)
      {
        Logger.Detail($"[Kepler P{Owner + 1}] {plan.Move} interrompue a l'image {sent}");
      }

      running = false;
    }

    private void Tick()
    {
      if (++done % REPORT != 0)
      {
        return;
      }

      var line = new StringBuilder($"[Kepler P{Owner + 1}] bilan des poses ({done} figures) :");
      int runs = 0;
      int good = 0;

      foreach (var pair in summaries)
      {
        Summary s = pair.Value;

        if (s.Runs + s.Lost == 0)
        {
          continue;
        }

        runs += s.Runs;
        good += s.Good;

        line.Append($" | {pair.Key} x{s.Runs}"
            + (s.Runs > 0 ? $" a 2 px {100 * s.Good / s.Runs} %, moyen {s.GapSum / s.Runs:0.0}, pire {s.Worst:0.0},"
                + $" images +/-{(float)s.FrameSum / s.Runs:0.0}" : "")
            + (s.Lost > 0 ? $", {s.Lost} perdue(s)" : ""));
      }

      if (runs > 0)
      {
        line.Append($" | TOTAL a 2 px {100 * good / runs} %");
      }

      Logger.Info(line.ToString());
    }

    private Summary SummaryOf(string family)
    {
      if (!summaries.TryGetValue(family, out Summary summary))
      {
        summary = new Summary();
        summaries[family] = summary;
      }

      return summary;
    }

    private float Mean()
    {
      return pathCount > 0 ? pathSum / pathCount : 0f;
    }

    private static string Pos(ArcherState s)
    {
      return $"({s.X:0},{s.Y:0}){Where(s)}";
    }

    private static string Where(ArcherState s)
    {
      if (s.Hanging)
      {
        return " suspendu";
      }

      if (s.Dodging)
      {
        return " esquive";
      }

      return s.OnGround ? " sol" : " air";
    }

    private static float Gap(ArcherState a, ArcherState b, IWorld world)
    {
      float dx = b.X - a.X;
      float dy = b.Y - a.Y;

      if (world is WorldSnapshot snapshot)
      {
        dx = snapshot.DiffX(a.X, b.X);
        dy = snapshot.DiffY(a.Y, b.Y);
      }

      return (float)Math.Sqrt(dx * dx + dy * dy);
    }

    private sealed class Summary
    {
      public int Runs;
      public int Good;
      public int Lost;
      public float GapSum;
      public float Worst;
      public int FrameSum;
    }
  }
}
