using System;
using System.Collections.Generic;
using System.Text;

namespace TfBot;

/// <summary>The zip's central directory read by hand, before System.IO.Compression opens it, for
/// what docs/tfbot.md forbids and ZipArchive does not report: ZIP64, encryption, a compression other
/// than stored (0) or deflated (8), directories, more than <see cref="TfBotReader.MaxEntries"/>
/// entries, names outside [a-z0-9._-], twice the same name, sizes over the limit.</summary>
internal static class ZipDirectory
{
    internal sealed record Entry(string Name, long Size);

    const uint EndSig = 0x06054b50, CentralSig = 0x02014b50, Zip64EndLocatorSig = 0x07064b50;

    public static List<Entry> Read(byte[] b)
    {
        int end = -1;
        // The end record: 22 bytes plus a comment of at most 65535.
        for (int i = b.Length - 22; i >= 0 && i >= b.Length - 22 - 65535; i--)
            if (U32(b, i) == EndSig) { end = i; break; }
        if (end < 0) throw new TfBotException("not a zip (no end of central directory)");
        if (end >= 20 && U32(b, end - 20) == Zip64EndLocatorSig) throw new TfBotException("ZIP64 is not allowed");
        int disk = U16(b, end + 4), cdDisk = U16(b, end + 6), onDisk = U16(b, end + 8), count = U16(b, end + 10);
        uint cdSize = U32(b, end + 12), cdAt = U32(b, end + 16);
        if (count == 0xffff || cdSize == 0xffffffff || cdAt == 0xffffffff) throw new TfBotException("ZIP64 is not allowed");
        if (disk != 0 || cdDisk != 0 || onDisk != count) throw new TfBotException("a split zip is not allowed");
        if (count > TfBotReader.MaxEntries) throw new TfBotException($"{count} entries, at most {TfBotReader.MaxEntries}");
        if (cdAt + (long)cdSize > end) throw new TfBotException("the central directory lies outside the zip");
        var entries = new List<Entry>(count);
        var names = new HashSet<string>(StringComparer.Ordinal);
        long at = cdAt;
        for (int k = 0; k < count; k++)
        {
            if (at + 46 > end || U32(b, (int)at) != CentralSig) throw new TfBotException("the central directory is damaged");
            int p = (int)at;
            int flags = U16(b, p + 8), method = U16(b, p + 10);
            uint compressed = U32(b, p + 20), size = U32(b, p + 24);
            int nameLen = U16(b, p + 28), extraLen = U16(b, p + 30), commentLen = U16(b, p + 32);
            if (p + 46 + nameLen + extraLen + commentLen > end) throw new TfBotException("the central directory is damaged");
            string name;
            try { name = new ASCIIEncoding().GetString(b, p + 46, nameLen); }
            catch { throw new TfBotException("an entry name is not ASCII"); }
            for (int i = 0; i < nameLen; i++) if (b[p + 46 + i] > 0x7e) throw new TfBotException("an entry name is not ASCII");
            if ((flags & 0x41) != 0) throw new TfBotException($"entry {name}: encrypted");
            if (method != 0 && method != 8) throw new TfBotException($"entry {name}: compression {method}, only stored (0) or deflated (8)");
            if (compressed == 0xffffffff || size == 0xffffffff) throw new TfBotException($"entry {name}: ZIP64 is not allowed");
            if (name.EndsWith('/')) throw new TfBotException($"entry {name}: directories are not allowed");
            if (name != TfBotReader.ManifestEntry && !TfBotReader.ValidEntryName(name)) throw new TfBotException($"entry name \"{name}\": [a-z0-9._-], at most {TfBotReader.MaxEntryName} characters");
            if (!names.Add(name)) throw new TfBotException($"entry {name} twice");
            if (size > TfBotReader.MaxBytes) throw new TfBotException($"entry {name} larger than {TfBotReader.MaxBytes} bytes");
            entries.Add(new Entry(name, size));
            at += 46 + nameLen + extraLen + commentLen;
        }
        return entries;
    }

    static int U16(byte[] b, int i) => b[i] | b[i + 1] << 8;
    static uint U32(byte[] b, int i) => (uint)(b[i] | b[i + 1] << 8 | b[i + 2] << 16 | b[i + 3] << 24);
}
