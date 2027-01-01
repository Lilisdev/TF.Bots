// JIMMY, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-jimmy @ 648a027 (VSCode/AI/PlayerInfo.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using TowerFall;

namespace TF.Bots.Core.Jimmy
{
  internal class PlayerInfo
  {
    public PlayerState state;
    public Player.PlayerStates towerFallState;
    public int X;
    public int Y;
    public bool onGround = false;
    public bool GrabEdge = false;
    public Facing Facing;
    public int NbArrows = 0;
    public bool dodgeCooldown = false;
    //HasShield
    //HasWings
    //List arrows
    public Vector2 Speed = Vector2.Zero;

    public PlayerInfo()
    {
      Reset();
    }

    public void Reset()
    {
      state = PlayerState.Idle;
      X = 0;
      Y = 0;
      onGround = false;
      GrabEdge = false;
      Speed = Vector2.Zero;
      Facing = Facing.Right;
      dodgeCooldown = false;
    }
  }

  internal enum PlayerState
  {
    Idle,
    Moving,
    Attacking,
    Jumping,
    Falling
  }
}
