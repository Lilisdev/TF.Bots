using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TfBot;

/// <summary>A game's result for the learning bot.</summary>
public enum TfBotGameResult { Loss, Draw, Win }

/// <summary>The learner's schedule (docs/tfbot.md, "Learning the search weights"). Coordinates are
/// normalised: 0 is a weight's range minimum, 1 its maximum, so every weight moves in shares of its range.
/// The gains follow Spall's SPSA: at step k (perturbation pairs completed),
/// c_k = <see cref="Perturbation"/> / (k + 1)^<see cref="PerturbationDecay"/> and
/// a_k = <see cref="Gain"/> × (1 + <see cref="Stability"/>)^<see cref="GainDecay"/> / (k + 1 + <see cref="Stability"/>)^<see cref="GainDecay"/>.</summary>
public sealed record TfBotSpsaSettings
{
    /// <summary>Games played at each side of a pair (the pair is 2 × this games).</summary>
    public int GamesPerSide { get; init; } = 4;
    /// <summary>c_0: the half-width of a pair, as a share of each range.</summary>
    public double Perturbation { get; init; } = 0.1;
    /// <summary>a_0: theta moves by a_k × (score+ − score−) / (x+ − x−) per coordinate.</summary>
    public double Gain { get; init; } = 0.01;
    /// <summary>A, Spall's stability constant (in steps).</summary>
    public double Stability { get; init; } = 10;
    public double GainDecay { get; init; } = 0.602;
    public double PerturbationDecay { get; init; } = 0.101;
    /// <summary>The largest move of one coordinate in one step (share of its range): one lucky pair cannot throw a weight across its range.</summary>
    public double MaxStep { get; init; } = 0.05;

    public double C(int step) => Perturbation / Math.Pow(step + 1, PerturbationDecay);
    public double A(int step) => Gain * Math.Pow(1 + Stability, GainDecay) / Math.Pow(step + 1 + Stability, GainDecay);

    internal void Check()
    {
        if (GamesPerSide < 1 || GamesPerSide > 1000) throw new ArgumentException("games_per_side: 1 to 1000");
        if (!(Perturbation > 0 && Perturbation < 0.5)) throw new ArgumentException("perturbation: above 0, under 0.5");
        if (!(Gain > 0 && Gain <= 1) || !(Stability >= 0 && Stability < 1e6) || !(GainDecay >= 0 && GainDecay <= 1)
            || !(PerturbationDecay >= 0 && PerturbationDecay <= 1) || !(MaxStep > 0 && MaxStep <= 1))
            throw new ArgumentException("gain, stability, decays or max_step out of range");
    }
}

/// <summary>SPSA on noisy match results (pure, deterministic): the state a learning bot keeps between
/// games. Each step draws a perturbation Δ (±1 per coordinate), plays <see cref="TfBotSpsaSettings.GamesPerSide"/>
/// games at x+ = clamp(θ + c_k Δ) and as many at x− = clamp(θ − c_k Δ), alternating (+, −, +, −, …),
/// then moves θ_i by a_k (y+ − y−) / (x+_i − x−_i), capped at MaxStep, clamped to [0, 1]; y is the mean
/// score (win 1, draw ½, loss 0). Clamping keeps both points in range; the gradient divides by the real
/// distance between them, so a coordinate at a bound is estimated one-sided.</summary>
public sealed class TfBotSpsa
{
    public TfBotSpsaSettings Settings { get; }
    /// <summary>θ, normalised (0..1 per coordinate).</summary>
    public double[] Theta { get; }
    /// <summary>Steps completed (k).</summary>
    public int Step { get; private set; }
    /// <summary>The random generator's state (splitmix64).</summary>
    public ulong Rng { get; private set; }
    /// <summary>The current pair's Δ (±1), or null before its first game.</summary>
    public int[]? Delta { get; private set; }
    public int PlusGames { get; private set; }
    public int MinusGames { get; private set; }
    public double PlusScore { get; private set; }
    public double MinusScore { get; private set; }

    public TfBotSpsa(TfBotSpsaSettings settings, double[] theta, ulong seed)
    {
        settings.Check();
        Settings = settings;
        Theta = theta.Select(Clamp01).ToArray();
        Rng = seed;
    }

