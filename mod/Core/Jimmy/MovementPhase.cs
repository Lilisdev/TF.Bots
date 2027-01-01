// JIMMY, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-jimmy @ 648a027 (VSCode/AI/MovementPhase.cs).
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
  internal class MovementPhase
  {
    public float Duration;
    public int MoveX;
    public int MoveY;
    public bool Jump;
    public bool Dash;
    public Vector2 AimAxis;
    public Func<AILogic, Point, Vector2, bool> Condition; // <- modifié
    public Func<AILogic, Point, Vector2, bool> EndCondition; // <- modifié

    public MovementPhase(
        float duration,
        int moveX = 0,
        int moveY = 0,
        bool jump = false,
        bool dash = false,
        Func<AILogic, Point, Vector2, bool> condition = null,
        Func<AILogic, Point, Vector2, bool> endCondition = null)
    {
      Duration = duration;
      MoveX = moveX;
      MoveY = moveY;
      Jump = jump;
      Dash = dash;
      AimAxis = Vector2.Zero;
      Condition = condition;
      EndCondition = endCondition;
    }

    public bool IsFinished(AILogic ai, Point startPoint, Vector2 startPosition, float timer)
    {
      if (EndCondition != null && EndCondition(ai, startPoint, startPosition))
        return true;
      return timer <= 0f;
    }
  }

}
