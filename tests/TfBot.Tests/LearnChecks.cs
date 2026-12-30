using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using TfBot;
using static TfBot.Tests.Program;

namespace TfBot.Tests;

/// <summary>TfBotLearn's checks (docs/tfbot.md, "Learning the search weights"): determinism, every weight
/// in its range, the state through save and reload, convergence on a synthetic noisy objective, and
/// crash safety (an interrupted save leaves a readable live copy and a usable state).</summary>
static class LearnChecks
{
    static readonly DateTimeOffset Clock = new(2026, 12, 17, 4, 0, 0, TimeSpan.Zero);

    public static void Run()
    {
        string root = Path.Combine(Path.GetTempPath(), "tfbot-learn-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(root);
            Determinism(root);
            Clamping(root);
            RoundTrip(root);
            Convergence();
            CrashSafety(root);
            Refusals(root);
            Switches(root);
            KeptFolder();
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>A browser keeps only /Saves between two loads (the page copies nothing else back): the live copies go there,
    /// outside the folder of installed updates, or a learned generation would be taken for one.</summary>
    static void KeptFolder()
    {
        string web = TF.Bots.BotFiles.LiveFolder("/Bots", true);
        Check(web.StartsWith("/Saves/", StringComparison.Ordinal) && !web.StartsWith("/Saves/TF.Bots/Updates", StringComparison.Ordinal), "learn: a browser keeps the live copies in the game's saves");
        Check(TF.Bots.BotFiles.LiveFolder("Bots", false) == Path.Combine("Bots", ".live"), "learn: elsewhere they stay beside the player's bots");
    }

    /// <summary>A learning search bot whose brain.params lists <paramref name="ps"/>.</summary>
    static string Place(string root, string name, Dictionary<string, double> ps, int saveEvery = 1, int keepEvery = 5)
    {
        var m = Learner(keepEvery);
        m["learning"] = new JsonObject { ["mode"] = "online", ["save_every_games"] = saveEvery, ["keep_every"] = keepEvery };
        var p = new JsonObject();
        foreach (var (k, v) in ps) p[k] = v;
        ((JsonObject)m["brain"]!)["params"] = p;
        string dir = Path.Combine(root, name);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "learner.tfbot");
        File.WriteAllBytes(path, TfBotWriter.Pack(m, SearchFiles()));
        return path;
    }

    static readonly Dictionary<string, double> ThreeWeights = new() { ["Kill"] = 2500, ["KeepAway"] = 0.7, ["Margin"] = 112.79 };

    static TfBotLive Open(string path) => TfBotLive.Open(path, Path.Combine(Path.GetDirectoryName(path)!, ".live"), () => Clock);

    /// <summary>A fixed but uneven sequence of results.</summary>
    static TfBotGameResult ResultOf(int game) => (game * 7 % 5) switch { 0 or 3 => TfBotGameResult.Win, 1 => TfBotGameResult.Draw, _ => TfBotGameResult.Loss };

    static string Show(IReadOnlyDictionary<string, float> ps) => string.Join(",", ps.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + k.Value.ToString("R")));

    static void Determinism(string root)
    {
        var settings = new TfBotSpsaSettings { GamesPerSide = 2 };
        List<string> Trace(string name)
        {
            var learn = TfBotLearn.Open(Open(Place(root, name, ThreeWeights)), settings);
            var t = new List<string>();
            for (int g = 0; g < 24; g++) { t.Add(Show(learn.ParamsForNextGame())); learn.Report(ResultOf(g)); }
            t.Add(Convert.ToHexString(learn.Live.Current.FileBytes[TfBotLearn.StateEntry]));
            t.Add(learn.Live.Current.IdentityHash);
            return t;
        }
        var a = Trace("det-a"); var b = Trace("det-b");
        Check(a.SequenceEqual(b) && a.Distinct().Count() > 4, "learn: the same file and results give the same weights, learn.json and identity, game after game");
        var learn = TfBotLearn.Open(Open(Place(root, "det-c", ThreeWeights)), settings);
        var first = Show(learn.ParamsForNextGame());
        Check(first == Show(learn.ParamsForNextGame()) && first != Show(learn.Estimate), "learn: ParamsForNextGame gives the same point until Report, a perturbed point (not θ)");
    }

