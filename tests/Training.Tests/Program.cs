using TF.Bots.Engine;
using TfBots.Training;
using TfMatch;

int failures = 0, checks = 0;
void Check(bool ok, string what) { checks++; if (!ok) failures++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }

static ValueNetwork Net(int[] sizes, int seed)
{
    var rng = new Random(seed); int n = 0; for (int l = 0; l + 1 < sizes.Length; l++) n += sizes[l] * sizes[l + 1] + sizes[l + 1];
    var p = new float[n]; for (int i = 0; i < n; i++) p[i] = (float)(rng.NextDouble() - 0.5) * 0.6f;
    return ValueNetwork.Of(sizes, p);
}

// The gradient against differences of the cost itself.
{
    var net = Net([6, 8, 4, 2], 3); var rng = new Random(4); var x = new float[6]; for (int i = 0; i < 6; i++) x[i] = (float)rng.NextDouble();
    var e = new Example(x, 1f, 0f); var g = new float[net.Weights.Length]; new Trainer(net).Gradient(e, g, net.NewLayers(), net.NewLayers());
    double worst = 0; int alive = 0;
    for (int i = 0; i < g.Length; i++)
    {
        double At(float d) { var p = net.Weights.ToArray(); p[i] += d; return Trainer.Loss(net.With(p), [e]) * 2; }
        double real = (At(1e-3f) - At(-1e-3f)) / 2e-3;   // small: a wider step can cross a ReLU's corner
        worst = Math.Max(worst, Math.Abs(real - g[i])); if (g[i] != 0f) alive++;
    }
    Check(worst < 2e-3 && alive > g.Length / 3, $"the gradient is the cost's own slope (worst difference {worst:0.00000}, {alive} of {g.Length} weights move)");
}

// It learns a rule it did not know, on examples it did not see, the same way twice.
{
    List<Example> Draw(int n, int seed) { var rng = new Random(seed); return Enumerable.Range(0, n).Select(_ => { var x = new float[6]; for (int i = 0; i < 6; i++) x[i] = (float)rng.NextDouble(); return new Example(x, x[0] > x[1] ? 1f : 0f, x[2] > 0.5f ? 1f : 0f); }).ToList(); }
    var net = Net([6, 16, 8, 2], 5); var data = Draw(4000, 6); var fresh = Draw(1000, 7); double before = Trainer.Loss(net, fresh);
    ValueNetwork Taught() { var t = new Trainer(net, 3e-3f, 0f); var rng = new Random(8); for (int k = 0; k < 15; k++) t.Epoch(data, rng); return t.Net; }
    var a = Taught(); double after = Trainer.Loss(a, fresh);
    Check(after < before / 3, $"it learns a rule, judged on fresh examples ({before:0.000} to {after:0.000})");
    Check(a.Weights.SequenceEqual(Taught().Weights), "the same data and seed give the same network");
    var held = new Trainer(net, 3e-3f, 10f); held.Epoch(data, new Random(8)); double Far(ValueNetwork n) => n.Weights.ToArray().Zip(net.Weights.ToArray(), (p, q) => Math.Abs(p - q)).Average(); var free = new Trainer(net, 3e-3f, 0f); free.Epoch(data, new Random(8));
    Check(Far(held.Net) < Far(free.Net) / 2, "a pull keeps it near what it knew");
}

