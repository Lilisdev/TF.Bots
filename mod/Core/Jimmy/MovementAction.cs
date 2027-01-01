// JIMMY, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-jimmy @ 648a027 (VSCode/AI/MovementAction.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Monocle;
using TowerFall;
using static TowerFall.Arrow;
using static TowerFall.Player;

namespace TF.Bots.Core.Jimmy
{
  internal class MovementAction
  {
    public string Name;                        // nom du mouvement pour debug
    public List<MovementPhase> Phases;         // phases du mouvement
    public Func<Point, AILogic, bool> Condition; // condition pour lancer le mouvement
    public Func<Point, AILogic, List<Point>> ResultPositions;   // position finale approximative
    public float Cost;                          // coût du mouvement (temps total)
                                                // Nouvelle propriété :
    public Point StartPoint;
    public Vector2 StartPosition;

    public MovementAction(string name)
    {
      Name = name;
      Phases = new List<MovementPhase>();
    }

    public MovementAction AddPhase(MovementPhase phase)
    {
      Phases.Add(phase);
      return this;
    }

    // calcule le coût total du mouvement (par défaut somme des durées)
    public void CalculateCost()
    {
      Cost = 0f;
      foreach (var phase in Phases)
      {
        Cost += phase.Duration;
      }
    }
  }
}