    static void Clamping(string root)
    {
        // Weights at their range's ends, a large gain: every point played and every saved θ stays in range,
        // and every saved generation reads back.
        var edges = new Dictionary<string, double> { ["Kill"] = 5000, ["KeepAway"] = 0, ["Death"] = -20000, ["LineNear"] = 320, ["Centre"] = 0.25 };
        var learn = TfBotLearn.Open(Open(Place(root, "clamp", edges)), new TfBotSpsaSettings { GamesPerSide = 1, Gain = 1, MaxStep = 1, Perturbation = 0.4 });
        bool inRange = true, readsBack = true;
        string current = Path.Combine(learn.Live.Directory!, TfBotLive.CurrentName);
        int moved = 0;
        for (int g = 0; g < 60; g++)
        {
            var ps = learn.ParamsForNextGame();
            inRange &= InRange(ps);
            var saved = learn.Report(g % 3 == 0 ? TfBotGameResult.Loss : TfBotGameResult.Win);
            if (saved == null) { readsBack = false; continue; }
            var reread = TfBotReader.Read(current);
            readsBack &= reread.IdentityHash == saved.IdentityHash && reread.Lineage!.Generation == g + 1;
            inRange &= InRange(reread.Brain.Params);
            if (Show(reread.Brain.Params) != Show(learn.Live.Placed.Brain.Params)) moved++;
        }
        Check(inRange && moved > 0, $"learn: weights at their bounds with a large gain stay in their ranges (points played and saved θ; θ moved in {moved} of 60 generations)");
        Check(readsBack, "learn: every saved generation is read again by the reader (save_every_games 1: one generation a game)");
    }

    /// <summary>A bot's rules stay its rules while it learns: in every game played and every generation saved.</summary>
    static void Switches(string root)
    {
        var ps = new Dictionary<string, double>(ThreeWeights) { ["NoShoot"] = 1, ["NoJump"] = 1, ["NoPlainDodge"] = 1, ["Acrobat"] = 1, ["Skate"] = 1, ["HyperOnly"] = 0, ["AdaptiveReplies"] = 4 };
        var learn = TfBotLearn.Open(Open(Place(root, "switches", ps)), new TfBotSpsaSettings { GamesPerSide = 1, Gain = 1 });
        bool kept = true, moved = false;
        string start = Show(learn.ParamsForNextGame());
        for (int g = 0; g < 20; g++)
        {
            var played = learn.ParamsForNextGame();
            moved |= Show(played) != start;
            var saved = learn.Report(ResultOf(g))!.Brain.Params;
            foreach (var p in new[] { played, saved }) kept &= p["NoShoot"] == 1f && p["NoJump"] == 1f && p["NoPlainDodge"] == 1f && p["Acrobat"] == 1f && p["Skate"] == 1f && p["HyperOnly"] == 0f && p["AdaptiveReplies"] == 4f;
        }
        Check(kept && moved, "learn: the switches (NoShoot, Acrobat, Skate, HyperOnly, AdaptiveReplies) keep the file's value while the other weights move");
        string only = Place(root, "only-switches", new() { ["NoShoot"] = 1 });
        bool refused = false; try { TfBotLearn.Open(Open(only)); } catch (InvalidOperationException) { refused = true; }
        Check(refused, "learn: a file that lists only switches has nothing to learn");
    }

    static bool InRange(IReadOnlyDictionary<string, float> ps) =>
        ps.All(kv => TfBotReader.SearchParams.First(p => p.Name == kv.Key) is var r && kv.Value >= r.Min && kv.Value <= r.Max && float.IsFinite(kv.Value));

