// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/Landing.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;

namespace TF.Bots.Core.Kepler
{
  /// <summary>Ce qu'une figure donne, jouee depuis un etat.</summary>
  internal struct Outcome
  {
    public Move Move;

    /// <summary>Posee - au sol, ou suspendue a un rebord - avant la limite.</summary>
    public bool Landed;

    public bool Dead;

    /// <summary>Images jusqu'a la pose : le COUT de la figure, pour la recherche de chemin.</summary>
    public int Frames;

    /// <summary>L'etat a la pose - position ET vitesse : on n'arrive pas pareil en courant.</summary>
    public ArcherState End;

    /// <summary>Sauts muraux effectivement faits pendant la figure.</summary>
    public int WallJumps;

    /// <summary>Etats image par image, depart compris. Seulement si on l'a demande.</summary>
    public ArcherState[] Path;
  }

  /// <summary>
  /// OU une figure mene, et en combien d'images : la question a laquelle Jimmy repondait
  /// par un nombre ecrit a la main, et a laquelle Kepler repond en rejouant la physique.
  ///
  /// **"Pose", c'est au sol ou suspendu, hors esquive, une fois la partie ecrite jouee.**
  /// Suspendu compte : c'est un endroit d'ou l'on repart, et Jimmy avait ses figures de
  /// rebord. Mais pas avant la fin de la partie ecrite - un saut est au sol a sa premiere
  /// image, et il ne s'est pas pose pour autant.
  /// </summary>
  internal static class Landing
  {
    /// <param name="maxFrames">
    /// Au-dela, la figure est jugee jamais posee. Le graphe en prend moins que le jeu : une
    /// arete d'une seconde et demie ne sert a rien, et ce sont les chutes sans fin qui
    /// coutent le plus cher a simuler. Une figure non posee rend en <c>Frames</c> les
    /// images simulees.
    /// </param>
    public static Outcome Simulate(ArcherState start, Move move, IWorld world, float dt, bool keepPath,
        int maxFrames = Moves.MaxFrames)
    {
      List<ArcherState> path = keepPath ? new List<ArcherState>(64) { start } : null;

      var outcome = new Outcome { Move = move };
      ArcherState s = start;

      // Parti d'une zone mortelle - sous un bloc qui va tomber, sur le trajet d'un bloc
      // qui va partir : on juge la figure a ce qu'elle fait APRES en etre sortie.
      s.Escaping = world.IsDeadly(start.X, start.Y);
      outcome.Frames = maxFrames;

      for (int f = 0; f < maxFrames; f++)
      {
        s = ArcherPhysics.Step(s, move.At(f), world, dt);

        // Un saut mural pose l'elan force a sa valeur pleine dans l'image meme.
        if (s.AutoMove != 0 && s.AutoMoveLeft == ArcherPhysics.AutoMoveWallJump)
        {
          outcome.WallJumps++;
        }

        path?.Add(s);

        if (s.Dead)
        {
          outcome.Dead = true;
          outcome.Frames = f + 1;
          break;
        }

        if (f + 1 >= move.Script.Length && Settled(s))
        {
          outcome.Landed = true;
          outcome.Frames = f + 1;
          break;
        }
      }

      outcome.End = s;
      outcome.Path = path?.ToArray();
      return outcome;
    }

    /// <summary>
    /// Pose : suspendu, ou au sol SANS monter - et plus en esquive.
    ///
    /// **"Sans monter" est pour le vrai archer.** Le jeu calcule OnGround en TETE de sa
    /// mise a jour : juste apres un saut, il vaut encore vrai alors que l'archer s'envole
    /// a -3,2. La troisieme partie d'entrainement a vu des sauts "poses en une image" a
    /// quarante pixels de leur vraie pose.
    /// </summary>
    ///
    /// **Et "sans monter", c'est au-dessus de -0,02, comme le jeu** (<c>Speed.Y > -0.02f</c>
    /// pour la grace), pas "positif ou nul". Une esquive vers la GAUCHE part d'un angle :
    /// sin(pi) en flottant laisse une vitesse verticale de -0,0000001. Tous les hypers vers
    /// la gauche restaient "jamais poses" et filaient a pleine vitesse jusqu'au vide ; vers
    /// la droite, sin(0) vaut zero et tout marchait.
    public static bool Settled(ArcherState s)
    {
      return !s.Dodging && (s.Hanging || (s.OnGround && s.SpeedY > -0.02f));
    }

    /// <summary>
    /// Une variante qui vaut d'etre jouee depuis cet etat : elle se pose vivante, elle a
    /// fait ce que sa famille promet, et elle a mene quelque part.
    /// </summary>
    public static bool Useful(ArcherState start, Outcome outcome, IWorld world)
    {
      if (!outcome.Landed || outcome.Dead)
      {
        return false;
      }

      if (outcome.Move.NeedsWall && outcome.WallJumps == 0)
      {
        return false;
      }

      float dx = world is WorldSnapshot w ? w.DiffX(start.X, outcome.End.X) : outcome.End.X - start.X;
      float dy = world is WorldSnapshot w2 ? w2.DiffY(start.Y, outcome.End.Y) : outcome.End.Y - start.Y;

      return dx * dx + dy * dy >= 100f;
    }
  }
}
