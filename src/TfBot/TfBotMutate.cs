using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TfBot;

/// <summary>One mutation of a network, drawn whole from <see cref="Seed"/>: the same bytes on every machine (additions, products and square roots only).</summary>
/// <param name="Gain">What it brought when it was tried: its share of the points less that of the network without it.</param>
/// <param name="Great">It brought much, twice: never forgotten.</param>
public sealed record TfBotMutation(ulong Seed, double Gain = 0, bool Great = false);

/// <summary>A learning <c>tfbots.neural</c> bot (docs/tfbot.md, "Mutating a network"): its network is the placed file's plus the mutations it carries.
/// One try at a time: the network with a new mutation, and without some of the old ones, against the network as it is, one match each in turn. At least as
/// good: it is the network from now on. Every mutation tried is remembered in the live copy's <c>learn.json</c>; the placed file is never written.
/// <para>For the game: play <see cref="NetForNextGame"/>, then <see cref="Report"/> the bot's share of the points.</para></summary>
public sealed class TfBotMutate
{
    public const string StateFormat = "tfbot-learn/1", Algorithm = "mutations";
    /// <summary>Matches each side of a try plays, unless the file says another number (<c>learning.games_per_side</c>).</summary>
    public const int GamesPerSide = 3;
    /// <summary>A try that brings this much is played again; <see cref="GreatAgain"/> the second time, and it is never forgotten.</summary>
    public const double GreatFirst = 0.15, GreatAgain = 0.08;
    /// <summary>The chance of each carried mutation to be left out of a try; of a try to bring back a forgotten mutation that had done well.</summary>
    public const double Forget = 0.12, BringBack = 0.2;
    /// <summary>Forgotten mutations kept in the file, the latest.</summary>
    public const int Remembered = 500;

    public TfBotLive Live { get; }
    public string How { get; }
    /// <summary>In the network, oldest first.</summary>
    public IReadOnlyList<TfBotMutation> Carried => carried;
    /// <summary>Tried and not kept, or kept and then forgotten.</summary>
    public IReadOnlyList<TfBotMutation> Forgotten => forgotten;
    /// <summary>Tries finished.</summary>
    public int Step { get; private set; }

    List<TfBotMutation> carried = new(), forgotten = new();
    ulong rng;
    /// <summary>The try under way: what it carries, the new one last; null: none is drawn.</summary>
    List<TfBotMutation>? trial;
    bool again; double firstGain;
    int trialGames, parentGames; double trialScore, parentScore;
    readonly byte[] placed; readonly string net; readonly int each;
    byte[]? trialNet;

    TfBotMutate(TfBotLive live, string how) { Live = live; How = how; net = live.Placed.Brain.PolicyNet!; placed = live.Placed.FileBytes[net]; each = live.Placed.Learning!.GamesPerSide ?? GamesPerSide; }

    public static TfBotMutate Open(TfBotLive live)
    {
        if (live.Directory == null || !live.Current.Learns) throw new InvalidOperationException($"{live.Current.Id} is not a learning bot");
        if (live.Current.Brain.Kind != TfBotReader.NeuralKind) throw new InvalidOperationException($"{live.Current.Id}: brain {live.Current.Brain.Kind} has no policy network to mutate");
        string how = "new";
        if (live.Current.FileBytes.TryGetValue(TfBotLearn.StateEntry, out var bytes))
            try { var was = new TfBotMutate(live, "restored"); was.Restore(bytes); return was; }
            catch (Exception e) when (e is JsonException or ArgumentException or FormatException or InvalidOperationException or OverflowException or DecoderFallbackException or NullReferenceException)
            { how = "new: learn.json not usable (" + e.Message + ")"; }
        // Its network changed, and nobody knows any more by what: the next try would start from the placed file and lose it all the same. That line is put aside whole, never deleted.
        if (!live.Current.FileBytes[live.Current.Brain.PolicyNet!].AsSpan().SequenceEqual(live.Placed.FileBytes[live.Placed.Brain.PolicyNet!])) live = live.Renew("unusable");
        // A file somebody else's matches changed, placed here: its network is the start of a new line.
        return new TfBotMutate(live, how) { rng = ulong.Parse((live.Current.Lineage?.Origin ?? "sha256:" + live.Current.IdentityHash).AsSpan(7, 16), NumberStyles.HexNumber, CultureInfo.InvariantCulture) };
    }

