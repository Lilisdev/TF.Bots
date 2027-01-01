using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace TfBot;

/// <summary>A bot that improves itself (docs/tfbot.md, "Bots that improve themselves"): the placed
/// file, never written, and its live copy <c>LIVE/ID/current.tfbot</c>, which <see cref="Save"/>
/// replaces atomically with each new generation. <see cref="Open"/> applies the load rule:
/// <list type="number">
/// <item>the placed file's identity hash H;</item>
/// <item>a valid live file of the same id whose <c>lineage.origin</c> is H is loaded;</item>
/// <item>else a new line starts from the placed file (generation 0, written at once); the files of
/// the former line move to <c>retired-&lt;old origin, 12 hex&gt;/</c>, or <c>unreadable-&lt;sha256 of
/// current.tfbot, 12 hex&gt;/</c> when the live file cannot be read. Nothing is ever deleted;</item>
/// <item>a fixed bot (no <c>learning</c>, or mode "none") plays the placed file, no live copy.</item>
/// </list></summary>
public sealed class TfBotLive
{
    public const string CurrentName = "current.tfbot";

    /// <summary>The placed file (as read; its bytes are never written).</summary>
    public TfBotFile Placed { get; }
    /// <summary>What plays: the live copy for a learning bot, else the placed file.</summary>
    public TfBotFile Current { get; private set; }
    /// <summary>LIVE/ID, or null for a fixed bot.</summary>
    public string? Directory { get; }
    /// <summary>How the copy was chosen ("fixed", "live", "new line", "new line, former line retired to …").</summary>
    public string How { get; }
    public int Generation => Current.Lineage?.Generation ?? 0;
    /// <summary>The clock written into <c>lineage.updated</c> (tests set it).</summary>
    public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    TfBotLive(TfBotFile placed, TfBotFile current, string? directory, string how)
    {
        Placed = placed; Current = current; Directory = directory; How = how;
    }

    public static string LivePath(string liveRoot, string id) => Path.Combine(liveRoot, id, CurrentName);
    public static string SnapshotName(int generation) => "gen-" + generation.ToString("D6", CultureInfo.InvariantCulture) + ".tfbot";

    /// <summary>The copy of <paramref name="placedPath"/> to play (the load rule above); <paramref name="liveRoot"/>
    /// holds one folder per learning bot id (Local Play: <c>&lt;TowerFall&gt;/Bots/.live</c>).</summary>
    public static TfBotLive Open(string placedPath, string liveRoot, Func<DateTimeOffset>? now = null) =>
        Open(TfBotReader.Read(placedPath), liveRoot, now);

    public static TfBotLive Open(TfBotFile placed, string liveRoot, Func<DateTimeOffset>? now = null)
    {
        if (!placed.Learns) return new TfBotLive(placed, placed, null, "fixed");
        string dir = Path.Combine(liveRoot, placed.Id), current = Path.Combine(dir, CurrentName);
        string origin = "sha256:" + placed.IdentityHash;
        string how = "new line";
        if (File.Exists(current))
        {
            TfBotFile? live = null;
            string? error = null;
            try { live = TfBotReader.Read(current); }
            catch (Exception e) when (e is TfBotException or IOException or UnauthorizedAccessException) { error = e.Message; }
            if (live != null && live.Id == placed.Id && live.Lineage?.Origin == origin && live.Learns)
                return new TfBotLive(placed, live, dir, "live") { Now = now ?? (() => DateTimeOffset.UtcNow) };
            byte[]? kept = live is { Lineage: not null } && live.Id == placed.Id ? Carried(placed, live, origin, now ?? (() => DateTimeOffset.UtcNow)) : null;
            string to = live?.Lineage != null
                ? "retired-" + live.Lineage.Origin.Substring(7, 12)
                : "unreadable-" + TfBotReader.Sha256(File.ReadAllBytes(current)).Substring(7, 12);
            to = Retire(dir, to);
            if (kept != null)
            {
                var goesOn = new TfBotLive(placed, TfBotReader.Read(kept, current), dir, $"another file of the same network: it keeps what it learned, a copy is in {to}/") { Now = now ?? (() => DateTimeOffset.UtcNow) };
                goesOn.Write(kept);
                return goesOn;
            }
            how = $"new line, former line moved to {to}/" + (error != null ? $" (live file unreadable: {error})" : "");
        }
        System.IO.Directory.CreateDirectory(dir);
        var m = TfBotWriter.ManifestOf(placed);
        var clock = now ?? (() => DateTimeOffset.UtcNow);
        m["lineage"] = new JsonObject
        {
            ["origin"] = origin, ["generation"] = 0, ["games"] = 0, ["updated"] = Stamp(clock()),
        };
        var bytes = TfBotWriter.Pack(m, placed.FileBytes);
        var live0 = new TfBotLive(placed, TfBotReader.Read(bytes, current), dir, how) { Now = clock };
        live0.Write(bytes);
        return live0;
    }