// Examples: two archers, the second dies at update 80.
{
    TfMatchFile Match(sbyte winner, MatchMode mode = MatchMode.LastManStanding, bool variants = false, bool dies = true)
    {
        var m = new TfMatchFile { ModVersion = "1", Mode = mode, Variants = variants, Seats = [new(1, 255, SeatKind.Human), new(3, 255, SeatKind.OtherBot)], Winner = winner };
        var r = new MatchRound { Winner = winner }; r.Solid[(20 * 32 + 5) / 8] |= 1 << 5;
        for (int s = 0; s < 40; s++) r.Snapshots.Add(new([new(true, 440, 1480, 384, 0, 0, 3, 0, true, false, true), new(!dies || s < 20, 1240, 1480, 0, 0, 3, 0, 0, false, false, true, true, 9)], [new(0, 3, 480, 1480, -1280, 0)], [new(true, 520, 1480)]));
        m.Rounds.Add(r); return m;
    }
    int layout = PositionInputs.Size; var got = Examples.Of(Match(1), layout).ToList();
    Check(got.Count == 40, $"one example a snapshot and a side while both live ({got.Count})");
    Check(got.Take(20).Count(e => e.EnemyDies == 1f) == 15 && got.Take(20).All(e => e.IDie == 0f), "a death is told from an update before it, no sooner");
    Check(got.Skip(20).Count(e => e.IDie == 1f) == 15 && got.Skip(20).All(e => e.EnemyDies == 0f), "from the other side it is one's own");
    var x = got[0].X; var y = got[20].X; int pair = 2 * PositionInputs.ArcherSize;
    Check(Math.Abs(x[0] - 55f / 320f) < 1e-5 && Math.Abs(x[2] - 0.5f) < 1e-5 && x[10] == 1f && x[14] == 1f, "position, speed, facing and arrows are where the bots' own code puts them");
    Check(Math.Abs(x[pair] - 100f / 160f) < 1e-5 && Math.Abs(y[pair] + 100f / 160f) < 1e-5 && x[PositionInputs.ArcherSize + 5] == 1f && x[PositionInputs.ArcherSize + 8] == 1f, "the enemy is seen from each side, its dodge too");
    int arrow = pair + 10 + 16; Check(x[arrow] == 1f && x[arrow + 5] == 1f && x[arrow + 6] == 0f && y[arrow + 5] == 0f && y[arrow + 6] == 1f, "an arrow hurts whoever did not shoot it");
    Check(x[19] == 1f && Math.Abs(x[20] - 10f / 160f) < 1e-5, "the nearest chest is seen");
    Check(!Examples.Of(Match(1, variants: true), layout).Any() && !Examples.Of(Match(1, MatchMode.TeamDeathmatch), layout).Any(), "matches with variants or teams teach nothing");
    var open = Examples.Of(Match(-1, dies: false), layout).ToList(); Check(open.Count == 2 * 25 && open.All(e => e.IDie == 0f && e.EnemyDies == 0f), $"the end of a round nobody won is not taken for survival ({open.Count})");
    // Snapshots are 4 updates apart: a death at snapshot 20 is told from 7 snapshots before with 28 updates, from the start with 120.
    int Told(int h) => Examples.Of(Match(1), layout, h).Take(20).Count(e => e.EnemyDies == 1f);
    Check(Told(60) == 15 && Told(28) == 7 && Told(120) == 20, $"another horizon tells the death from further or nearer ({Told(28)}, {Told(60)}, {Told(120)})");
    Check(Look.Order([(0.9f, true), (0.8f, true), (0.1f, false)]) == 1 && Look.Order([(0.1f, true), (0.9f, false)]) == 0, "who dies: always right is 1, always wrong 0");
    Check(Look.Order([(0.5f, true), (0.5f, false), (0.5f, false)]) == 0.5 && Look.Order([(0.5f, true), (0.2f, false), (0.7f, false), (0.5f, false)]) == 0.5, "who dies: a tie counts for half");
    Check(Math.Abs(Look.Spread([1f, 3f]) - 1) < 1e-9 && Look.Spread([2f, 2f]) == 0, "values spread: 1 around 2 is 1, all the same is 0");
    Check(double.IsNaN(Look.Order([(0.5f, true)])), "who dies: nothing to compare gives no figure");
    var judges = Enumerable.Range(0, 2000).Count(k => TfBots.Training.Program.Judges(new TfMatchFile { Id = new Guid(k, 0, 0, new byte[8]) })); Check(judges is > 320 and < 480, $"about one match in five only judges ({judges} of 2000)");
}
Console.WriteLine($"{checks - failures}/{checks} checks passed"); return failures == 0 ? 0 : 1;
