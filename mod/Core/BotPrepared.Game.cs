using TowerFall;

namespace TF.Bots.Core;

/// <summary>A brain that reads the level on the game's thread and thinks on another (<see cref="BotPrepared"/>).</summary>
internal interface IPreparesAhead
{
    /// <summary>The level's update is over: the decision the next frame needs is started now, from the level as it was left.</summary>
    void Ahead(Level level, Player me, int seat);
    BotPrepared Prepared { get; }
}