    /// <summary>A new file of a bot whose network, before it learned, is the same (new drawings, another description): the file, with what the live copy learned.
    /// Null: another network, or another way to learn.</summary>
    static byte[]? Carried(TfBotFile placed, TfBotFile live, string origin, Func<DateTimeOffset> now)
    {
        if (placed.Brain.Kind != TfBotReader.NeuralKind || live.Brain.Kind != placed.Brain.Kind || !live.FileBytes.TryGetValue(TfBotLearn.StateEntry, out var state)) return null;
        try
        {
            var o = JsonNode.Parse(state);
            if ((string?)o?["algorithm"] != TfBotMutate.Algorithm || (string?)o["base"] != TfBotReader.Sha256(placed.FileBytes[placed.Brain.PolicyNet!])) return null;
            var files = new Dictionary<string, byte[]>(placed.FileBytes, StringComparer.Ordinal) { [placed.Brain.PolicyNet!] = live.FileBytes[live.Brain.PolicyNet!], [TfBotLearn.StateEntry] = state };
            var m = TfBotWriter.ManifestOf(placed);
            m["lineage"] = new JsonObject
            {
                ["origin"] = origin, ["generation"] = live.Lineage!.Generation + 1, ["parent"] = "sha256:" + live.IdentityHash, ["games"] = live.Lineage.Games, ["updated"] = Stamp(now()),
            };
            return TfBotWriter.Pack(m, files);
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or FormatException or TfBotException) { return null; }
    }

    /// <summary>Puts the whole line aside and starts a new one from the placed file.</summary>
    internal TfBotLive Renew(string why)
    {
        string to = Retire(Directory!, why + "-" + Current.IdentityHash[..12]);
        var fresh = Open(Placed, Path.GetDirectoryName(Directory!)!, Now);
        return new TfBotLive(fresh.Placed, fresh.Current, fresh.Directory, $"new line, former line moved to {to}/") { Now = Now };
    }

    /// <summary>Moves every file and snapshot of the former line (not the retired folders) to DIR/<paramref name="name"/>
    /// (with "-2", "-3", ... if that folder exists). Returns the folder's name.</summary>
    static string Retire(string dir, string name)
    {
        string to = name;
        for (int n = 2; System.IO.Directory.Exists(Path.Combine(dir, to)); n++) to = name + "-" + n.ToString(CultureInfo.InvariantCulture);
        string target = Path.Combine(dir, to);
        System.IO.Directory.CreateDirectory(target);
        foreach (var f in System.IO.Directory.GetFiles(dir))
            File.Move(f, Path.Combine(target, Path.GetFileName(f)));
        return to;
    }

    /// <summary>Saves the next generation: the networks (or any listed entry) in <paramref name="updatedFiles"/>
    /// replace the current ones (a new entry with a valid name, such as a learner's <c>learn.json</c>, is added), <paramref name="updatedParams"/> replace <c>brain.params</c> values; the
    /// lineage moves on (generation + 1, parent = the current identity, games + <paramref name="gamesDelta"/>,
    /// updated = now). Written atomically to current.tfbot, and to gen-NNNNNN.tfbot when the generation is a
    /// multiple of <c>learning.keep_every</c>. Returns the new generation's file.</summary>
    public TfBotFile Save(IReadOnlyDictionary<string, byte[]> updatedFiles, long gamesDelta, IReadOnlyDictionary<string, float>? updatedParams = null)
    {
        if (Directory == null) throw new InvalidOperationException($"{Placed.Id} is a fixed bot: it has no live copy");
        if (gamesDelta < 0) throw new ArgumentOutOfRangeException(nameof(gamesDelta));
        var files = new Dictionary<string, byte[]>(Current.FileBytes, StringComparer.Ordinal);
        foreach (var (name, bytes) in updatedFiles)
        {
            if (!files.ContainsKey(name) && (name == TfBotReader.ManifestEntry || TfBotReader.TextEntries.Contains(name) || !TfBotReader.ValidEntryName(name)))
                throw new ArgumentException($"{name} cannot be an entry of {Placed.Id}");
            files[name] = bytes;
        }
        var m = TfBotWriter.ManifestOf(Current);
        if (updatedParams != null && updatedParams.Count > 0)
        {
            var brain = m["brain"] as JsonObject ?? throw new TfBotException("brain is not an object");
            var ps = brain["params"] as JsonObject ?? new JsonObject();
            foreach (var (name, v) in updatedParams) ps[name] = v;
            brain["params"] = ps;
        }
        var old = Current.Lineage!;
        m["lineage"] = new JsonObject
        {
            ["origin"] = old.Origin, ["generation"] = old.Generation + 1, ["parent"] = "sha256:" + Current.IdentityHash,
            ["games"] = old.Games + gamesDelta, ["updated"] = Stamp(Now()),
        };
        var packed = TfBotWriter.Pack(m, files);
        var next = TfBotReader.Read(packed, Path.Combine(Directory, CurrentName));
        TfBotWriter.WriteAtomic(Path.Combine(Directory, CurrentName), packed);
        // current.tfbot is the new generation from here: a failed snapshot must not make the next save repeat it.
        Current = next;
        Snapshot(packed);
        return next;
    }

    void Write(byte[] bytes)
    {
        TfBotWriter.WriteAtomic(Path.Combine(Directory!, CurrentName), bytes);
        Snapshot(bytes);
    }

    void Snapshot(byte[] bytes)
    {
        int gen = TfBotReader.Read(bytes).Lineage!.Generation, every = Placed.Learning!.KeepEvery;
        if (gen % every == 0) TfBotWriter.WriteAtomic(Path.Combine(Directory!, SnapshotName(gen)), bytes);
    }

    static string Stamp(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
