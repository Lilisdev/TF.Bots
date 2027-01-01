using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using TfBot;
using TF.Bots;

namespace TfBot.Tests;

/// <summary>The reader's checks (docs/tfbot.md): a valid file round-trips, each refusal, the
/// identity hash, and the live copy's rules (load, new line, retired and unreadable lines, atomic
/// save, snapshots). Exit code 0 when every check passes.</summary>
static class Program
{
    static int failures, checks;

    internal static void Check(bool ok, string what)
    {
        checks++;
        if (!ok) failures++;
        Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
    }

    static void Refused(string what, Func<object?> read, string reason)
    {
        try { read(); Check(false, $"refused: {what} (it was read)"); }
        catch (TfBotException e) { Check(e.Message.Contains(reason, StringComparison.Ordinal), $"refused: {what} ({e.Message})"); }
    }

    static int Main()
    {
        ReaderChecks();
        MetadataChecks();
        ModChecks();
        LiveChecks();
        LearnChecks.Run();
        OptionChecks.Run(Check);
        ShippedChecks();
        ChestChecks.Run(Check);
        WeightChecks.Run(Check);
        BrainChecks.Run(Check);
        CharacterChecks.Run(Check);
        Console.WriteLine($"{checks - failures}/{checks} checks passed");
        return failures == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ fixtures

    /// <summary>An HFNN network of <paramref name="sizes"/> (format 2 with activations for a value net, else format 1), parameters from <paramref name="seed"/>.</summary>
    internal static byte[] Net(int[] sizes, bool value, int seed = 1, int format = 0)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, true))
        {
            w.Write(Encoding.ASCII.GetBytes("HFNN"));
            if (value) { w.Write(2); w.Write((byte)3); } else w.Write(format == 0 ? 1 : format);
            w.Write(value ? 1 : 4);
            w.Write(sizes.Length);
            foreach (int s in sizes) w.Write(s);
            int n = 0;
            for (int l = 0; l + 1 < sizes.Length; l++) n += sizes[l] * sizes[l + 1] + sizes[l + 1];
            var rng = new Random(seed);
            for (int i = 0; i < n; i++) w.Write((float)(rng.NextDouble() - 0.5));
        }
        return ms.ToArray();
    }

    const string UpdateCheckUrl = "https://bots.example/check?id=lili.oracle-nnue&channel=stable";
    const string DownloadUrl = "https://bots.example/releases/oracle%20bot.tfbot";
    static readonly byte[] ValueNet = Net(new[] { 178, 8, 4, 2 }, true);
    static readonly byte[] PolicyNet = Net(new[] { 334, 8, 16 }, false);

    internal static JsonObject SearchManifest() => new()
    {
        ["format"] = "tfbot/1", ["id"] = "lili.oracle-nnue", ["name"] = "ORACLE", ["version"] = "t0h256",
        ["author"] = "Lili", ["license"] = "MIT", ["description"] = "Search bot with a value network.",
        ["modes"] = new JsonArray("versus"),
        ["brain"] = new JsonObject
        {
            ["kind"] = "tfbots.search", ["version"] = 1,
            ["params"] = new JsonObject { ["Kill"] = 4691.7837, ["KeepAway"] = 0.72277015 },
            ["value_net"] = new JsonObject { ["file"] = "value.hfnn", ["weight"] = 0.5, ["scale"] = 5000, ["top_k"] = 6, ["incremental"] = true },
            ["models"] = new JsonObject { ["walls"] = true, ["blasts"] = true, ["specials"] = new JsonArray("drill", "bramble", "laser") },
        },
        ["rules"] = new JsonObject { ["tick_hz"] = 240, ["decide_hz"] = 60, ["tfex"] = true },
    };

    internal static Dictionary<string, byte[]> SearchFiles() => new() { ["value.hfnn"] = ValueNet };

    static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, data) in entries)
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var s = e.Open(); s.Write(data);
            }
        return ms.ToArray();
    }

    /// <summary>A zip with <paramref name="mutate"/> applied to the manifest (files hashed from the entries as given).</summary>
    static byte[] With(Action<JsonObject> mutate, Dictionary<string, byte[]>? files = null)
    {
        var m = SearchManifest();
        files ??= SearchFiles();
        var hashes = new JsonObject();
        foreach (var (n, b) in files) hashes[n] = TfBotReader.Sha256(b);
        m["files"] = hashes;
        mutate(m);
        var entries = new List<(string, byte[])> { ("bot.json", Encoding.UTF8.GetBytes(m.ToJsonString())) };
        entries.AddRange(files.Select(kv => (kv.Key, kv.Value)));
        return Zip(entries.ToArray());
    }

    static JsonObject Brain(JsonObject m) => (JsonObject)m["brain"]!;

    // ------------------------------------------------------------------ reader

    static void ReaderChecks()
    {
        var bytes = TfBotWriter.Pack(SearchManifest(), SearchFiles());
        var f = TfBotReader.Read(bytes);
        Check(f.Id == "lili.oracle-nnue" && f.Name == "ORACLE" && f.Version == "t0h256" && f.Modes == TfBotModes.Versus
            && f.Brain.Known && f.Brain.Kind == "tfbots.search" && f.Brain.Params["Kill"] == 4691.7837f && f.Brain.Params.Count == 2
            && f.Brain.ValueNet is { File: "value.hfnn", Weight: 0.5f, Scale: 5000f, TopK: 6, Incremental: true }
            && f.Brain.Models is { Walls: true, Blasts: true } && f.Brain.Models.Specials.SequenceEqual(new[] { "drill", "bramble", "laser" })
            && f.Rules is { TickHz: 240, DecideHz: 60, TfEx: true } && !f.Learns && f.FileBytes["value.hfnn"].SequenceEqual(ValueNet),
            "a valid search file round-trips through the writer and the reader");
        var again = TfBotWriter.Pack(SearchManifest(), SearchFiles());
        Check(again.SequenceEqual(bytes) && TfBotReader.Read(again).IdentityHash == f.IdentityHash, "the writer is deterministic: same bot, same bytes, same identity hash");
        // The identity hash: SHA-256 of bot.json then each file in name order.
        using (var sha = System.Security.Cryptography.SHA256.Create())
        {
            var all = f.Manifest.Concat(ValueNet).ToArray();
            Check(f.IdentityHash == Convert.ToHexString(sha.ComputeHash(all)).ToLowerInvariant() && f.ShortHash == f.IdentityHash[..6],
                $"identity hash = sha256(bot.json + value.hfnn) ({f.ShortHash})");
        }
        var two = new Dictionary<string, byte[]> { ["b.hfnn"] = new byte[] { 1 }, ["a.hfnn"] = new byte[] { 2 } };
        Check(TfBotReader.Identity(new byte[] { 9 }, two) == TfBotReader.Identity(new byte[] { 9 }, new Dictionary<string, byte[]> { ["a.hfnn"] = new byte[] { 2 }, ["b.hfnn"] = new byte[] { 1 } })
            && TfBotReader.Identity(new byte[] { 9 }, two) == TfBotReader.Identity(new byte[] { 9, 2, 1 }, new Dictionary<string, byte[]>()),
            "identity hash: the files in ordinal name order whatever the dictionary's order");
        var oneMore = SearchManifest(); oneMore["description"] = "Another text.";
        Check(TfBotReader.Read(TfBotWriter.Pack(oneMore, SearchFiles())).IdentityHash != f.IdentityHash, "identity hash changes with bot.json");
        var otherNet = new Dictionary<string, byte[]> { ["value.hfnn"] = Net(new[] { 178, 8, 4, 2 }, true, 2) };
        Check(TfBotReader.Read(TfBotWriter.Pack(SearchManifest(), otherNet)).IdentityHash != f.IdentityHash, "identity hash changes with a network");

        var neural = new JsonObject
        {
            ["format"] = "tfbot/1", ["id"] = "lili.neural", ["name"] = "NEURAL", ["version"] = "a1b2c3", ["modes"] = new JsonArray("versus", "coop"),
            ["brain"] = new JsonObject { ["kind"] = "tfbots.neural", ["version"] = 1, ["policy_net"] = new JsonObject { ["file"] = "policy.hfnn" } },
        };
        var nf = TfBotReader.Read(TfBotWriter.Pack(neural, new Dictionary<string, byte[]> { ["policy.hfnn"] = PolicyNet }));
        Check(nf.Brain.Known && nf.Brain.PolicyNet == "policy.hfnn" && nf.Modes == (TfBotModes.Versus | TfBotModes.Coop), "a neural file reads (policy net, both modes)");
        var minimal = new JsonObject
        {
            ["format"] = "tfbot/1", ["id"] = "lili.warden", ["name"] = "WARDEN", ["version"] = "", ["modes"] = new JsonArray("coop"),
            ["brain"] = new JsonObject { ["kind"] = "tfbots.search", ["version"] = 1 },
        };
        var mf = TfBotReader.Read(TfBotWriter.Pack(minimal, new Dictionary<string, byte[]>()));
        Check(mf.Brain.Known && mf.Brain.Params.Count == 0 && mf.Brain.ValueNet == null && mf.Files.Count == 0, "a search file without params, net or files reads (defaults)");
        Check(mf.Author == null && mf.License == null && mf.Description == null && mf.UpdateCheckUrl == null && mf.DownloadUrl == null,
            "all descriptive metadata can be omitted");
        var future = new JsonObject
        {
            ["format"] = "tfbot/1", ["id"] = "lili.future", ["name"] = "FUTURE", ["version"] = "1", ["modes"] = new JsonArray("versus"), ["new_field"] = 3,
            ["brain"] = new JsonObject { ["kind"] = "rust.mcts", ["version"] = 7, ["anything"] = new JsonObject { ["x"] = 1 } },
        };
        var ff = TfBotReader.Read(TfBotWriter.Pack(future, new Dictionary<string, byte[]>()));
        Check(!ff.Brain.Known && ff.Brain.Kind == "rust.mcts", "an unknown brain kind reads as not known (listed, never seated); unknown top-level fields are ignored");
        // Files from before 0.3.0 name the kinds otherwise: read for ever, as the same brains.
        TfBotFile Former(JsonObject m, string kind, Dictionary<string, byte[]> files) { m = (JsonObject)m.DeepClone(); Brain(m)["kind"] = kind; return TfBotReader.Read(TfBotWriter.Pack(m, files)); }
        var fs = Former(SearchManifest(), "hyperfold.search", SearchFiles());
        Check(fs.Brain.Known && fs.Brain.Kind == TfBotReader.SearchKind && fs.Brain.Params.Count == 2 && fs.Brain.ValueNet != null, "the former name hyperfold.search still reads, as the search");
        Check(Former(neural, "hyperfold.neural", new() { ["policy.hfnn"] = PolicyNet }).Brain is { Known: true, Kind: TfBotReader.NeuralKind }, "the former name hyperfold.neural still reads");
        Check(Former(neural, "hyperfold.echo", new() { ["policy.hfnn"] = Net(new[] { 184, 8, 21 }, false) }).Brain is { Known: true, Kind: TfBotReader.EchoKind }, "the former name hyperfold.echo still reads");
        Check(!Former(minimal, "hyperfold.other", new()).Brain.Known, "another name of that family is still unknown");
        var withReadme = Zip(("bot.json", Encoding.UTF8.GetBytes(minimal.ToJsonString())), ("README.md", Encoding.UTF8.GetBytes("# hi")), ("LICENSE", Encoding.UTF8.GetBytes("MIT")));
        Check(TfBotReader.Read(withReadme).Files.Count == 0, "README.md and LICENSE are ignored");

        // Refusals: the container.
        Refused("not a zip", () => TfBotReader.Read(Encoding.UTF8.GetBytes("hello")), "not a zip");
        Refused("no bot.json", () => TfBotReader.Read(Zip(("value.hfnn", ValueNet))), "no bot.json");
        Refused("33 entries", () => TfBotReader.Read(Zip(Enumerable.Range(0, 33).Select(i => ($"f{i}.hfnn", new byte[1])).ToArray())), "33 entries");
        Refused("a path in an entry name", () => TfBotReader.Read(Zip(("bot.json", new byte[2]), ("../x.hfnn", new byte[1]))), "entry name");
        Refused("an upper-case entry name", () => TfBotReader.Read(Zip(("bot.json", new byte[2]), ("Value.hfnn", new byte[1]))), "entry name");
        Refused("a directory entry", () => TfBotReader.Read(Zip(("bot.json", new byte[2]), ("nets/", Array.Empty<byte>()))), "directories");
        Refused("an entry name of 65 characters", () => TfBotReader.Read(Zip(("bot.json", new byte[2]), (new string('a', 60) + ".hfnn", new byte[1]))), "entry name");
        Refused("an entry twice", () => TfBotReader.Read(Zip(("bot.json", new byte[2]), ("a.hfnn", new byte[1]), ("a.hfnn", new byte[1]))), "twice");
        Refused("a stored compression other than 0 or 8", () => TfBotReader.Read(Method(TfBotWriter.Pack(minimal, new Dictionary<string, byte[]>()), 12)), "compression 12");
        Refused("an encrypted entry", () => TfBotReader.Read(Flag(TfBotWriter.Pack(minimal, new Dictionary<string, byte[]>()), 1)), "encrypted");
        Refused("over 64 MiB", () => TfBotReader.Read(new byte[TfBotReader.MaxBytes + 1]), "larger than");
        Refused("an entry not listed in files", () => TfBotReader.Read(With(m => m.Remove("files"))), "not listed in files");
        Refused("a listed file missing", () => TfBotReader.Read(With(m => ((JsonObject)m["files"]!)["policy.hfnn"] = TfBotReader.Sha256(new byte[1]))), "not in the zip");
        Refused("a wrong sha256", () => TfBotReader.Read(With(m => ((JsonObject)m["files"]!)["value.hfnn"] = TfBotReader.Sha256(new byte[1]))), "sha256 differs");
        Refused("a malformed sha256", () => TfBotReader.Read(With(m => ((JsonObject)m["files"]!)["value.hfnn"] = "md5:00")), "sha256:");
        // The manifest.
        Refused("bot.json not JSON", () => TfBotReader.Read(Zip(("bot.json", Encoding.UTF8.GetBytes("{nope")))), "not UTF-8 JSON");
        Refused("a duplicate key", () => TfBotReader.Read(Zip(("bot.json", Encoding.UTF8.GetBytes("{\"format\":\"tfbot/1\",\"format\":\"tfbot/1\"}")))), "twice");
        Refused("format tfbot/2", () => TfBotReader.Read(With(m => m["format"] = "tfbot/2")), "needs a newer TF.Bots");
        Refused("format tfbot/0", () => TfBotReader.Read(With(m => m["format"] = "tfbot/0")), "format is not");
        Refused("format tfbot/-2", () => TfBotReader.Read(With(m => m["format"] = "tfbot/-2")), "format is not");
        Refused("no format", () => TfBotReader.Read(With(m => m.Remove("format"))), "format");
        Refused("an upper-case id", () => TfBotReader.Read(With(m => m["id"] = "Lili.Oracle")), "id");
        Refused("an id without author", () => TfBotReader.Read(With(m => m["id"] = "oracle")), "id");
        Refused("an id of 49 characters", () => TfBotReader.Read(With(m => m["id"] = "lili." + new string('a', 44))), "id");
        Refused("a lower-case name", () => TfBotReader.Read(With(m => m["name"] = "Oracle")), "name");
        Refused("a name of 13 characters", () => TfBotReader.Read(With(m => m["name"] = "ABCDEFGHIJKLM")), "name");
        Refused("an empty name", () => TfBotReader.Read(With(m => m["name"] = "")), "name");
        Refused("a version of 7 characters", () => TfBotReader.Read(With(m => m["version"] = "1234567")), "version");
        Check(TfBotReader.Read(With(m => { })).ReactionMs == 50, "no reaction_ms: 50 ms");
        Check(TfBotReader.Read(With(m => m["reaction_ms"] = 100)).ReactionMs == 100, "reaction_ms is read");
        Refused("a reaction time of 501 ms", () => TfBotReader.Read(With(m => m["reaction_ms"] = 501)), "reaction_ms");
        Refused("a negative reaction time", () => TfBotReader.Read(With(m => m["reaction_ms"] = -1)), "reaction_ms");
        Refused("a reaction time written as text", () => TfBotReader.Read(With(m => m["reaction_ms"] = "50")), "reaction_ms");
        Refused("a description of 201 characters", () => TfBotReader.Read(With(m => m["description"] = new string('x', 201))), "description");
        var anonymous = TfBotReader.Read(With(m => { foreach (var k in new[] { "id", "name", "version", "modes" }) m.Remove(k); }));
        Check(anonymous.Modes == TfBotModes.Versus && anonymous.Id.StartsWith("import.") && anonymous.Name.StartsWith("BOT ") && anonymous.Version.Length == 6, "optional metadata and conservative mode default");
        Refused("empty modes", () => TfBotReader.Read(With(m => m["modes"] = new JsonArray())), "modes: empty");
        Refused("an unknown mode", () => TfBotReader.Read(With(m => m["modes"] = new JsonArray("trials"))), "modes");
        Refused("a mode twice", () => TfBotReader.Read(With(m => m["modes"] = new JsonArray("versus", "versus"))), "twice");
        // The brain.
        Refused("no brain", () => TfBotReader.Read(With(m => m.Remove("brain"))), "brain");
        Refused("tfbots.search version 2", () => TfBotReader.Read(With(m => Brain(m)["version"] = 2)), "version 2 is not known");
        Refused("an unknown weight", () => TfBotReader.Read(With(m => ((JsonObject)Brain(m)["params"]!)["Bravery"] = 1)), "unknown weight");
        Refused("a weight out of range", () => TfBotReader.Read(With(m => ((JsonObject)Brain(m)["params"]!)["Kill"] = 6000)), "outside");
        Refused("a weight not a number", () => TfBotReader.Read(With(m => ((JsonObject)Brain(m)["params"]!)["Kill"] = "big")), "not a number");
        Refused("a value net not listed", () => TfBotReader.Read(With(m => ((JsonObject)Brain(m)["value_net"]!)["file"] = "other.hfnn")), "not listed");
        Refused("a value net weight over 1", () => TfBotReader.Read(With(m => ((JsonObject)Brain(m)["value_net"]!)["weight"] = 2)), "weight");
        Refused("a value net without top_k", () => TfBotReader.Read(With(m => ((JsonObject)Brain(m)["value_net"]!).Remove("top_k"))), "top_k");
        Refused("a value net of another layout", () => TfBotReader.Read(With(_ => { }, new() { ["value.hfnn"] = Net(new[] { 100, 8, 2 }, true) })), "layout 1 or 2");
        Refused("a value net that is a policy", () => TfBotReader.Read(With(_ => { }, new() { ["value.hfnn"] = PolicyNet })), "layout 1 or 2");
        Refused("a truncated network", () => TfBotReader.Read(With(_ => { }, new() { ["value.hfnn"] = ValueNet[..^4] })), "parameters");
        Refused("not an HFNN network", () => TfBotReader.Read(With(_ => { }, new() { ["value.hfnn"] = new byte[64] })), "not an HFNN");
        Refused("an unknown special arrow", () => TfBotReader.Read(With(m => ((JsonObject)Brain(m)["models"]!)["specials"] = new JsonArray("fire"))), "specials");
        Refused("a neural file without policy_net", () => TfBotReader.Read(TfBotWriter.Pack(new JsonObject
        {
            ["format"] = "tfbot/1", ["id"] = "lili.neural", ["name"] = "NEURAL", ["version"] = "1", ["modes"] = new JsonArray("versus"),
            ["brain"] = new JsonObject { ["kind"] = "tfbots.neural", ["version"] = 1 },
        }, new Dictionary<string, byte[]>())), "policy_net");
        JsonObject Echo(int version) => new()
        {
            ["format"] = "tfbot/1", ["id"] = "lili.echo", ["name"] = "ECHO", ["version"] = "1", ["modes"] = new JsonArray("versus"),
            ["brain"] = new JsonObject { ["kind"] = "tfbots.echo", ["version"] = version, ["policy_net"] = new JsonObject { ["file"] = "p.hfnn" } },
        };
        Dictionary<string, byte[]> EchoNet(int inputs, int outputs) => new() { ["p.hfnn"] = Net(new[] { inputs, 8, outputs }, false) };
        var ef = TfBotReader.Read(TfBotWriter.Pack(Echo(1), EchoNet(184, 21)));
        Check(ef.Brain.Known && ef.Brain.Kind == TfBotReader.EchoKind && ef.Brain.PolicyNet == "p.hfnn", "an Echo file reads");
        Refused("an Echo network of 178 inputs", () => TfBotReader.Read(TfBotWriter.Pack(Echo(1), EchoNet(178, 21))), "Echo network");
        Refused("an Echo network of 12 outputs", () => TfBotReader.Read(TfBotWriter.Pack(Echo(1), EchoNet(184, 12))), "Echo network");
        JsonObject Habits(string name, float v) { var m = Echo(1); ((JsonObject)m["brain"]!)["params"] = new JsonObject { [name] = v }; return m; }
        Check(ef.Brain.Params.Count == 0 && TfBotReader.Read(TfBotWriter.Pack(Habits("LastDodge", 6), EchoNet(184, 21))).Brain.Params["LastDodge"] == 6f, "an Echo file may set its habits");
        Refused("an unknown habit", () => TfBotReader.Read(TfBotWriter.Pack(Habits("Kill", 1000), EchoNet(184, 21))), "unknown weight");
        Refused("a habit out of range", () => TfBotReader.Read(TfBotWriter.Pack(Habits("LastDodge", 60), EchoNet(184, 21))), "outside");
        Refused("Echo version 2", () => TfBotReader.Read(TfBotWriter.Pack(Echo(2), EchoNet(184, 21))), "not known");
        Refused("a policy of 13 outputs", () => TfBotReader.Read(TfBotWriter.Pack(new JsonObject
        {
            ["format"] = "tfbot/1", ["id"] = "lili.neural", ["name"] = "NEURAL", ["version"] = "1", ["modes"] = new JsonArray("versus"),
            ["brain"] = new JsonObject { ["kind"] = "tfbots.neural", ["version"] = 1, ["policy_net"] = new JsonObject { ["file"] = "p.hfnn" } },
        }, new Dictionary<string, byte[]> { ["p.hfnn"] = Net(new[] { 334, 8, 13 }, false) })), "policy network");
        Refused("learning mode \"offline\"", () => TfBotReader.Read(With(m => m["learning"] = new JsonObject { ["mode"] = "offline" })), "learning.mode");
        Refused("keep_every 0", () => TfBotReader.Read(With(m => m["learning"] = new JsonObject { ["mode"] = "online", ["keep_every"] = 0 })), "keep_every");
        Refused("a lineage origin that is not a sha256", () => TfBotReader.Read(With(m => m["lineage"] = new JsonObject { ["origin"] = "abc", ["generation"] = 0 })), "lineage.origin");
        Refused("the writer packs nothing invalid", () => TfBotWriter.Pack(new JsonObject { ["format"] = "tfbot/1" }, new Dictionary<string, byte[]>()), "brain");
    }

    static void MetadataChecks()
    {
        var m = SearchManifest();
        m["updateCheckUrl"] = UpdateCheckUrl;
        var checkOnly = TfBotReader.Read(TfBotWriter.Pack(m, SearchFiles()));
        Check(checkOnly.UpdateCheckUrl == UpdateCheckUrl && checkOnly.DownloadUrl == null, "updateCheckUrl alone round-trips verbatim");
        m.Remove("updateCheckUrl");
        m["downloadUrl"] = DownloadUrl;
        var downloadOnly = TfBotReader.Read(TfBotWriter.Pack(m, SearchFiles()));
        Check(downloadOnly.DownloadUrl == DownloadUrl && downloadOnly.UpdateCheckUrl == null, "downloadUrl alone round-trips verbatim");
        string longest = DownloadUrl.PadRight(TfBotReader.MaxUrl, 'a');
        Check(TfBotReader.Read(With(m => m["downloadUrl"] = longest)).DownloadUrl == longest, "a URL at the length limit reads");
        foreach (var key in new[] { "updateCheckUrl", "downloadUrl" })
        {
            Refused($"{key} null", () => TfBotReader.Read(With(m => m[key] = null)), key);
            Refused($"{key} not a string", () => TfBotReader.Read(With(m => m[key] = 3)), key);
            foreach (var bad in new[] { "", "oracle.tfbot", "http://bots.example/", "file:///bots", "https:///path", "https://user:pass@bots.example/",
                "https://@bots.example/", "https://bots.example/a b", "https://bots.example/\n", "https://bots.example/%zz", longest + "a" })
                Refused($"{key} invalid ({(bad.Length > 60 ? "too long" : bad.Replace("\n", "\\n"))})", () => TfBotReader.Read(With(m => m[key] = bad)), key);
        }
        foreach (var key in new[] { "format", "brain" })
            Refused($"URL metadata cannot replace {key}", () => TfBotReader.Read(With(m => { m["downloadUrl"] = DownloadUrl; m.Remove(key); })), key);
    }

    static void ModChecks()
    {
        string root = Path.Combine(Path.GetTempPath(), "tfbot-mod-" + Guid.NewGuid().ToString("N"));
        try
        {
            string updates = Directory.CreateDirectory(Path.Combine(root, "Saves", "TF.Bots", "Updates")).FullName;
            string player = Directory.CreateDirectory(Path.Combine(root, "Bots")).FullName;
            string shipped = Directory.CreateDirectory(Path.Combine(root, "mod", "bots")).FullName;
            string path = Path.Combine(updates, "oracle.tfbot");
            var warnings = new List<string>();
            void Warn(string message, params object?[] args) => warnings.Add(message);
            TfBotFile Choose(string? folder) => BotFiles.Choose(BotFiles.List(folder, player, [shipped], Warn), folder, Warn).Values.Single();
            var m = SearchManifest();
            File.WriteAllBytes(Path.Combine(player, "oracle.tfbot"), TfBotWriter.Pack(m, SearchFiles()));
            m["version"] = "zzzzzz";
            File.WriteAllBytes(Path.Combine(shipped, "oracle.tfbot"), TfBotWriter.Pack(m, SearchFiles()));
            m["version"] = "000001";
            m["updateCheckUrl"] = UpdateCheckUrl;
            m["downloadUrl"] = DownloadUrl;
            File.WriteAllBytes(path, TfBotWriter.Pack(m, SearchFiles()));
            var bot = Choose(updates);
            Check(bot.Source == path && bot.Version == "000001" && bot.Author == "Lili" && bot.License == "MIT" && bot.Description == "Search bot with a value network."
                && bot.UpdateCheckUrl == UpdateCheckUrl && bot.DownloadUrl == DownloadUrl && warnings.Count == 0,
                "mod: the installed update wins by id even with a lower version; its metadata reads");
            Check(bot.Modes == TfBotModes.Versus && bot.Brain.Params["KeepAway"] == 0.72277015f && bot.Brain.ValueNet is { Weight: 0.5f, Scale: 5000f, TopK: 6, Incremental: true }
                && bot.Brain.Models is { Walls: true, Blasts: true } && bot.FileBytes[bot.Brain.ValueNet.File].SequenceEqual(ValueNet),
                "mod: the update keeps the engine settings and network");
            string another = Directory.CreateDirectory(Path.Combine(root, "another", "bots")).FullName;
            m["id"] = "someone.else"; File.WriteAllBytes(Path.Combine(another, "else.tfbot"), TfBotWriter.Pack(m, SearchFiles())); m["id"] = SearchManifest()["id"]!.GetValue<string>();
            var both = BotFiles.Choose(BotFiles.List(null, player, [shipped, another], Warn), null, Warn);
            Check(both.Count == 2 && both["someone.else"].Source == Path.Combine(another, "else.tfbot") && BotFiles.List(null, player, [], Warn).Count() == 1, "mod: the bots of every mod that brings some, and the player's alone without any");
            Check(Choose(null).Version == "zzzzzz", "mod: outside the browser the highest ordinal version wins");
            File.WriteAllBytes(path, With(m => m["downloadUrl"] = "http://bots.example/"));
            Check(Choose(updates).Version == "zzzzzz" && warnings.Count == 1, "mod: a refused browser update warns and falls back to the normal selection");
            string invalid = Encoding.UTF8.GetString(bot.Manifest).Replace(DownloadUrl, @"https://bots.example/\uD800");
            File.WriteAllBytes(path, Zip(("bot.json", Encoding.UTF8.GetBytes(invalid)), ("value.hfnn", ValueNet)));
            Check(Choose(updates).Version == "zzzzzz" && warnings.Count == 2, "mod: a broken Unicode escape in a URL does not interrupt the scan");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    /// <summary>The zip with its first entry's compression method set to <paramref name="method"/> (local and central headers).</summary>
    static byte[] Method(byte[] zip, int method) => Patch(zip, 0x04034b50, 8, method, 0x02014b50, 10);
    static byte[] Flag(byte[] zip, int flag) => Patch(zip, 0x04034b50, 6, flag, 0x02014b50, 8);

    static byte[] Patch(byte[] zip, uint localSig, int localAt, int value, uint centralSig, int centralAt)
    {
        var b = (byte[])zip.Clone();
        for (int i = 0; i + 4 <= b.Length; i++)
        {
            uint sig = BitConverter.ToUInt32(b, i);
            if (sig == localSig) { b[i + localAt] = (byte)value; b[i + localAt + 1] = (byte)(value >> 8); localSig = 0; }
            else if (sig == centralSig) { b[i + centralAt] = (byte)value; b[i + centralAt + 1] = (byte)(value >> 8); break; }
        }
        return b;
    }

    // ------------------------------------------------------------------ live copies

    internal static JsonObject Learner(int keepEvery = 3)
    {
        var m = SearchManifest();
        m["id"] = "lili.learner"; m["name"] = "LEARNER";
        m["learning"] = new JsonObject { ["mode"] = "online", ["save_every_games"] = 1, ["keep_every"] = keepEvery };
        return m;
    }

    static void LiveChecks()
    {
        string root = Path.Combine(Path.GetTempPath(), "tfbot-tests-" + Guid.NewGuid().ToString("N")[..8]);
        try { LiveChecks(root); }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    static void LiveChecks(string root)
    {
        string bots = Path.Combine(root, "Bots"), live = Path.Combine(bots, ".live");
        Directory.CreateDirectory(bots);
        DateTimeOffset clock = new(2026, 12, 17, 3, 10, 0, TimeSpan.Zero);
        Func<DateTimeOffset> now = () => clock;

        // A fixed bot: the placed file plays, no live folder.
        string fixedPath = Path.Combine(bots, "oracle.tfbot");
        File.WriteAllBytes(fixedPath, TfBotWriter.Pack(SearchManifest(), SearchFiles()));
        var fixedBot = TfBotLive.Open(fixedPath, live, now);
        Check(fixedBot.How == "fixed" && fixedBot.Directory == null && !Directory.Exists(live), "a fixed bot plays its placed file and gets no live copy");
        Check(Throws<InvalidOperationException>(() => fixedBot.Save(new Dictionary<string, byte[]>(), 1)), "a fixed bot cannot save");
        var offMode = Learner(); offMode["learning"] = new JsonObject { ["mode"] = "none" };
        string offPath = Path.Combine(bots, "off.tfbot");
        File.WriteAllBytes(offPath, TfBotWriter.Pack(offMode, SearchFiles()));
        Check(TfBotLive.Open(offPath, live, now).How == "fixed" && !Directory.Exists(live), "learning mode \"none\" is a fixed bot");

        // A learning bot: a new line, generation 0 written (and snapshot 0).
        string placedPath = Path.Combine(bots, "learner.tfbot");
        var learner = Learner();
        learner["updateCheckUrl"] = UpdateCheckUrl;
        learner["downloadUrl"] = DownloadUrl;
        File.WriteAllBytes(placedPath, TfBotWriter.Pack(learner, SearchFiles()));
        byte[] placedBytes = File.ReadAllBytes(placedPath);
        var a = TfBotLive.Open(placedPath, live, now);
        string dir = Path.Combine(live, "lili.learner"), current = Path.Combine(dir, "current.tfbot");
        Check(a.How == "new line" && a.Generation == 0 && File.Exists(current) && a.Current.Lineage!.Origin == "sha256:" + a.Placed.IdentityHash
            && a.Current.Lineage.Parent == null && a.Current.Lineage.Games == 0 && a.Current.Lineage.Updated == "2026-12-17T03:10:00Z"
            && File.Exists(Path.Combine(dir, "gen-000000.tfbot")),
            "a learning bot starts a new line: current.tfbot at generation 0 (origin = the placed identity), snapshot gen-000000");

        // Save: a dummy weight change, the lineage moves on, written atomically, snapshots every keep_every (3).
        var hashes = new List<string> { a.Current.IdentityHash };
        for (int g = 1; g <= 7; g++)
        {
            clock = clock.AddMinutes(1);
            var net = (byte[])a.Current.FileBytes["value.hfnn"].Clone();
            int last = net.Length - 4;
            BitConverter.GetBytes(BitConverter.ToSingle(net, last) + 0.01f).CopyTo(net, last);
            string parent = a.Current.IdentityHash;
            var next = a.Save(new Dictionary<string, byte[]> { ["value.hfnn"] = net }, 3, g == 2 ? new Dictionary<string, float> { ["Kill"] = 3000f } : null);
            hashes.Add(next.IdentityHash);
            if (g == 1)
                Check(next.Lineage!.Generation == 1 && next.Lineage.Parent == "sha256:" + parent && next.Lineage.Games == 3 && next.Lineage.Origin == a.Current.Lineage!.Origin
                    && next.FileBytes["value.hfnn"].SequenceEqual(net) && next.Id == "lili.learner" && next.IdentityHash != parent
                    && TfBotReader.Read(current).IdentityHash == next.IdentityHash && !File.Exists(current + ".tmp"),
                    "save: generation + 1, parent = the former identity, games added, the network replaced, the same id, current.tfbot rewritten, no .tmp left");
            if (g == 2) Check(next.Brain.Params["Kill"] == 3000f && next.Brain.Params["KeepAway"] == 0.72277015f, "save: updated weights replace brain.params values, the others stay");
        }
        var snaps = Directory.GetFiles(dir, "gen-*.tfbot").Select(Path.GetFileName).OrderBy(n => n).ToArray();
        Check(snaps.SequenceEqual(new[] { "gen-000000.tfbot", "gen-000003.tfbot", "gen-000006.tfbot" }), $"snapshots every keep_every (3) generations: {string.Join(", ", snaps)}");
        Check(TfBotReader.Read(Path.Combine(dir, "gen-000003.tfbot")).IdentityHash == hashes[3] && hashes.Distinct().Count() == hashes.Count,
            "a snapshot is that generation's file; every generation has its own identity hash");
        Check(File.ReadAllBytes(placedPath).SequenceEqual(placedBytes), "the placed file is never written");

        // Reopen: the live copy is loaded (the improved version).
        var b = TfBotLive.Open(placedPath, live, now);
        Check(b.How == "live" && b.Generation == 7 && b.Current.IdentityHash == hashes[7] && b.Current.Lineage!.Games == 21, "reopening loads the live copy (generation 7, 21 games)");

        Check(b.Current.UpdateCheckUrl == UpdateCheckUrl && b.Current.DownloadUrl == DownloadUrl, "the live copy preserves both URLs after saving and reopening");

        // Atomic save: a stale .tmp from a crash before the rename leaves current.tfbot as it was, and the next save replaces the .tmp.
        File.WriteAllBytes(current + ".tmp", new byte[] { 1, 2, 3 });
        var c = TfBotLive.Open(placedPath, live, now);
        Check(c.How == "live" && c.Generation == 7, "a crash before the rename (a stale current.tfbot.tmp) leaves the former generation loaded");
        c.Save(new Dictionary<string, byte[]>(), 1);
        Check(!File.Exists(current + ".tmp") && TfBotReader.Read(current).Lineage!.Generation == 8, "the next save overwrites the stale .tmp and renames it over current.tfbot");
        string atomicPath = Path.Combine(root, "atomic.bin");
        File.WriteAllBytes(atomicPath, new byte[] { 7 });
        TfBotWriter.WriteAtomic(atomicPath, new byte[] { 8, 9 });
        Check(File.ReadAllBytes(atomicPath).SequenceEqual(new byte[] { 8, 9 }) && !File.Exists(atomicPath + ".tmp"), "WriteAtomic: tmp, fsync, rename over the target");

        // A corrupt live file: the placed file plays (a new line), the corrupt file is moved aside, not deleted.
        byte[] corrupt = File.ReadAllBytes(current); corrupt[corrupt.Length / 2] ^= 0xff;
        File.WriteAllBytes(current, corrupt);
        var d = TfBotLive.Open(placedPath, live, now);
        var unreadable = Directory.GetDirectories(dir, "unreadable-*");
        Check(d.Generation == 0 && d.Current.Lineage!.Origin == "sha256:" + d.Placed.IdentityHash && d.How.StartsWith("new line", StringComparison.Ordinal)
            && unreadable.Length == 1 && File.ReadAllBytes(Path.Combine(unreadable[0], "current.tfbot")).SequenceEqual(corrupt)
            && File.Exists(Path.Combine(unreadable[0], "gen-000006.tfbot")),
            $"a corrupt live file falls back to the placed file; it and its snapshots are kept in {Path.GetFileName(unreadable.FirstOrDefault() ?? "?")}/");

        // A replaced placed file: a new line; the former line moves to retired-<old origin, 12 hex>/.
        for (int g = 0; g < 2; g++) d.Save(new Dictionary<string, byte[]>(), 1);
        string oldOrigin = d.Current.Lineage!.Origin;
        var replaced = Learner(); replaced["description"] = "A new start.";
        File.WriteAllBytes(placedPath, TfBotWriter.Pack(replaced, SearchFiles()));
        var e = TfBotLive.Open(placedPath, live, now);
        string retired = Path.Combine(dir, "retired-" + oldOrigin.Substring(7, 12));
        Check(e.Generation == 0 && e.Current.Lineage!.Origin == "sha256:" + e.Placed.IdentityHash && e.Current.Lineage.Origin != oldOrigin
            && TfBotReader.Read(Path.Combine(retired, "current.tfbot")).Lineage!.Generation == 2 && Directory.Exists(unreadable[0]),
            $"a replaced placed file starts a new line; the former one is in {Path.GetFileName(retired)}/ (and the older folders stay)");
        // Back to the first placed file: its line was retired (not deleted), a new line again, a second retired folder.
        File.WriteAllBytes(placedPath, placedBytes);
        var f2 = TfBotLive.Open(placedPath, live, now);
        Check(f2.Generation == 0 && Directory.GetDirectories(dir, "retired-*").Length == 2, "nothing is ever deleted: each former line has its own retired folder");
        // Another id in a live file under this id's folder (copied by hand): not loaded.
        var other = SearchManifest(); other["id"] = "lili.someone"; other["learning"] = new JsonObject { ["mode"] = "online" };
        other["lineage"] = new JsonObject { ["origin"] = "sha256:" + f2.Placed.IdentityHash, ["generation"] = 5 };
        File.WriteAllBytes(current, TfBotWriter.Pack(other, SearchFiles()));
        Check(TfBotLive.Open(placedPath, live, now).Generation == 0, "a live file of another id is not loaded even with the right origin");
        // A shared current.tfbot is a normal .tfbot: placed elsewhere, it starts its own line.
        string shared = Path.Combine(bots, "shared.tfbot");
        File.Copy(Path.Combine(retired, "current.tfbot"), shared);
        var s = TfBotLive.Open(shared, Path.Combine(root, "other-live"), now);
        Check(s.Generation == 0 && s.Current.Lineage!.Origin == "sha256:" + s.Placed.IdentityHash && s.Placed.Lineage!.Generation == 2,
            "a shared current.tfbot is a new placed file: a new line from its identity");
    }

    /// <summary>The bots of TF.HyperfoldBots (hyperfold-bots/bots, first written by `Bot.Arena tfbot-export`) all read.</summary>
    static void ShippedChecks()
    {
        string? dir = null;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null && dir == null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "hyperfold-bots", "bots"))) dir = Path.Combine(d.FullName, "hyperfold-bots", "bots");
        var files = dir == null ? Array.Empty<string>() : Directory.GetFiles(dir, "*.tfbot").OrderBy(f => f, StringComparer.Ordinal).ToArray();
        var read = new List<TfBotFile>();
        foreach (var f in files)
        {
            try { read.Add(TfBotReader.Read(f)); }
            catch (TfBotException e) { Check(false, $"hyperfold-bots/bots/{Path.GetFileName(f)}: {e.Message}"); }
        }
        // User, 1/1: ebe1kenobi's bots, ported as .tfbot (« pas de license = open bar. transforme les bots de ebe1kenobi en .tfbot »). Ours are checked apart.
        var theirs = read.Where(f => f.Brain.Kind.StartsWith("ebe1kenobi.", StringComparison.Ordinal)).ToList();
        Check(theirs.Count >= 1 && theirs.All(f => f.Author == "ebe1kenobi" && (f.Description ?? "").Contains("github.com/ebe1kenobi/") && f.Modes == TfBotModes.Versus), $"ebe1kenobi's bots credited, Versus ({string.Join(", ", theirs.Select(f => f.Name))})");
        var ours = read.Except(theirs).ToList(); int shipped = read.Count; read = ours;
        var policies = read.Where(f => f.Brain.PolicyNet != null).ToArray();
        var incremental = read.Where(f => f.Brain.ValueNet?.Incremental == true).ToArray();
        // User, 22/12: only the best bot of each algorithm and style is published.
        Check(read.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "DRIFT", "ECHO", "ORACLE", "PEBBLE", "PROTEAN", "QUIVER", "RUMBLE", "SWIRL", "TRACE", "WARDEN", "ZEALOT" }), "one bot per algorithm and style");
        Check(policies.Where(f => f.Brain.Kind == TfBotReader.NeuralKind).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "PROTEAN", "TRACE" }), "two direct policies: TRACE, and PROTEAN that mutates itself (1/1)");
        Check(policies.Where(f => f.Brain.Kind == TfBotReader.EchoKind).Select(f => f.Name).SequenceEqual(new[] { "ECHO" }), "one bot that imitates a player");
        // User, 28/12: PEBBLE plays without a network, by rules and search only.
        Check(read.Where(f => f.Brain.ValueNet == null && f.Brain.PolicyNet == null).Select(f => f.Name).SequenceEqual(new[] { "PEBBLE" }) && read.Single(f => f.Name == "PEBBLE") is { Modes: TfBotModes.Versus, Brain.Kind: TfBotReader.SearchKind } p
            && !p.Files.Keys.Any(k => k.EndsWith(".hfnn")), "one bot without any network");
        Check(incremental.Select(f => f.Name).SequenceEqual(new[] { "QUIVER" }), "one incremental evaluator");
        Check(read.Where(f => f.Brain.Params.TryGetValue("NoShoot", out var n) && n >= 1f).Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "RUMBLE" }), "one bot never shoots");
        // User, 24/12: SWIRL makes long hyperdashes, shoots across them and shoots arrows down to defend itself.
        Check(read.Single(f => f.Name == "SWIRL").Brain.Params is var w && w.GetValueOrDefault("HyperFar") > 0 && w.GetValueOrDefault("Across") > 0 && w.GetValueOrDefault("Tink") > 0, "SWIRL's own ways");
        // User, 30/12: DRIFT never jumps; SWIRL dodges only into a hyperdash, or to catch an arrow.
        foreach (var (rule, name) in new[] { ("NoJump", "DRIFT"), ("NoPlainDodge", "SWIRL") })
            Check(read.Where(f => f.Brain.Params.TryGetValue(rule, out var n) && n >= 1f).Select(f => f.Name).SequenceEqual(new[] { name }), $"{rule}: {name} alone");
        // User, 28/12: DRIFT goes fast and round the level, by wall hyperdashes and cancelled slides.
        Check(read.Single(f => f.Name == "DRIFT").Brain.Params is var l && l.GetValueOrDefault("Skate") >= 1 && l.GetValueOrDefault("StratTour") > 0 && l.GetValueOrDefault("StratPull") > 0 && l.GetValueOrDefault("Speed") > 0, "DRIFT's own ways");
        // A bot declares its CPU and its memory (user, 1/1); out of their ranges the file is refused.
        byte[] WithRules(JsonObject r) { var m = SearchManifest(); m["rules"] = r; return TfBotWriter.Pack(m, new Dictionary<string, byte[]>()); }
        Check(TfBotReader.Read(WithRules(new JsonObject { ["nodes_per_second"] = 150000, ["memory_mib"] = 96 })).Rules is { NodesPerSecond: 150000, MemoryMib: 96 }, "CPU and memory are read from rules");
        Check(Throws<TfBotException>(() => TfBotReader.Read(WithRules(new JsonObject { ["memory_mib"] = 0 }))) && Throws<TfBotException>(() => TfBotReader.Read(WithRules(new JsonObject { ["memory_mib"] = 5000 }))), "a memory out of 1 to 4096 MiB is refused");
        { var m = SearchManifest(); m["rules"] = new JsonObject { ["memory_mib"] = 1 }; var big = new byte[(1 << 20) + 1]; m["brain"]!["value_net"] = new JsonObject { ["file"] = "value.hfnn", ["weight"] = 0.5, ["scale"] = 5000, ["top_k"] = 6, ["incremental"] = true };
          string why = ""; try { TfBotReader.Read(TfBotWriter.Pack(m, new Dictionary<string, byte[]> { ["value.hfnn"] = big })); } catch (TfBotException e) { why = e.Message; }
          Check(why.Contains("memory_mib"), "a bot whose data is more than the memory it declares is refused: " + why); }
        // ebe1kenobi's bots (1/1): a file of their kinds is read and seated, another version refused; a kind nobody knows still asks for a newer TF.Bots.
        foreach (string kind in new[] { TfBotReader.NovaKind, TfBotReader.JimmyKind, TfBotReader.KeplerKind })
        {
            byte[] Theirs(int version) { var m = SearchManifest(); m["brain"] = new JsonObject { ["kind"] = kind, ["version"] = version }; return TfBotWriter.Pack(m, new Dictionary<string, byte[]>()); }
            Check(TfBotReader.Read(Theirs(1)).Brain is { Known: true } b && b.Kind == kind, $"a file of kind {kind} is read and seated");
            Check(Throws<TfBotException>(() => TfBotReader.Read(Theirs(2))), $"{kind} version 2 is refused");
        }
        Check(theirs.Select(f => f.Brain.Kind).OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(new[] { TfBotReader.JimmyKind, TfBotReader.KeplerKind, TfBotReader.NovaKind }), "JIMMY, KEPLER and NOVA are shipped");
        Check(new TfBotBrain { Kind = "someone.else" }.WhyUnknown.Contains("newer"), "an unknown kind asks for a newer TF.Bots");
        Check(files.Length == shipped && ours.Count == 11 && read.All(f => f.Brain.Known && !f.Learns) && read.Select(f => f.Id).Distinct().Count() == 11,
            $"hyperfold-bots: {read.Count} shipped bots read ({string.Join(", ", read.Select(f => $"{f.Name} {f.Version} {f.ShortHash}"))})");
    }

    static bool Throws<T>(Action a) where T : Exception
    {
        try { a(); return false; } catch (T) { return true; }
    }
}
