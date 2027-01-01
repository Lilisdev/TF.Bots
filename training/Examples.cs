using TF.Bots.Engine;
using TfMatch;

namespace TfBots.Training;

/// <summary>What the network sees at a moment, and what happened within <see cref="Examples.Horizon"/> updates: did the enemy die, did the archer.</summary>
internal readonly record struct Example(float[] X, float EnemyDies, float IDie);

/// <summary>Received matches turned into examples: one-against-one, from both archers' sides.</summary>
internal static class Examples
{
    internal const int Horizon = 60;

    internal static IEnumerable<Example> Of(TfMatchFile m, int inputs, int horizon = Horizon)
    {
        // Two archers alone, ordinary rules: what the network was made for.
        if (m.Seats.Count != 2 || m.Variants || m.Mode == MatchMode.TeamDeathmatch) yield break;
        foreach (var r in m.Rounds)
        {
            var world = World(r);
            for (int side = 0; side < 2; side++)
            {
                int other = 1 - side;
                for (int s = 0; s < r.Snapshots.Count; s++)
                {
                    var now = r.Snapshots[s];
                    if (!now.Archers[0].Alive || !now.Archers[1].Alive) break;
                    int look = Math.Min(s + horizon / TfMatchFile.Every, r.Snapshots.Count - 1);
                    bool mine = false, theirs = false;
                    for (int k = s + 1; k <= look && !mine && !theirs; k++) { mine = !r.Snapshots[k].Archers[side].Alive; theirs = !r.Snapshots[k].Archers[other].Alive; }
                    // The recording stops with the round: past its end nothing is known, unless somebody won it.
                    if (!mine && !theirs && s + horizon / TfMatchFile.Every >= r.Snapshots.Count)
                    {
                        if (r.Winner == m.Seats[side].Index) theirs = true; else if (r.Winner == m.Seats[other].Index) mine = true; else continue;
                    }
                    yield return new Example(Input(world, now, m, side, inputs), theirs ? 1f : 0f, mine ? 1f : 0f);
                }
            }
        }
    }

    static PositionInputs World(MatchRound r)
    {
        var solid = new bool[PositionInputs.Width * PositionInputs.Height]; var thru = new bool[solid.Length];
        for (int i = 0; i < solid.Length; i++) { solid[i] = (r.Solid[i / 8] >> (i & 7) & 1) != 0; thru[i] = (r.Thru[i / 8] >> (i & 7) & 1) != 0; }
        return new PositionInputs(solid, thru);
    }

    /// <summary>The network's inputs, made by the bots' own code (PositionInputs).</summary>
    static float[] Input(PositionInputs world, MatchSnapshot now, TfMatchFile m, int side, int inputs) => world.Of(new SeenPosition(Archer(now.Archers[side]), Archer(now.Archers[1 - side]),
        now.Arrows.Select(a => new SeenArrow(a.X / 8f, a.Y / 8f, a.SpeedX / 256f, a.SpeedY / 256f, a.Owner != m.Seats[side].Index, a.Owner != m.Seats[1 - side].Index, a.Type, a.Fuse == 255 ? -1 : a.Fuse)).ToArray(),
        now.Items.Select(i => (i.X / 8f, i.Y / 8f)).ToArray(), (now.Miasma.Left, now.Miasma.Right, now.Miasma.Deadly)), inputs);

    // States as the record writes them: 2 ducks, 3 dodges.
    static SeenArcher Archer(in MatchArcher a) => new(a.X / 8f, a.Y / 8f, a.SpeedX / 256f, a.SpeedY / 256f, a.OnGround, a.State == 3, a.State == 2, a.FacesRight, a.Arrows, a.NextArrow, a.DodgeResting, a.DodgeRest);
}
