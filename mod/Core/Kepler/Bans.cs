// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/AI/Bans.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;

namespace TF.Bots.Core.Kepler
{
  /// <summary>
  /// Les figures que le JEU a dementies, interdites un moment depuis l'endroit ou elles ont
  /// rate.
  ///
  /// La simulation est juste a 97 %, pas a 100 : un bloc qu'elle ne voit pas, un pas de
  /// temps a la frontiere. Quand elle se trompe, elle se trompe DE LA MEME FACON a chaque
  /// fois, et Kepler rejouait la meme figure indefiniment - une esquive contre un mur, un
  /// aller-retour au bord d'un vide. Une figure posee a plus de six pixels de la prevision
  /// (ou jamais posee) n'est plus proposee depuis ce meme endroit pendant dix secondes.
  /// </summary>
  internal sealed class Bans
  {
    /// <summary>Au-dela, la pose est un dementi.</summary>
    public const float MISS = 6f;

    /// <summary>Meme endroit : a moins de six pixels, et meme etat (suspendu ou non).</summary>
    private const float NEAR = 6f;

    private const int DURATION = 600;

    private readonly List<(Move Move, float X, float Y, bool Hanging, int Until)> list =
        new List<(Move, float, float, bool, int)>();

    private int now;

    public int Count => list.Count;

    public void Clear()
    {
      list.Clear();
    }

    /// <summary>Une image de plus : les interdits expires tombent.</summary>
    public void Tick()
    {
      now++;

      if (list.Count > 0)
      {
        list.RemoveAll(ban => ban.Until <= now);
      }
    }

    public void Add(Move move, ArcherState from)
    {
      list.Add((move, from.X, from.Y, from.Hanging, now + DURATION));
    }

    /// <summary>Lecture seule : sure depuis plusieurs coeurs tant qu'on n'ajoute rien.</summary>
    public bool Has(Move move, ArcherState state, IWorld world)
    {
      for (int i = 0; i < list.Count; i++)
      {
        var ban = list[i];

        if (ban.Move == move && ban.Hanging == state.Hanging
            && Math.Abs(Diff(world, ban.X, state.X, true)) <= NEAR
            && Math.Abs(Diff(world, ban.Y, state.Y, false)) <= NEAR)
        {
          return true;
        }
      }

      return false;
    }

    private static float Diff(IWorld world, float a, float b, bool horizontal)
    {
      if (world is WorldSnapshot snapshot)
      {
        return horizontal ? snapshot.DiffX(a, b) : snapshot.DiffY(a, b);
      }

      return b - a;
    }
  }
}
