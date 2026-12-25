using System.Globalization;
using System.Net;
using TfMatch;

namespace TfBots.Server;

public enum Received { Kept, Duplicate, Refused, UnknownFormat, TooMany, Full }

/// <summary>The matches kept on the disk: <c>matches/DAY/HASH_ID.tfmatch</c>, DAY being the day of reception. Written whole or not at all.</summary>
public sealed class Matches
{
    public const int KeepDays = 180;
    readonly string root; readonly long quota; readonly Func<DateTimeOffset> now; readonly object gate = new();
    readonly HashSet<string> hashes = new(), ids = new(); long used;

    public Matches(string data, long quotaBytes, Func<DateTimeOffset>? clock = null)
    {
        root = Path.Combine(data, "matches"); quota = quotaBytes; now = clock ?? (() => DateTimeOffset.UtcNow);
        Directory.CreateDirectory(root);
        // What a crash left half written was never announced as kept.
        foreach (var f in Directory.EnumerateFiles(root, "*.tmp", SearchOption.AllDirectories)) File.Delete(f);
        foreach (var f in Files()) { var n = Path.GetFileNameWithoutExtension(f).Split('_'); if (n.Length == 2) { hashes.Add(n[0]); ids.Add(n[1]); used += new FileInfo(f).Length; } }
        Expire();
    }

    public IEnumerable<string> Files() => Directory.EnumerateFiles(root, "*.tfmatch", SearchOption.AllDirectories).Order(StringComparer.Ordinal);
    public int Count { get { lock (gate) return hashes.Count; } }

    public (Received, string) Add(byte[] sent)
    {
        byte[] opened; TfMatchFile m;
        try
        {
            opened = TfMatchFile.Open(sent);
            // A later format is not a broken file: the client is told, and stops sending.
            if (opened.Length >= 8 && opened.AsSpan(0, 7).SequenceEqual("TFMATCH"u8) && opened[7] != (byte)'1') return (Received.UnknownFormat, "this server reads " + TfMatchFile.Format);
            m = TfMatchFile.Read(opened);
        }
        catch (TfMatchException e) { return (Received.Refused, e.Message); }
        var today = DateOnly.FromDateTime(now().UtcDateTime);
        // Kept offline for a while at most, and never from the future (a day ahead: time zones).
        if (m.Day > today.AddDays(1) || m.Day < today.AddDays(-60)) return (Received.Refused, "day");
        string hash = TfMatchFile.Hash(opened), id = m.Id.ToString("N");
        var bytes = TfMatchFile.Close(opened);
        lock (gate)
        {
            if (hashes.Contains(hash) || ids.Contains(id)) return (Received.Duplicate, "already here");
            if (used + bytes.Length > quota) return (Received.Full, "no room");
            string dir = Path.Combine(root, today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)), path = Path.Combine(dir, hash + "_" + id + ".tfmatch");
            Directory.CreateDirectory(dir);
            try { TfBot.TfBotWriter.WriteAtomic(path, bytes); }
            catch (IOException) { try { File.Delete(path + ".tmp"); } catch (IOException) { } return (Received.Full, "not written"); }
            hashes.Add(hash); ids.Add(id); used += bytes.Length;
        }
        return (Received.Kept, "kept");
    }

    /// <summary>Deletes what was received more than <see cref="KeepDays"/> days ago.</summary>
    public int Expire()
    {
        var oldest = DateOnly.FromDateTime(now().UtcDateTime).AddDays(-KeepDays); int gone = 0;
        lock (gate)
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (!DateOnly.TryParseExact(Path.GetFileName(dir), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day >= oldest) continue;
                foreach (var f in Directory.GetFiles(dir, "*.tfmatch"))
                {
                    var n = Path.GetFileNameWithoutExtension(f).Split('_'); used -= new FileInfo(f).Length; File.Delete(f); gone++;
                    if (n.Length == 2) { hashes.Remove(n[0]); ids.Remove(n[1]); }
                }
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        return gone;
    }
}

/// <summary>How many matches an address, and everyone together, may send an hour. In memory only: no address is written down.</summary>
public sealed class Limits(int each, int all, Func<DateTimeOffset>? clock = null)
{
    readonly Dictionary<string, int> count = new(); readonly object gate = new(); long hour = -1; int total;
    public bool Allow(IPAddress? from)
    {
        lock (gate)
        {
            long h = (clock?.Invoke() ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds() / 3600;
            if (h != hour) { hour = h; total = 0; count.Clear(); }
            string key = Key(from);
            // Everyone's total also bounds how many addresses are held.
            if (total >= all || count.GetValueOrDefault(key) >= each) return false;
            total++; count[key] = count.GetValueOrDefault(key) + 1; return true;
        }
    }
    /// <summary>An IPv6 home has a whole /64: it counts as one.</summary>
    static string Key(IPAddress? a)
    {
        if (a == null) return "?";
        if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
        var b = a.GetAddressBytes(); return Convert.ToHexString(b.Length == 16 ? b[..8] : b);
    }
}