    /// <summary>The points of the bot's sides, and the best of the others'. A side is a seat's, or a team's (Session.GetScoreIndex): a team mate's points are the bot's own.</summary>
    public static (int Own, int Best) Points(IEnumerable<(bool Its, int Side, int Points)> seats)
    {
        var sides = seats.GroupBy(s => s.Side).Select(g => (Its: g.Any(s => s.Its), Points: g.Max(s => s.Points))).ToList();
        return (sides.Where(s => s.Its).Select(s => s.Points).DefaultIfEmpty().Max(), sides.Where(s => !s.Its).Select(s => s.Points).DefaultIfEmpty().Max());
    }

    /// <summary>The next match is one of the try's (else of the network as it is).</summary>
    public bool NextIsTrial => trialGames <= parentGames;

    /// <summary>The network the next match plays. The same answer until <see cref="Report"/>.</summary>
    public byte[] NetForNextGame()
    {
        Draw();
        return NextIsTrial ? trialNet ??= With(trial!) : Live.Current.FileBytes[net];
    }

    void Draw()
    {
        if (trial != null) return;
        var left = carried.Where(m => m.Great || Share() >= Forget).ToList();
        var good = forgotten.Where(m => m.Gain > 0).ToList();
        ulong seed = Share() < BringBack && good.Count > 0 ? good[(int)(Next() % (ulong)good.Count)].Seed : Next();
        left.Add(new TfBotMutation(seed)); trial = left; trialNet = null;
    }

    /// <summary>The bot's share of the points of the match played with <see cref="NetForNextGame"/>, 0 to 1. Saves the next generation and returns it.</summary>
    public TfBotFile Report(double share)
    {
        if (!double.IsFinite(share)) throw new ArgumentOutOfRangeException(nameof(share));
        Draw(); share = Math.Clamp(share, 0, 1);
        if (NextIsTrial) { trialGames++; trialScore += share; } else { parentGames++; parentScore += share; }
        byte[] now = Live.Current.FileBytes[net];
        if (trialGames >= each && parentGames >= each)
        {
            double gain = trialScore / trialGames - parentScore / parentGames;
            trialGames = parentGames = 0; trialScore = parentScore = 0;
            // The best of a few matches is lucky by nature: a great gain is seen twice.
            if (!again && gain >= GreatFirst) { again = true; firstGain = gain; }
            else
            {
                var made = trial![^1] with { Gain = again ? (firstGain + gain) / 2 : gain, Great = again && gain >= GreatAgain };
                if (made.Gain >= 0)
                {
                    now = trialNet ??= With(trial);
                    forgotten.RemoveAll(m => m.Seed == made.Seed);
                    forgotten.AddRange(carried.Where(m => trial.All(t => t.Seed != m.Seed)));
                    trial[^1] = made; carried = trial;
                }
                else { forgotten.RemoveAll(m => m.Seed == made.Seed); forgotten.Add(made); }
                if (forgotten.Count > Remembered) forgotten.RemoveRange(0, forgotten.Count - Remembered);
                trial = null; trialNet = null; again = false; firstGain = 0; Step++;
            }
        }
        return Live.Save(new Dictionary<string, byte[]> { [net] = now, [TfBotLearn.StateEntry] = StateBytes() }, 1);
    }

    byte[] With(IEnumerable<TfBotMutation> mutations) { var b = (byte[])placed.Clone(); foreach (var m in mutations) Apply(b, m.Seed); return b; }

    // ------------------------------------------------------------------ one mutation