    /// <summary>A saved state (<see cref="TfBotLearn"/>'s learn.json).</summary>
    public TfBotSpsa(TfBotSpsaSettings settings, double[] theta, int step, ulong rng, int[]? delta, int plusGames, int minusGames, double plusScore, double minusScore)
        : this(settings, theta, rng)
    {
        if (step < 0) throw new ArgumentException("step");
        if (delta != null && (delta.Length != theta.Length || delta.Any(d => d is not (1 or -1)))) throw new ArgumentException("delta: ±1 per coordinate");
        // The sides alternate (+ first), so a pair in progress has as many + games as − games, or one more.
        if (minusGames < 0 || plusGames - minusGames is not (0 or 1) || plusGames + minusGames >= 2 * settings.GamesPerSide || (delta == null && plusGames > 0))
            throw new ArgumentException("pair games");
        if (!(plusScore >= 0 && plusScore <= plusGames) || !(minusScore >= 0 && minusScore <= minusGames)) throw new ArgumentException("pair scores");
        Step = step; Delta = delta; PlusGames = plusGames; MinusGames = minusGames; PlusScore = plusScore; MinusScore = minusScore;
    }

    public int Dimensions => Theta.Length;

    /// <summary>The next game plays the + side (else the − side).</summary>
    public bool NextIsPlus => PlusGames <= MinusGames;

    /// <summary>The point the next game plays (normalised). Draws the pair's Δ if none is drawn yet.</summary>
    public double[] NextPoint()
    {
        Delta ??= DrawDelta();
        return Point(NextIsPlus ? 1 : -1);
    }

    double[] Point(int side)
    {
        double c = Settings.C(Step);
        var x = new double[Theta.Length];
        for (int i = 0; i < x.Length; i++) x[i] = Clamp01(Theta[i] + side * c * Delta![i]);
        return x;
    }

    /// <summary>The result of the game played at <see cref="NextPoint"/>; true when it completed a step (θ moved).</summary>
    public bool Report(TfBotGameResult result)
    {
        Delta ??= DrawDelta();
        double score = result switch { TfBotGameResult.Win => 1, TfBotGameResult.Draw => 0.5, _ => 0 };
        if (NextIsPlus) { PlusGames++; PlusScore += score; } else { MinusGames++; MinusScore += score; }
        if (PlusGames < Settings.GamesPerSide || MinusGames < Settings.GamesPerSide) return false;
        double diff = PlusScore / PlusGames - MinusScore / MinusGames, a = Settings.A(Step);
        double[] plus = Point(1), minus = Point(-1);
        for (int i = 0; i < Theta.Length; i++)
        {
            double span = plus[i] - minus[i];
            if (span == 0) continue;
            double move = Math.Clamp(a * diff / span, -Settings.MaxStep, Settings.MaxStep);
            Theta[i] = Clamp01(Theta[i] + move);
        }
        Step++;
        Delta = null; PlusGames = MinusGames = 0; PlusScore = MinusScore = 0;
        return true;
    }

    int[] DrawDelta()
    {
        var d = new int[Theta.Length];
        for (int i = 0; i < d.Length; i++) d[i] = (Next() & 1) == 0 ? 1 : -1;
        return d;
    }

    ulong Next()
    {
        ulong z = Rng += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    static double Clamp01(double v) => double.IsFinite(v) ? Math.Clamp(v, 0, 1) : throw new ArgumentException("theta: not a number");
}

/// <summary>A learning <c>hyperfold.search</c> bot (docs/tfbot.md, "Learning the search weights"): SPSA over
/// the weights its file lists in <c>brain.params</c>, within their ranges (<see cref="TfBotReader.SearchParams"/>).
/// The learner's state (θ, step, Δ, the pair's games, the generator) is the live copy's <c>learn.json</c>
/// entry, saved with each generation by <see cref="TfBotLive.Save"/>: the placed file is never written,
/// and a crash leaves the state of the last saved generation. <c>brain.params</c> of each generation holds θ,
/// the current estimate, so a shared <c>current.tfbot</c> plays the best weights known.
/// <para>For the game: play <see cref="ParamsForNextGame"/>, then <see cref="Report"/> its result; the
/// live copy is saved every <c>learning.save_every_games</c> games.</para></summary>
public sealed class TfBotLearn
{
    public const string StateEntry = "learn.json";
    public const string StateFormat = "tfbot-learn/1";
    public const string Algorithm = "spsa";

