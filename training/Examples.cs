using Microsoft.Xna.Framework;
using TF.Bots.Core;
using TfMatch;

namespace TfBots.Training;

/// <summary>What the network sees at a moment, and what happened within <see cref="Examples.Horizon"/> updates: did the enemy die, did the archer.</summary>
internal readonly record struct Example(float[] X, float EnemyDies, float IDie);

/// <summary>Received matches turned into examples: one-against-one, from both archers' sides.</summary>
internal static class Examples
{
    internal const int Horizon = 60;

    internal static IEnumerable<Example> Of(TfMatchFile m, ValueLayout layout, int horizon = Horizon)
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
                    yield return new Example(Input(world, now, m, side, layout), theirs ? 1f : 0f, mine ? 1f : 0f);
                }
            }
        }
    }

    static BotWorld World(MatchRound r)
    {
        var solid = new bool[BotWorld.W * BotWorld.H]; var thru = new bool[solid.Length];
        for (int i = 0; i < solid.Length; i++) { solid[i] = (r.Solid[i / 8] >> (i & 7) & 1) != 0; thru[i] = (r.Thru[i / 8] >> (i & 7) & 1) != 0; }
        return new BotWorld(solid, thru);
    }

    /// <summary>The network's inputs, made by the bots' own code (ValueFeatures).</summary>
    internal static float[] Input(BotWorld world, MatchSnapshot now, TfMatchFile m, int side, ValueLayout layout)
    {
        var x = new float[layout.Size]; int other = 1 - side;
        if (now.Miasma is { Left: 0, Right: 0 }) world.ClearMiasma(); else world.SetMiasma(now.Miasma.Left, now.Miasma.Right, now.Miasma.Deadly);
        SimArcher me = Archer(now.Archers[side]), foe = Archer(now.Archers[other]);
        bool hm = Nearest(now, me.Pos, out var am), hf = Nearest(now, foe.Pos, out var af);
        ValueFeatures.Archer(x, world, me, 0, hm, am, layout.V2, (ArrowKind)now.Archers[side].NextArrow);
        ValueFeatures.Archer(x.AsSpan(layout.ArcherSize), world, foe, 0, hf, af, layout.V2, (ArrowKind)now.Archers[other].NextArrow);
        var arrows = now.Arrows.Select(a => new ValueArrow
        {
            Pos = new Vector2(a.X / 8f, a.Y / 8f), Vel = new Vector2(a.SpeedX / 256f, a.SpeedY / 256f), HurtsMe = a.Owner != m.Seats[side].Index, HurtsFoe = a.Owner != m.Seats[other].Index,
            Kind = (ArrowKind)a.Type, Fuse = a.Fuse == 255 ? -1 : a.Fuse,
        }).ToArray();
        var bombs = now.Arrows.Where(a => a.Fuse != 255).Select(a => new ValueHazard { Pos = new Vector2(a.X / 8f, a.Y / 8f), Frames = a.Fuse }).ToArray();
        ValueFeatures.Pair(x.AsSpan(2 * layout.ArcherSize), world, me, foe, arrows, bombs, default, layout.V2);
        return x;
    }

    static SimArcher Archer(in MatchArcher a) => new()
    {
        Pos = new Vector2(a.X / 8f, a.Y / 8f), Speed = new Vector2(a.SpeedX / 256f, a.SpeedY / 256f), OnGround = a.OnGround, Dodging = a.State == 3, Ducking = a.State == 2,
        Facing = a.FacesRight ? 1 : -1, Arrows = a.Arrows, DodgeCooldown = a.DodgeResting, CooldownLeft = Math.Min(a.DodgeRest, (byte)BotSim.DodgeCooldownTime),
    };

    static bool Nearest(MatchSnapshot now, Vector2 from, out Vector2 at)
    {
        at = default; float best = float.MaxValue;
        foreach (var i in now.Items) { var p = new Vector2(i.X / 8f, i.Y / 8f); float d = ArrowPath.Distance(from, p); if (d < best) { best = d; at = p; } }
        return best < float.MaxValue;
    }
}