    static void RoundTrip(string root)
    {
        var settings = new TfBotSpsaSettings { GamesPerSide = 3 };
        // Reference: 40 games in one session.
        var straight = TfBotLearn.Open(Open(Place(root, "trip-a", ThreeWeights)), settings);
        var reference = new List<string>();
        for (int g = 0; g < 40; g++) { reference.Add(Show(straight.ParamsForNextGame())); straight.Report(ResultOf(g)); }
        // The same 40 games, the game closed and reopened after games 1, 4, 5, 13 and 29 (mid-pair and at a step).
        string path = Place(root, "trip-b", ThreeWeights);
        var learn = TfBotLearn.Open(Open(path), settings);
        Check(learn.How == "new", $"learn: a new line starts a new learner ({learn.How})");
        var trace = new List<string>();
        var stops = new HashSet<int> { 1, 4, 5, 13, 29 };
        bool restored = true;
        for (int g = 0; g < 40; g++)
        {
            trace.Add(Show(learn.ParamsForNextGame()));
            learn.Report(ResultOf(g));
            if (stops.Contains(g))
            {
                learn = TfBotLearn.Open(Open(path), null);
                restored &= learn.How == "restored" && learn.Spsa.Settings == settings;
            }
        }
        Check(restored && trace.SequenceEqual(reference) && learn.Live.Current.IdentityHash == straight.Live.Current.IdentityHash
            && learn.Spsa.Step == 40 / 6,
            $"learn: the state (θ, step, Δ, pair games, generator, settings) survives save and reload: 40 games across 6 sessions = one session ({learn.Spsa.Step} steps)");
        var state = JsonNode.Parse(learn.Live.Current.FileBytes[TfBotLearn.StateEntry])!;
        Check((string?)state["format"] == "tfbot-learn/1" && learn.Live.Current.Files.ContainsKey(TfBotLearn.StateEntry) && Show(learn.Live.Current.Brain.Params) == Show(learn.Estimate),
            "learn: learn.json is a listed entry (sha256 in files) and brain.params holds θ");
        Check(File.ReadAllBytes(path).SequenceEqual(File.ReadAllBytes(Path.Combine(root, "trip-a", "learner.tfbot"))) && !TfBotReader.Read(path).FileBytes.ContainsKey(TfBotLearn.StateEntry),
            "learn: the placed file is never written");

        // save_every_games 4: a generation every 4 games, games counted in the lineage.
        var every = TfBotLearn.Open(Open(Place(root, "trip-c", ThreeWeights, saveEvery: 4)), settings);
        int saves = 0;
        for (int g = 0; g < 10; g++) { every.ParamsForNextGame(); if (every.Report(ResultOf(g)) != null) saves++; }
        Check(saves == 2 && every.Live.Generation == 2 && every.Live.Current.Lineage!.Games == 8 && every.UnsavedGames == 2,
            "learn: save_every_games 4 saves a generation every 4 games (10 games: 2 generations, 8 games in the lineage, 2 unsaved)");
        every.SaveNow();
        Check(every.Live.Generation == 3 && every.Live.Current.Lineage!.Games == 10 && every.SaveNow() == null, "learn: SaveNow writes the unsaved games, then nothing");
    }

    /// <summary>Synthetic noisy objective: P(win) = 0.5 + 0.45 × (1 − 2 |x − x*|² / n), draws 10 %, from a seeded
    /// generator. SPSA from a far start must end much closer to x* (pure TfBotSpsa, then through files).</summary>
    static void Convergence()
    {
        double[] optimum = { 0.75, 0.2, 0.6, 0.4, 0.9 };
        double[] start = { 0.25, 0.7, 0.2, 0.8, 0.4 };
        double Dist(double[] x) => Math.Sqrt(x.Zip(optimum, (a, b) => (a - b) * (a - b)).Sum());
        var noise = new Random(12345);
        TfBotGameResult Play(double[] x)
        {
            double d2 = x.Zip(optimum, (a, b) => (a - b) * (a - b)).Sum() / x.Length;
            double win = Math.Clamp(0.5 + 0.45 * (1 - 2 * d2 * x.Length), 0.02, 0.95) * 0.9, u = noise.NextDouble();
            return u < win ? TfBotGameResult.Win : u < win + 0.1 ? TfBotGameResult.Draw : TfBotGameResult.Loss;
        }
        var spsa = new TfBotSpsa(new TfBotSpsaSettings(), start, 7);
        double d0 = Dist(spsa.Theta);
        var at = new List<double>();
        for (int g = 0; g < 8000; g++)
        {
            spsa.Report(Play(spsa.NextPoint()));
            if ((g + 1) % 2000 == 0) at.Add(Dist(spsa.Theta));
        }
        Check(at[^1] < d0 * 0.35 && at[^1] < at[0], $"learn: SPSA converges on a noisy objective (distance to the optimum {d0:0.000} → {string.Join(" → ", at.Select(d => d.ToString("0.000")))} over 8000 games, default settings)");
    }

