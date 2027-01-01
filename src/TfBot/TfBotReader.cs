using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TfBot;

/// <summary>Reads and validates a <c>.tfbot</c> exactly as docs/tfbot.md says: the zip's limits and
/// entry names, the manifest's fields, the brain kinds this reader knows, the search weights' names
/// and ranges, the networks' sha256, and computes the identity hash. Anything it refuses throws
/// <see cref="TfBotException"/> with the reason. No dependency besides the .NET base library.</summary>
public static class TfBotReader
{
    public const string Format = "tfbot/1";
    public const string ManifestEntry = "bot.json";
    public const long MaxBytes = 64L << 20;
    public const int MaxEntries = 32, MaxEntryName = 64, MaxId = 48, MaxName = 12, MaxVersion = 6, MaxDescription = 200;
    public const int MaxUrl = 2048;
    public const string SearchKind = "tfbots.search", NeuralKind = "tfbots.neural", NovaKind = "ebe1kenobi.nova", JimmyKind = "ebe1kenobi.jimmy", KeplerKind = "ebe1kenobi.kepler", EchoKind = "tfbots.echo";
    /// <summary>The kinds' names in files from before TF.Bots 0.3.0: read for ever, as the names above.</summary>
    static string CurrentKind(string kind) => kind switch { "hyperfold.search" => SearchKind, "hyperfold.neural" => NeuralKind, "hyperfold.echo" => EchoKind, _ => kind };
    public const int SearchVersion = 1, NeuralVersion = 1, NovaVersion = 1, JimmyVersion = 1, KeplerVersion = 1, EchoVersion = 1;
    /// <summary>Entries a reader ignores (free text for people).</summary>
    public static readonly IReadOnlyList<string> TextEntries = new[] { "README.md", "LICENSE" };
    /// <summary>The special arrows <c>brain.models.specials</c> may name (bombs are <c>blasts</c>).</summary>
    public static readonly IReadOnlyList<string> SpecialArrows = new[] { "laser", "bramble", "drill", "bolt", "toy", "feather", "trigger", "prism" };

    /// <summary>Weights that are switches: the brain only asks whether they reach 1. Never learned, or a bot that
    /// must not shoot would shoot in the games that try 0.9.</summary>
    public static readonly IReadOnlyList<string> SwitchParams = new[] { "NoShoot", "NoJump", "NoPlainDodge", "Acrobat", "Skate", "HyperOnly", "AdaptiveReplies" };

    /// <summary><c>tfbots.search</c> version 1's weights: TF.Bots' BotParams fields and their
    /// BotParamRange (TF.Bots' Bot.Arena `test --only tfbot` checks this table against BotParams).</summary>
    public static readonly IReadOnlyList<(string Name, float Min, float Max)> SearchParams = new (string, float, float)[]
    {
        ("Death", -20000f, -3000f), ("DeathFrame", 0f, 100f), ("Kill", 500f, 5000f), ("AllyHitFrac", 0f, 1f),
        ("TeamKill", 0f, 3f), ("HurryKill", 0f, 3f), ("HurryFrames", 0f, 10000f), ("KillFrame", 0f, 100f),
        ("Margin", 0f, 200f), ("WorstWeight", 0f, 1f), ("WastedShot", 0f, 200f), ("WallShot", 0f, 2000f),
        ("AdaptiveReplies", 0f, 17f), ("AdaptiveKeep", 0f, 48f), ("CatchBonus", 0f, 200f), ("NavBonus", 0f, 200f),
        ("Quiver1", 0f, 400f), ("Quiver2", 0f, 400f), ("Quiver3", 0f, 400f), ("QuiverMore", 0f, 100f),
        ("Gain", 0f, 100f), ("Chest", 0f, 300f), ("Cooldown", 0f, 100f), ("PickupDist0", 0f, 3f),
        ("PickupDist1", 0f, 3f), ("Centre", 0f, 0.5f), ("LineThreat", 0f, 300f), ("LineFar", 0f, 1f),
        ("LineNear", 20f, 320f), ("LineChance", 0f, 300f), ("StompHeight", 0f, 3f), ("StompClamp", 0f, 100f),
        ("StompDx", 0f, 100f), ("Approach", 0f, 1f), ("KeepAway", 0f, 1f), ("KeepAwayCap", 0f, 320f),
        ("MiasmaRoom", 0f, 30f),
        ("StratPull", 0f, 6f), ("StratChest", 0f, 1f), ("StratArrow", 0f, 1f), ("StratCentre", 0f, 1f), ("StratTop", 0f, 1f), ("StratSurvive", 0f, 1f), ("StratAttack", 0f, 1f), ("StratTour", 0f, 1f), ("Skate", 0f, 1f),
        ("NoShoot", 0f, 1f), ("NoJump", 0f, 1f), ("NoPlainDodge", 0f, 1f), ("Anticipate", 0f, 12f), ("Acrobat", 0f, 1f), ("Speed", 0f, 10f), ("HyperOnly", 0f, 1f), ("Hyper", 0f, 2000f), ("Still", 0f, 100f), ("WrapDown", 0f, 2000f),
        ("Taunt", 0f, 10f), ("TauntNear", 10f, 100f), ("TauntFar", 40f, 200f),
        ("High", 0f, 3f), ("Hole", 0f, 3f), ("Hunt", 0f, 3f), ("HyperFar", 0f, 10f), ("Across", 0f, 600f), ("Tink", 0f, 600f),
    };

