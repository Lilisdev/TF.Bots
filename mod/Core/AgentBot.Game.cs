// JIMMY and KEPLER, by ebe1kenobi: what his loader and his agents say to each other. Ported from
// https://github.com/ebe1kenobi/tf-mod-fortrise-loader-ai (TFModFortRiseAI.Abstractions/IAgentLogic.cs, VSCode/AI/AgentAdapter.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using TowerFall;

namespace TF.Bots.Core;

/// <summary>An agent of his loader: each frame, a list of numbers read by these indices. Changed in the port: no keyboard to give it,
/// and <see cref="Update"/> is told how long the frame lasts (60ths of a second).</summary>
internal interface IAgentLogic
{
    const int X = 0, Y = 1, JUMP_CHECK = 2, JUMP_PRESSED = 3, DODGE_CHECK = 4, DODGE_PRESSED = 5, SHOOT_CHECK = 6, SHOOT_PRESSED = 7,
        ALT_SHOOT_CHECK = 8, ALT_SHOOT_PRESSED = 9, ARROW_PRESSED = 10;
    void Initialize(int index);
    void SetLevel(Level level);
    /// <summary>A new round, or another archer in the same level.</summary>
    void Gone();
    List<int> Update(float step);
}

/// <summary>What a brain presses anew this update, when it says so itself instead of leaving it to the buttons held before.</summary>
internal struct BotPresses { public bool Jump, Dodge, Shoot, SwapArrows, Detonate; }

/// <summary>A brain that says its own presses, its arrow changes and its detonator included (BotInput).</summary>
internal interface IPressesItself { BotPresses Presses { get; } }

/// <summary>An <see cref="IAgentLogic"/> in a match, as his loader plays it: one decision per 60 Hz frame of game time, the buttons held
/// in between (at 240 updates a second) and pressed on its first update only. It reads the level as it is now: no reaction time.</summary>
internal sealed class AgentBot : TF.Bots.IBotBrain, IPressesItself
{
    readonly IAgentLogic logic;
    Level? level;
    TF.Bots.BotButtons held;
    float accum;
    bool started, ready;

    internal AgentBot(IAgentLogic logic) => this.logic = logic;

    public BotPresses Presses { get; private set; }

    public void Reset() { held = default; Presses = default; accum = 0f; started = false; if (ready) logic.Gone(); }

    public TF.Bots.BotButtons Decide(in TF.Bots.BotView view)
    {
        if (!ready) { logic.Initialize(view.Index); ready = true; }
        if (!ReferenceEquals(level, view.Level)) { level = view.Level; logic.SetLevel(level); started = false; }
        float mult = view.TimeMult > 0f ? view.TimeMult : 1f;
        Presses = default;
        // One decision a frame, the rest of a frame counted for the next (BotFrames.Over, critique 1/1); his logic is told one frame went by.
        if (!BotFrames.Over(ref accum, mult) && started) return held;
        var a = logic.Update(started ? 1f : mult);
        started = true;
        Presses = new BotPresses
        {
            Jump = a[IAgentLogic.JUMP_PRESSED] == 1, Dodge = a[IAgentLogic.DODGE_PRESSED] == 1, Shoot = a[IAgentLogic.SHOOT_PRESSED] == 1,
            SwapArrows = a[IAgentLogic.ARROW_PRESSED] == 1, Detonate = a[IAgentLogic.ALT_SHOOT_PRESSED] == 1,
        };
        held = new TF.Bots.BotButtons
        {
            MoveX = a[IAgentLogic.X], MoveY = a[IAgentLogic.Y], Aim = new Vector2(a[IAgentLogic.X], a[IAgentLogic.Y]),
            Jump = a[IAgentLogic.JUMP_CHECK] == 1, Dodge = a[IAgentLogic.DODGE_CHECK] == 1, Shoot = a[IAgentLogic.SHOOT_CHECK] == 1,
        };
        return held;
    }
}
