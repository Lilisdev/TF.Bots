// JIMMY, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-jimmy @ 648a027 (VSCode/AI/ArrowInfo.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using TowerFall;
using static TowerFall.Arrow;

namespace TF.Bots.Core.Jimmy
{
  internal class ArrowInfo
  {
    public ArrowStates state = ArrowStates.Shooting;
    public ArrowTypes type = ArrowTypes.Normal;
    public bool isCollectible = false;
    public int X = 0;
    public int Y = 0;
    public Vector2 Speed = Vector2.Zero;
    public Vector2 Position = Vector2.Zero;

    public ArrowInfo()
    {
    }

    public void Reset()
    {
    }
  }
}