    public TfBotLive Live { get; }
    /// <summary>The weights learned, ordinal order (those the file lists in brain.params, but the switches: <see cref="TfBotReader.SwitchParams"/>).</summary>
    public IReadOnlyList<string> Names { get; }
    public TfBotSpsa Spsa { get; }
    /// <summary>Games reported since the last save.</summary>
    public int UnsavedGames { get; private set; }
    /// <summary>How the state was found ("restored", "new: ..." with the reason).</summary>
    public string How { get; }

    TfBotLearn(TfBotLive live, string[] names, TfBotSpsa spsa, string how)
    {
        Live = live; Names = names; Spsa = spsa; How = how;
    }

    /// <summary>The learner of <paramref name="live"/>'s current generation: its learn.json state when valid
    /// and consistent with brain.params, else a new start from brain.params (<paramref name="settings"/>, or
    /// the defaults; the generator seeded from the line's origin).</summary>
    public static TfBotLearn Open(TfBotLive live, TfBotSpsaSettings? settings = null)
    {
        var f = live.Current;
        if (live.Directory == null || !f.Learns) throw new InvalidOperationException($"{f.Id} is not a learning bot");
        if (f.Brain.Kind != TfBotReader.SearchKind) throw new InvalidOperationException($"{f.Id}: brain {f.Brain.Kind} has no weights to learn (hyperfold.search only)");
        var names = f.Brain.Params.Keys.Where(k => !TfBotReader.SwitchParams.Contains(k)).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        // The reader does not know the brain's defaults: the weights learned are those the file lists.
        if (names.Length == 0) throw new InvalidOperationException($"{f.Id} lists no weight to learn in brain.params: nothing to learn");
        string how;
        if (f.FileBytes.TryGetValue(StateEntry, out var bytes))
        {
            try
            {
                var restored = Restore(bytes, f, names);
                return new TfBotLearn(live, names, restored, "restored");
            }
            catch (Exception e) when (e is JsonException or ArgumentException or FormatException or InvalidOperationException or OverflowException or DecoderFallbackException)
            {
                how = "new: learn.json not usable (" + e.Message + ")";
            }
        }
        else how = "new";
        var s = settings ?? new TfBotSpsaSettings();
        var theta = names.Select(n => Normalise(n, f.Brain.Params[n])).ToArray();
        string origin = f.Lineage?.Origin ?? ("sha256:" + f.IdentityHash);
        ulong seed = ulong.Parse(origin.Substring(7, 16), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return new TfBotLearn(live, names, new TfBotSpsa(s, theta, seed), how);
    }

    /// <summary>The weights for the next game: the file's brain.params with the learned ones at the point
    /// the next game plays (in their ranges). The same answer until <see cref="Report"/>.</summary>
    public IReadOnlyDictionary<string, float> ParamsForNextGame() => WithLearned(Spsa.NextPoint());

    /// <summary>θ as weights: what brain.params holds after the next save.</summary>
    public IReadOnlyDictionary<string, float> Estimate => WithLearned(Spsa.Theta);

    /// <summary>The result of the game played with <see cref="ParamsForNextGame"/>. Every
    /// <c>learning.save_every_games</c> games, saves the next generation (θ in brain.params, the state in
    /// learn.json) and returns it; else null.</summary>
    public TfBotFile? Report(TfBotGameResult result)
    {
        Spsa.Report(result);
        UnsavedGames++;
        if (UnsavedGames < Live.Placed.Learning!.SaveEveryGames) return null;
        return SaveNow();
    }

    /// <summary>Saves the games reported since the last save now (none: nothing written, null).</summary>
    public TfBotFile? SaveNow()
    {
        if (UnsavedGames == 0) return null;
        var estimate = Estimate;
        var next = Live.Save(new Dictionary<string, byte[]> { [StateEntry] = StateBytes() }, UnsavedGames, estimate);
        foreach (var n in Names)
            if (next.Brain.Params[n] != estimate[n]) throw new TfBotException($"saved generation {next.Lineage!.Generation}: {n} reads back {next.Brain.Params[n]}, not {estimate[n]}");
        UnsavedGames = 0;
        return next;
    }

    Dictionary<string, float> WithLearned(double[] x)
    {
        var ps = new Dictionary<string, float>(Live.Current.Brain.Params, StringComparer.Ordinal);
        for (int i = 0; i < Names.Count; i++) ps[Names[i]] = Denormalise(Names[i], x[i]);
        return ps;
    }

    /// <summary>A normalised coordinate as the weight <paramref name="name"/>, inside its range.</summary>
    public static float Denormalise(string name, double x)
    {
        var r = TfBotReader.SearchParams.First(p => p.Name == name);
        return Math.Clamp((float)(r.Min + x * ((double)r.Max - r.Min)), r.Min, r.Max);
    }

    /// <summary>The weight <paramref name="name"/> as a share of its range (0 to 1).</summary>
    public static double Normalise(string name, float v)
    {
        var r = TfBotReader.SearchParams.First(p => p.Name == name);
        return r.Max > r.Min ? Math.Clamp((v - (double)r.Min) / ((double)r.Max - r.Min), 0, 1) : 0;
    }

    // ------------------------------------------------------------------ learn.json

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The state as learn.json (deterministic bytes: the same state gives the same file).</summary>
    public byte[] StateBytes()
    {
        var s = Spsa.Settings;
        var o = new JsonObject
        {
            ["format"] = StateFormat, ["algorithm"] = Algorithm,
            ["settings"] = new JsonObject
            {
                ["games_per_side"] = s.GamesPerSide, ["perturbation"] = s.Perturbation, ["gain"] = s.Gain, ["stability"] = s.Stability,
                ["gain_decay"] = s.GainDecay, ["perturbation_decay"] = s.PerturbationDecay, ["max_step"] = s.MaxStep,
            },
            ["params"] = new JsonArray(Names.Select(n => (JsonNode)JsonValue.Create(n)!).ToArray()),
            ["theta"] = new JsonArray(Spsa.Theta.Select(t => (JsonNode)JsonValue.Create(t)!).ToArray()),
            ["step"] = Spsa.Step,
            ["rng"] = Spsa.Rng.ToString("x16", CultureInfo.InvariantCulture),
            ["delta"] = Spsa.Delta == null ? null : new JsonArray(Spsa.Delta.Select(d => (JsonNode)JsonValue.Create(d)!).ToArray()),
            ["plus"] = new JsonObject { ["games"] = Spsa.PlusGames, ["score"] = Spsa.PlusScore },
            ["minus"] = new JsonObject { ["games"] = Spsa.MinusGames, ["score"] = Spsa.MinusScore },
        };
        return Encoding.UTF8.GetBytes(o.ToJsonString(Json) + "\n");
    }

    static TfBotSpsa Restore(byte[] bytes, TfBotFile f, string[] names)
    {
        var o = JsonNode.Parse(new UTF8Encoding(false, true).GetString(bytes)) as JsonObject ?? throw new FormatException("not an object");
        if ((string?)o["format"] != StateFormat) throw new FormatException($"format is not {StateFormat}");
        if ((string?)o["algorithm"] != Algorithm) throw new FormatException($"algorithm is not {Algorithm}");
        var st = o["settings"] as JsonObject ?? throw new FormatException("no settings");
        var settings = new TfBotSpsaSettings
        {
            GamesPerSide = (int)st["games_per_side"]!, Perturbation = (double)st["perturbation"]!, Gain = (double)st["gain"]!, Stability = (double)st["stability"]!,
            GainDecay = (double)st["gain_decay"]!, PerturbationDecay = (double)st["perturbation_decay"]!, MaxStep = (double)st["max_step"]!,
        };
        var saved = (o["params"] as JsonArray ?? throw new FormatException("no params")).Select(n => (string)n!).ToArray();
        if (!saved.SequenceEqual(names, StringComparer.Ordinal)) throw new FormatException("its weights are not brain.params' weights");
        var theta = (o["theta"] as JsonArray ?? throw new FormatException("no theta")).Select(n => (double)n!).ToArray();
        if (theta.Length != names.Length || theta.Any(t => !(t >= 0 && t <= 1))) throw new FormatException("theta: one value in [0, 1] per weight");
        int[]? delta = o["delta"] is JsonArray d ? d.Select(n => (int)n!).ToArray() : null;
        var plus = o["plus"] as JsonObject ?? throw new FormatException("no plus");
        var minus = o["minus"] as JsonObject ?? throw new FormatException("no minus");
        var spsa = new TfBotSpsa(settings, theta, (int)o["step"]!, ulong.Parse((string)o["rng"]!, NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            delta, (int)plus["games"]!, (int)minus["games"]!, (double)plus["score"]!, (double)minus["score"]!);
        // brain.params must be θ (both written together): a file edited by hand starts again from its weights.
        for (int i = 0; i < names.Length; i++)
            if (Denormalise(names[i], theta[i]) != f.Brain.Params[names[i]]) throw new FormatException($"brain.params.{names[i]} is not theta");
        return spsa;
    }
}
