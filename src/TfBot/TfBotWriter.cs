using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TfBot;

/// <summary>Writes a <c>.tfbot</c>: the manifest with its <c>files</c> hashes filled in from the
/// given entries, then a zip of bot.json and the entries in ordinal name order, deflated, every
/// entry dated 1980-01-01 so the same bot gives the same bytes. The result is read back by
/// <see cref="TfBotReader"/> before it is returned: an invalid file is never written.</summary>
public static class TfBotWriter
{
    static readonly DateTimeOffset Epoch = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The <c>.tfbot</c> bytes of <paramref name="manifest"/> (its <c>files</c> replaced) and <paramref name="files"/>.</summary>
    public static byte[] Pack(JsonObject manifest, IReadOnlyDictionary<string, byte[]> files)
    {
        var m = (JsonObject)manifest.DeepClone();
        var hashes = new JsonObject();
        foreach (var name in files.Keys.OrderBy(k => k, StringComparer.Ordinal)) hashes[name] = TfBotReader.Sha256(files[name]);
        m.Remove("files");
        if (files.Count > 0) m["files"] = hashes;
        byte[] json = Encoding.UTF8.GetBytes(m.ToJsonString(Json) + "\n");
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            Add(zip, TfBotReader.ManifestEntry, json);
            foreach (var name in files.Keys.OrderBy(k => k, StringComparer.Ordinal)) Add(zip, name, files[name]);
        }
        var bytes = ms.ToArray();
        TfBotReader.Read(bytes);
        return bytes;
    }

    static void Add(ZipArchive zip, string name, byte[] data)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        e.LastWriteTime = Epoch;
        using var s = e.Open();
        s.Write(data, 0, data.Length);
    }

    /// <summary>The manifest of <paramref name="file"/> as a JSON object to edit (a live copy's next generation).</summary>
    public static JsonObject ManifestOf(TfBotFile file) =>
        JsonNode.Parse(file.Manifest) as JsonObject ?? throw new TfBotException("bot.json is not an object");

    /// <summary>Writes <paramref name="bytes"/> to <paramref name="path"/> atomically: <c>PATH.tmp</c>,
    /// flushed to the disk (fsync), then renamed over PATH. A crash leaves the old file or the new one.</summary>
    public static void WriteAtomic(string path, byte[] bytes)
    {
        string tmp = path + ".tmp";
        using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            f.Write(bytes, 0, bytes.Length);
            f.Flush(true);
        }
        File.Move(tmp, path, true);
    }
}