    static void CrashSafety(string root)
    {
        var settings = new TfBotSpsaSettings { GamesPerSide = 2 };
        string path = Place(root, "crash", ThreeWeights);
        var learn = TfBotLearn.Open(Open(path), settings);
        for (int g = 0; g < 7; g++) { learn.ParamsForNextGame(); learn.Report(ResultOf(g)); }
        string dir = learn.Live.Directory!, current = Path.Combine(dir, TfBotLive.CurrentName);
        byte[] good = File.ReadAllBytes(current);
        string nextPoint = Show(learn.ParamsForNextGame());

        // Interrupted while writing: a half-written current.tfbot.tmp (the rename never happened).
        File.WriteAllBytes(current + ".tmp", good.Take(good.Length / 2).ToArray());
        var after = TfBotLearn.Open(Open(path), null);
        Check(after.Live.How == "live" && after.Live.Generation == 7 && after.How == "restored" && Show(after.ParamsForNextGame()) == nextPoint,
            "learn: a save interrupted before the rename (half a .tmp) leaves generation 7 readable and its state restored (the same next point)");
        after.Report(ResultOf(7));
        Check(TfBotReader.Read(current).Lineage!.Generation == 8 && !File.Exists(current + ".tmp"), "learn: the next save replaces the stale .tmp");

        // A save that fails (the live folder cannot be written): the former generation stays, the learner can try again.
        var keep = File.ReadAllBytes(current);
        Directory.CreateDirectory(current + ".tmp");
        bool threw = false;
        try { after.ParamsForNextGame(); after.Report(ResultOf(8)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { threw = true; }
        Directory.Delete(current + ".tmp");
        Check(threw && File.ReadAllBytes(current).SequenceEqual(keep) && TfBotReader.Read(current).Lineage!.Generation == 8,
            "learn: a failed write throws and leaves the former generation as it was");
        var again = TfBotLearn.Open(Open(path), null);
        Check(again.How == "restored" && again.Live.Generation == 8, "learn: after a failed write the live copy reopens at its last saved generation");

        // learn.json unusable (written by another tool) or brain.params edited: the file still plays, a new learner starts from its weights.
        var m = TfBotWriter.ManifestOf(again.Live.Current);
        var files = new Dictionary<string, byte[]>(again.Live.Current.FileBytes) { [TfBotLearn.StateEntry] = Encoding.UTF8.GetBytes("{\"format\":\"tfbot-learn/9\"}") };
        File.WriteAllBytes(current, TfBotWriter.Pack(m, files));
        var fresh = TfBotLearn.Open(Open(path), settings);
        Check(fresh.Live.Generation == 8 && fresh.How.StartsWith("new: learn.json not usable", StringComparison.Ordinal) && Show(fresh.Estimate) == Show(again.Estimate),
            $"learn: an unusable learn.json keeps the generation and restarts the learner from its weights ({fresh.How})");
        fresh.ParamsForNextGame(); fresh.Report(ResultOf(9));
        var edited = TfBotWriter.ManifestOf(fresh.Live.Current);
        ((JsonObject)((JsonObject)edited["brain"]!)["params"]!)["Kill"] = 1234.5;
        File.WriteAllBytes(current, TfBotWriter.Pack(edited, fresh.Live.Current.FileBytes.ToDictionary(k => k.Key, k => k.Value)));
        var hand = TfBotLearn.Open(Open(path), settings);
        Check(hand.How.Contains("is not theta", StringComparison.Ordinal) && hand.Estimate["Kill"] == 1234.5f, "learn: brain.params edited by hand: a new learner from the edited weights");
    }

    static void Refusals(string root)
    {
        string fixedPath = Path.Combine(root, "fixed.tfbot");
        File.WriteAllBytes(fixedPath, TfBotWriter.Pack(SearchManifest(), SearchFiles()));
        bool fixedRefused = false, emptyRefused = false;
        try { TfBotLearn.Open(TfBotLive.Open(fixedPath, Path.Combine(root, ".live-fixed"))); } catch (InvalidOperationException) { fixedRefused = true; }
        try { TfBotLearn.Open(Open(Place(root, "empty", new()))); } catch (InvalidOperationException) { emptyRefused = true; }
        Check(fixedRefused && emptyRefused, "learn: a fixed bot, or a learning bot listing no weight, has no learner");
        bool badState = false;
        try { new TfBotSpsa(new TfBotSpsaSettings(), new[] { 0.5 }, 0, 1, new[] { 1 }, 0, 1, 0, 1); } catch (ArgumentException) { badState = true; }
        Check(badState, "learn: a state with more − games than + games is refused");
    }
}