    /// <summary><c>tfbots.echo</c> version 1's habits (EchoHabits): in frames, 0 (the default) turns one off.</summary>
    public static readonly IReadOnlyList<(string Name, float Min, float Max)> EchoParams = new (string, float, float)[]
    {
        ("LastDodge", 0f, 20f), ("HeadDodge", 0f, 20f), ("TrueAim", 0f, 40f),
    };

    /// <summary>The value network's input counts (layouts 1 and 2).</summary>
    public static readonly IReadOnlyList<int> ValueNetInputs = new[] { 130, 178 };
    /// <summary>The policy network's outputs: the 12 button logits, or 16 with the hold head (4 durations).</summary>
    public static readonly IReadOnlyList<int> PolicyNetOutputs = new[] { 12, 16 };

    public static TfBotFile Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new TfBotException("no such file");
        if (info.Length > MaxBytes) throw new TfBotException($"file larger than {MaxBytes} bytes");
        return Read(File.ReadAllBytes(path), path);
    }

    public static TfBotFile Read(byte[] bytes, string? source = null)
    {
        if (bytes.Length > MaxBytes) throw new TfBotException($"file larger than {MaxBytes} bytes");
        var entries = ZipDirectory.Read(bytes);
        var data = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes, false), ZipArchiveMode.Read);
            if (zip.Entries.Count != entries.Count) throw new TfBotException("the zip's directory does not match its entries");
            long total = 0;
            foreach (var e in zip.Entries)
            {
                var d = entries.FirstOrDefault(x => x.Name == e.FullName) ?? throw new TfBotException($"entry {e.FullName}: not in the zip's directory");
                if (TextEntries.Contains(e.FullName)) continue;
                total += d.Size;
                if (total > MaxBytes) throw new TfBotException($"entries larger than {MaxBytes} bytes in total");
                data[e.FullName] = ReadEntry(e, d.Size);
            }
        }
        catch (InvalidDataException e) { throw new TfBotException("not a valid zip: " + e.Message); }
        if (!data.TryGetValue(ManifestEntry, out var manifest)) throw new TfBotException("no bot.json");
        return Parse(manifest, data, source);
    }

    public const int MaxReactionMs = 500, DefaultReactionMs = 50, DefaultMemoryMib = 64;

    static byte[] ReadEntry(ZipArchiveEntry e, long size)
    {
        using var s = e.Open();
        var buffer = new byte[size];
        int at = 0;
        while (at < buffer.Length) { int n = s.Read(buffer, at, buffer.Length - at); if (n <= 0) break; at += n; }
        if (at != buffer.Length || s.ReadByte() >= 0) throw new TfBotException($"entry {e.FullName}: size differs from the zip's directory");
        return buffer;
    }

    /// <summary>"tfbot/" and a whole number above this reader's: a file from a later TF.Bots, not a broken one.</summary>
    static bool NewerFormat(string format) =>
        format.StartsWith("tfbot/", StringComparison.Ordinal) && int.TryParse(format.AsSpan(6), NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 1;

    static TfBotFile Parse(byte[] manifest, Dictionary<string, byte[]> data, string? source)
    {
        JsonDocument doc;
        try
        {
            string text = new UTF8Encoding(false, true).GetString(manifest);
            doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 16 });
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or ArgumentException) { throw new TfBotException("bot.json is not UTF-8 JSON: " + e.Message); }
        using (doc)
        {
            var root = Obj(doc.RootElement, "bot.json");
            string format = Str(root, "format", true)!;
            if (NewerFormat(format)) throw new TfBotException($"format \"{format}\": needs a newer TF.Bots");
            if (format != Format) throw new TfBotException($"format is not \"{Format}\"");
            // Anonymous files are separate per manifest, never an update to another author's bot.
            string fingerprint = Sha256(manifest).Substring(7, 24);
            string id = Str(root, "id", false) ?? "import." + fingerprint;
            if (!ValidId(id)) throw new TfBotException($"id \"{id}\": author.name in [a-z0-9.-], at most {MaxId} characters");
            string name = Str(root, "name", false) ?? "BOT " + fingerprint.Substring(0, 6).ToUpperInvariant();
            if (name.Length == 0 || name.Length > MaxName || name.Trim().Length == 0 || name.Any(c => !(c is >= 'A' and <= 'Z' or >= '0' and <= '9' or ' ')))
                throw new TfBotException($"name \"{name}\": upper-case letters, digits and spaces, 1 to {MaxName} characters");
            string version = Str(root, "version", false) ?? fingerprint.Substring(0, 6);
            if (version.Length > MaxVersion || version.Any(c => c < 0x21 || c > 0x7e)) throw new TfBotException($"version \"{version}\": at most {MaxVersion} printable ASCII characters, no space");
            string? description = Str(root, "description", false);
            if (description != null && description.Length > MaxDescription) throw new TfBotException($"description longer than {MaxDescription} characters");
            var modes = root.ContainsKey("modes") ? Modes(root) : TfBotModes.Versus;
            var files = Files(root, data);
            var rules = root.TryGetValue("rules", out var r) ? Rules(Obj(r, "rules")) : null;
            // A bot never goes past the memory it declares (user, 1/1): its brain's data (networks, weights), held while it plays, must fit in it.
            long brainBytes = files.Keys.Where(n => !n.EndsWith(".png", StringComparison.Ordinal)).Sum(n => (long)data[n].Length);
            if (brainBytes > (long)(rules?.MemoryMib ?? DefaultMemoryMib) << 20)
                throw new TfBotException($"rules.memory_mib: its data alone is {brainBytes >> 20} MiB, more than the {rules?.MemoryMib ?? DefaultMemoryMib} MiB it declares");
            var brain = Brain(Obj(Need(root, "brain"), "brain"), files, data);
            var learning = root.TryGetValue("learning", out var l) ? Learning(Obj(l, "learning")) : null;
            var lineage = root.TryGetValue("lineage", out var g) ? Lineage(Obj(g, "lineage")) : null;
            var fileBytes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (var f in files.Keys) fileBytes[f] = data[f];
            string? why = null;
            var character = root.TryGetValue("character", out var look) ? TfBotCharacter.Read(look, files, data, out why) : null;
            return new TfBotFile
            {
                Character = character, CharacterWhy = why,
                Id = id, Name = name, Version = version,
                Author = Str(root, "author", false), License = Str(root, "license", false), Description = description,
                UpdateCheckUrl = HttpsUrl(root, "updateCheckUrl"), DownloadUrl = HttpsUrl(root, "downloadUrl"),
                Modes = modes, ReactionMs = Int(root, "reaction_ms", false, 0, MaxReactionMs) ?? DefaultReactionMs, Brain = brain, Rules = rules, Learning = learning, Lineage = lineage,
                Files = files, FileBytes = fileBytes, Manifest = manifest, IdentityHash = Identity(manifest, fileBytes), Source = source,
            };
        }
    }

    /// <summary><c>author.name</c>: dot-separated parts of [a-z0-9-], at least two, at most <see cref="MaxId"/> characters.</summary>
    public static bool ValidId(string id) =>
        id.Length > 0 && id.Length <= MaxId && id.Contains('.')
        && id.Split('.').All(p => p.Length > 0 && p.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'));

    /// <summary>An entry name docs/tfbot.md allows: ASCII [a-z0-9._-], at most 64 characters (README.md and LICENSE too).</summary>
    public static bool ValidEntryName(string name) =>
        TextEntries.Contains(name)
        || (name.Length > 0 && name.Length <= MaxEntryName && name != "." && name != ".." && name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-'));

    /// <summary>SHA-256 of bot.json's bytes, then each listed file's bytes in ordinal name order (64 lower-case hex digits).</summary>
    public static string Identity(byte[] manifest, IReadOnlyDictionary<string, byte[]> files)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(manifest);
        foreach (var name in files.Keys.OrderBy(k => k, StringComparer.Ordinal)) sha.AppendData(files[name]);
        return Hex(sha.GetHashAndReset());
    }

    public static string Sha256(byte[] bytes) => "sha256:" + Hex(SHA256.HashData(bytes));
    static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    static string? HttpsUrl(Dictionary<string, JsonElement> root, string key)
    {
        string? text = Str(root, key, false);
        if (text == null) return null;
        if (text.Length > MaxUrl || text.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
            || !Uri.TryCreate(text, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
            || !url.IsWellFormedOriginalString() || url.Host.Length == 0
            || url.GetComponents(UriComponents.UserInfo | UriComponents.KeepDelimiter, UriFormat.UriEscaped).Length != 0)
            throw new TfBotException($"{key}: an absolute HTTPS URL without user info, at most {MaxUrl} characters expected");
        return text;
    }

    static TfBotModes Modes(Dictionary<string, JsonElement> root)
    {
        if (!root.TryGetValue("modes", out var m) || m.ValueKind != JsonValueKind.Array) throw new TfBotException("modes: required, an array");
        var modes = TfBotModes.None;
        foreach (var e in m.EnumerateArray())
        {
            var mode = e.ValueKind == JsonValueKind.String ? e.GetString() switch { "versus" => TfBotModes.Versus, "coop" => TfBotModes.Coop, _ => TfBotModes.None } : TfBotModes.None;
            if (mode == TfBotModes.None) throw new TfBotException($"modes: {e.GetRawText()} is not \"versus\" or \"coop\"");
            if ((modes & mode) != 0) throw new TfBotException($"modes: {e.GetRawText()} twice");
            modes |= mode;
        }
        if (modes == TfBotModes.None) throw new TfBotException("modes: empty");
        return modes;
    }

    static Dictionary<string, string> Files(Dictionary<string, JsonElement> root, Dictionary<string, byte[]> data)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        if (root.TryGetValue("files", out var f))
            foreach (var (name, v) in Members(Obj(f, "files")))
            {
                if (name == ManifestEntry || TextEntries.Contains(name) || !ValidEntryName(name)) throw new TfBotException($"files: \"{name}\" cannot be listed");
                string? hash = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (hash == null || !IsSha256(hash)) throw new TfBotException($"files: {name}: \"sha256:\" and 64 lower-case hex digits expected");
                if (!data.TryGetValue(name, out var bytes)) throw new TfBotException($"files: {name} is not in the zip");
                if (Sha256(bytes) != hash) throw new TfBotException($"files: {name}: sha256 differs");
                files[name] = hash;
            }
        foreach (var name in data.Keys)
            if (name != ManifestEntry && !files.ContainsKey(name)) throw new TfBotException($"entry {name}: not listed in files");
        return files;
    }

    public static bool IsSha256(string s) =>
        s.Length == 7 + 64 && s.StartsWith("sha256:", StringComparison.Ordinal) && s.Skip(7).All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    static TfBotBrain Brain(Dictionary<string, JsonElement> b, Dictionary<string, string> files, Dictionary<string, byte[]> data)
    {
        string kind = CurrentKind(Str(b, "kind", true)!);
        int version = Int(b, "version", true, 0, int.MaxValue)!.Value;
        bool search = kind == SearchKind, neural = kind == NeuralKind, nova = kind == NovaKind, echo = kind == EchoKind, jimmy = kind == JimmyKind, kepler = kind == KeplerKind;
        // Another kind: listed as "needs a newer TF.Bots", never seated; its fields mean nothing to this reader.
        if (!search && !neural && !nova && !echo && !jimmy && !kepler) return new TfBotBrain { Kind = kind, Version = version, Known = false };
        if (search && version != SearchVersion || neural && version != NeuralVersion || nova && version != NovaVersion || echo && version != EchoVersion || jimmy && version != JimmyVersion || kepler && version != KeplerVersion) throw new TfBotException($"brain: {kind} version {version} is not known");
        // ebe1kenobi's bots take no data: everything they need is in their code.
        if (nova || jimmy || kepler) return new TfBotBrain { Kind = kind, Version = version, Known = true };
        if (search)
        {
            var ps = Params(b, SearchParams);
            TfBotValueNet? valueNet = null;
            if (b.TryGetValue("value_net", out var vnEl))
            {
                var vn = Obj(vnEl, "brain.value_net");
                string file = NetFile(vn, "brain.value_net", files);
                float weight = Num(vn, "weight", 0f, 1f), scale = Num(vn, "scale", float.Epsilon, 1e6f);
                int topK = Int(vn, "top_k", true, 0, 48)!.Value;
                bool incremental = Bool(vn, "incremental", true)!.Value;
                valueNet = new TfBotValueNet { File = file, Weight = weight, Scale = scale, TopK = topK, Incremental = incremental };
            }
            TfBotModels? models = null;
            if (b.TryGetValue("models", out var mEl))
            {
                var m = Obj(mEl, "brain.models");
                var specials = new List<string>();
                if (m.TryGetValue("specials", out var s))
                {
                    if (s.ValueKind != JsonValueKind.Array) throw new TfBotException("brain.models.specials: an array");
                    foreach (var e in s.EnumerateArray())
                    {
                        string? k = e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                        if (k == null || !SpecialArrows.Contains(k)) throw new TfBotException($"brain.models.specials: {e.GetRawText()} is not one of {string.Join(", ", SpecialArrows)}");
                        if (specials.Contains(k)) throw new TfBotException($"brain.models.specials: \"{k}\" twice");
                        specials.Add(k);
                    }
                }
                models = new TfBotModels { Walls = Bool(m, "walls", false) ?? false, Blasts = Bool(m, "blasts", false) ?? false, Specials = specials };
            }
            if (valueNet != null) CheckNetHeader(data, valueNet.File, "brain.value_net", net => ValueNetInputs.Contains(net.Sizes[0]) && net.Activations == 3 && net.Sizes[^1] is 1 or 2,
                $"a value network in layout 1 or 2 ({string.Join(" or ", ValueNetInputs)} inputs), ReLU hidden layers, 1-2 sigmoid outputs");
            return new TfBotBrain { Kind = kind, Version = version, Known = true, Params = ps, ValueNet = valueNet, Models = models };
        }
        string policy = NetFile(Obj(Need(b, "policy_net"), "brain.policy_net"), "brain.policy_net", files);
        if (echo)
        {
            CheckNetHeader(data, policy, "brain.policy_net", net => net.Sizes[0] == 184 && net.Sizes[^1] == 21 && net.Activations == 0,
                "an Echo network (184 inputs, 21 outputs, tanh hidden layers, linear outputs)");
            return new TfBotBrain { Kind = kind, Version = version, Known = true, PolicyNet = policy, Params = Params(b, EchoParams) };
        }
        CheckNetHeader(data, policy, "brain.policy_net", net => PolicyNetOutputs.Contains(net.Sizes[^1]) && net.Activations == 0,
            $"a policy network with {string.Join(" or ", PolicyNetOutputs)} outputs (tanh hidden layers, linear outputs)");
        return new TfBotBrain { Kind = kind, Version = version, Known = true, PolicyNet = policy };
    }

    /// <summary><c>brain.params</c>: the weights given, each one of <paramref name="known"/> and within its range.</summary>
    static Dictionary<string, float> Params(Dictionary<string, JsonElement> b, IReadOnlyList<(string Name, float Min, float Max)> known)
    {
        var ps = new Dictionary<string, float>(StringComparer.Ordinal);
        if (b.TryGetValue("params", out var p))
            foreach (var (name, v) in Members(Obj(p, "brain.params")))
            {
                var range = known.FirstOrDefault(x => x.Name == name);
                if (range.Name == null) throw new TfBotException($"brain.params: unknown weight \"{name}\"");
                if (v.ValueKind != JsonValueKind.Number || !v.TryGetSingle(out float f) || !float.IsFinite(f)) throw new TfBotException($"brain.params: {name} is not a number");
                if (f < range.Min || f > range.Max) throw new TfBotException($"brain.params: {name} {f.ToString(CultureInfo.InvariantCulture)} outside [{range.Min.ToString(CultureInfo.InvariantCulture)}, {range.Max.ToString(CultureInfo.InvariantCulture)}]");
                ps[name] = f;
            }
        return ps;
    }

    /// <summary>The network entry named by <c>file</c>: listed in <c>files</c>, a <c>.hfnn</c>.</summary>
    static string NetFile(Dictionary<string, JsonElement> o, string what, Dictionary<string, string> files)
    {
        string file = Str(o, "file", true)!;
        if (!files.ContainsKey(file)) throw new TfBotException($"{what}: {file} is not listed in files");
        if (!file.EndsWith(".hfnn", StringComparison.Ordinal)) throw new TfBotException($"{what}: {file} is not a .hfnn entry");
        return file;
    }

    /// <summary>An HFNN header (TF.Bots' NeuralNet format 1 to 4): its layer sizes and activation byte, and its parameter count against its length.</summary>
    public sealed record NetHeader(int Format, int Activations, int[] Sizes);

    public static NetHeader ReadNetHeader(byte[] b)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(b, false));
            if (r.ReadByte() != 'H' || r.ReadByte() != 'F' || r.ReadByte() != 'N' || r.ReadByte() != 'N') throw new TfBotException("not an HFNN network");
            int format = r.ReadInt32();
            if (format is < 1 or > 4) throw new TfBotException($"HFNN format {format} is not 1 to 4");
            int activations = format == 2 ? r.ReadByte() : 0;
            r.ReadInt32(); // the action repeat
            if (format == 3) r.ReadInt32(); // flags
            int count = r.ReadInt32();
            if (count is < 2 or > 16) throw new TfBotException($"HFNN: {count} layer sizes");
            var sizes = new int[count];
            long n = 0;
            for (int i = 0; i < count; i++) { sizes[i] = r.ReadInt32(); if (sizes[i] is < 1 or > 65536) throw new TfBotException($"HFNN: layer size {sizes[i]}"); }
            if (format is 3 or 4) for (int l = 0; l + 1 < count; l++) r.ReadByte();
            for (int l = 0; l + 1 < count; l++) n += (long)sizes[l] * sizes[l + 1] + sizes[l + 1];
            if (b.Length - r.BaseStream.Position != n * 4) throw new TfBotException($"HFNN: {b.Length - r.BaseStream.Position} bytes of parameters for {n} floats");
            return new NetHeader(format, activations, sizes);
        }
        catch (EndOfStreamException) { throw new TfBotException("HFNN: truncated"); }
    }

    /// <summary>The network's header and length (its bytes already match the files' hash) and its shape.</summary>
    static void CheckNetHeader(Dictionary<string, byte[]> data, string file, string what, Func<NetHeader, bool> ok, string expected)
    {
        NetHeader h;
        try { h = ReadNetHeader(data[file]); }
        catch (TfBotException e) { throw new TfBotException($"{what}: {file}: {e.Message}"); }
        if (!ok(h)) throw new TfBotException($"{what}: {file} ({string.Join("-", h.Sizes)}) is not {expected}");
    }

    static TfBotLearning Learning(Dictionary<string, JsonElement> l)
    {
        string mode = Str(l, "mode", true)!;
        if (mode is not ("online" or "none")) throw new TfBotException($"learning.mode \"{mode}\" is not \"online\" or \"none\"");
        return new TfBotLearning
        {
            Mode = mode,
            SaveEveryGames = Int(l, "save_every_games", false, 1, int.MaxValue) ?? 1,
            KeepEvery = Int(l, "keep_every", false, 1, int.MaxValue) ?? 1,
            GamesPerSide = Int(l, "games_per_side", false, 1, 1000),
        };
    }

    static TfBotLineage Lineage(Dictionary<string, JsonElement> g)
    {
        string origin = Str(g, "origin", true)!;
        if (!IsSha256(origin)) throw new TfBotException("lineage.origin: \"sha256:\" and 64 lower-case hex digits expected");
        string? parent = Str(g, "parent", false);
        if (parent != null && !IsSha256(parent)) throw new TfBotException("lineage.parent: \"sha256:\" and 64 lower-case hex digits expected");
        long games = g.TryGetValue("games", out var ge) ? (ge.ValueKind == JsonValueKind.Number && ge.TryGetInt64(out long gv) && gv >= 0 ? gv : throw new TfBotException("lineage.games: a whole number, at least 0")) : 0;
        return new TfBotLineage { Origin = origin, Generation = Int(g, "generation", true, 0, int.MaxValue)!.Value, Parent = parent, Games = games, Updated = Str(g, "updated", false) };
    }

    static TfBotRules Rules(Dictionary<string, JsonElement> r) => new()
    {
        TickHz = Int(r, "tick_hz", false, 1, 10000), DecideHz = Int(r, "decide_hz", false, 1, 10000), TfEx = Bool(r, "tfex", false), NodesPerSecond = Int(r, "nodes_per_second", false, 1000, 100_000_000), MemoryMib = Int(r, "memory_mib", false, 1, 4096),
    };

    // ------------------------------------------------------------------ JSON helpers (duplicate keys refused)

    static IEnumerable<(string, JsonElement)> Members(Dictionary<string, JsonElement> o) => o.Select(kv => (kv.Key, kv.Value));

    internal static Dictionary<string, JsonElement> Obj(JsonElement e, string what)
    {
        if (e.ValueKind != JsonValueKind.Object) throw new TfBotException($"{what}: an object expected");
        var o = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject())
            if (!o.TryAdd(p.Name, p.Value)) throw new TfBotException($"{what}: \"{p.Name}\" twice");
        return o;
    }

    internal static JsonElement Need(Dictionary<string, JsonElement> o, string key) =>
        o.TryGetValue(key, out var v) ? v : throw new TfBotException($"{key}: required");

    static string? Str(Dictionary<string, JsonElement> o, string key, bool required)
    {
        if (!o.TryGetValue(key, out var v)) return required ? throw new TfBotException($"{key}: required") : null;
        if (v.ValueKind != JsonValueKind.String) throw new TfBotException($"{key}: a string expected");
        // JsonDocument defers decoding escaped surrogate pairs until GetString().
        try { return v.GetString(); }
        catch (InvalidOperationException) { throw new TfBotException($"{key}: invalid Unicode string"); }
    }

    static int? Int(Dictionary<string, JsonElement> o, string key, bool required, int min, int max)
    {
        if (!o.TryGetValue(key, out var v)) return required ? throw new TfBotException($"{key}: required") : null;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int i) || i < min || i > max) throw new TfBotException($"{key}: a whole number from {min} to {max} expected");
        return i;
    }

    static float Num(Dictionary<string, JsonElement> o, string key, float min, float max)
    {
        var v = Need(o, key);
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetSingle(out float f) || !float.IsFinite(f) || f < min || f > max)
            throw new TfBotException($"{key}: a number from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)} expected");
        return f;
    }

    static bool? Bool(Dictionary<string, JsonElement> o, string key, bool required)
    {
        if (!o.TryGetValue(key, out var v)) return required ? throw new TfBotException($"{key}: required") : null;
        return v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw new TfBotException($"{key}: true or false expected");
    }
}