    /// <summary>Changes an HFNN network in place: some neurons moved at random, a whole layer moved a little, a neuron that counts more or less, or a button liked more or less.</summary>
    public static void Apply(byte[] file, ulong seed)
    {
        var sizes = TfBotReader.ReadNetHeader(file).Sizes;
        int count = 0; for (int l = 0; l + 1 < sizes.Length; l++) count += sizes[l + 1] * (sizes[l] + 1);
        var tail = file.AsSpan(file.Length - 4 * count); ulong r = seed;
        int layer = (int)(Mix(ref r) % (ulong)(sizes.Length - 1)), at = 0; for (int l = 0; l < layer; l++) at += sizes[l + 1] * (sizes[l] + 1);
        int inputs = sizes[layer], outputs = sizes[layer + 1], weights = inputs * outputs;
        // Files are little-endian, as every machine the game runs on.
        var p = MemoryMarshal.Cast<byte, float>(tail).ToArray();
        double sum = 0; for (int i = 0; i < weights; i++) sum += (double)p[at + i] * p[at + i];
        float size = (float)Math.Sqrt(sum / weights);
        switch (Mix(ref r) % 4)
        {
            case 0: for (int j = 0; j < outputs; j++) if (Unit(ref r) < 0.1) for (int i = 0; i < inputs; i++) p[at + j * inputs + i] += size * 0.3f * Side(ref r); break;
            case 1: for (int i = 0; i < weights; i++) p[at + i] += size * 0.05f * Side(ref r); break;
            case 2: { int j = (int)(Mix(ref r) % (ulong)outputs); float by = 1f + 0.5f * Side(ref r); for (int i = 0; i < inputs; i++) p[at + j * inputs + i] *= by; p[at + weights + j] *= by; break; }
            default: { int last = count - sizes[^1]; p[last + (int)(Mix(ref r) % (ulong)sizes[^1])] += 0.4f * Side(ref r); break; }
        }
        MemoryMarshal.AsBytes(p.AsSpan()).CopyTo(tail);
    }

    static ulong Mix(ref ulong s)
    {
        ulong z = s += 0x9E3779B97F4A7C15UL; z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL; z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
    static double Unit(ref ulong s) => (Mix(ref s) >> 11) * (1.0 / (1UL << 53));
    static float Side(ref ulong s) => (float)(2 * Unit(ref s) - 1);
    ulong Next() => Mix(ref rng);
    double Share() => Unit(ref rng);

    // ------------------------------------------------------------------ learn.json

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static string Hex(ulong v) => v.ToString("x16", CultureInfo.InvariantCulture);
    static JsonArray Of(IEnumerable<TfBotMutation> all) => new(all.Select(m => (JsonNode)new JsonObject { ["seed"] = Hex(m.Seed), ["gain"] = m.Gain, ["great"] = m.Great }).ToArray());
    static List<TfBotMutation> From(JsonNode? a) => (a as JsonArray ?? throw new FormatException("no mutations")).Select(m => new TfBotMutation(ulong.Parse((string)m!["seed"]!, NumberStyles.HexNumber, CultureInfo.InvariantCulture), (double)m["gain"]!, (bool)m["great"]!)).ToList();

    byte[] StateBytes() => Encoding.UTF8.GetBytes(new JsonObject
    {
        ["format"] = StateFormat, ["algorithm"] = Algorithm, ["base"] = TfBotReader.Sha256(placed), ["step"] = Step, ["rng"] = Hex(rng),
        ["carried"] = Of(carried), ["forgotten"] = Of(forgotten), ["trial"] = trial == null ? null : Of(trial), ["again"] = again, ["first_gain"] = firstGain,
        ["with"] = new JsonObject { ["games"] = trialGames, ["score"] = trialScore }, ["without"] = new JsonObject { ["games"] = parentGames, ["score"] = parentScore },
    }.ToJsonString(Json) + "\n");

    void Restore(byte[] bytes)
    {
        var o = JsonNode.Parse(new UTF8Encoding(false, true).GetString(bytes)) as JsonObject ?? throw new FormatException("not an object");
        if ((string?)o["format"] != StateFormat || (string?)o["algorithm"] != Algorithm) throw new FormatException("another learner's");
        if ((string?)o["base"] != TfBotReader.Sha256(placed)) throw new FormatException("another network's");
        Step = (int)o["step"]!; rng = ulong.Parse((string)o["rng"]!, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        carried = From(o["carried"]); forgotten = From(o["forgotten"]); trial = o["trial"] is JsonArray t ? From(t) : null; again = (bool)o["again"]!; firstGain = (double)o["first_gain"]!;
        trialGames = (int)o["with"]!["games"]!; trialScore = (double)o["with"]!["score"]!; parentGames = (int)o["without"]!["games"]!; parentScore = (double)o["without"]!["score"]!;
        if (Step < 0 || trial is { Count: 0 } || trial == null && trialGames > 0 || parentGames < 0 || trialGames - parentGames is not (0 or 1) || !(trialScore >= 0 && trialScore <= trialGames) || !(parentScore >= 0 && parentScore <= parentGames)) throw new FormatException("its matches do not add up");
        if (!With(carried).AsSpan().SequenceEqual(Live.Current.FileBytes[net])) throw new FormatException("its network is not the one its mutations make");
    }
}
