using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;

namespace TfBot;

/// <summary><c>character</c>: the look a bot brings with it, optional (docs/tfbot.md). It changes nothing in how the bot plays.</summary>
public sealed class TfBotCharacter
{
    public const int MaxPictureBytes = 1 << 20, MaxPictureSide = 1024, MaxPart = 32, MaxHatSide = 20;

    /// <summary>The parts of a character and the size of each whole picture, all needed (docs/tfbot.md gives their frames). A hat's size is free,
    /// up to <see cref="MaxHatSide"/>.</summary>
    public static readonly IReadOnlyDictionary<string, (int Width, int Height)> Parts = new Dictionary<string, (int, int)>(StringComparer.Ordinal)
    {
        ["body"] = (80, 60), ["head"] = (50, 10), ["head_nohat"] = (50, 10), ["head_crown"] = (50, 10), ["bow"] = (48, 10), ["hat"] = (0, 0),
        ["card"] = (60, 120), ["card_free"] = (60, 120), ["win"] = (50, 50), ["lose"] = (50, 50), ["gem_menu"] = (180, 20), ["gem"] = (70, 10),
    };

    /// <summary>The parts a look may do without: the game's own then, or for the corpse the green archer's.</summary>
    public static readonly IReadOnlyDictionary<string, (int Width, int Height)> Optional = new Dictionary<string, (int, int)>(StringComparer.Ordinal) { ["corpse"] = (72, 20) };

    static bool Of(string part, out (int Width, int Height) size) => Parts.TryGetValue(part, out size) || Optional.TryGetValue(part, out size);

    /// <summary>The other shades a look may bring, for the same bot seated twice (the first of these) or three times (the second): a part's name and one of these (<c>body_dark</c>),
    /// of the part's own size. All optional: a part without its shade is the plain one.</summary>
    public static readonly IReadOnlyList<string> Shades = new[] { "_dark", "_light" };

    /// <summary>The part of <see cref="Parts"/> or <see cref="Optional"/> a picture is drawn for, whatever its shade, or null.</summary>
    static string? PartOf(string name) => Of(name, out _) ? name : Shades.Where(s => name.EndsWith(s, StringComparison.Ordinal)).Select(s => name[..^s.Length]).FirstOrDefault(p => Of(p, out _));

    /// <summary>The other way to bring a look: whole sheets laid out as an ArcherLoader archer's atlas.png and menuAtlas.png, a pair for the plain look,
    /// then one for each of <see cref="Shades"/>. Their pictures are always at the same places, <see cref="SheetParts"/>.</summary>
    public const int SheetWidth = 320, SheetHeight = 248, MenuWidth = 256, MenuHeight = 162;

    /// <summary>One shade's two sheets: their PNG entries in the file.</summary>
    public readonly record struct Sheet(string Atlas, string Menu);

    /// <summary>Where each picture is in its sheet; the ones of the menu's sheet have Menu.</summary>
    public static readonly IReadOnlyDictionary<string, (bool Menu, int X, int Y, int Width, int Height)> SheetParts = new Dictionary<string, (bool, int, int, int, int)>(StringComparer.Ordinal)
    {
        ["body"] = (false, 0, 0, 144, 80), ["body_red"] = (false, 146, 0, 144, 80), ["body_blue"] = (false, 0, 82, 144, 80),
        ["head"] = (false, 146, 82, 60, 40), ["head_red"] = (false, 208, 82, 60, 40), ["head_blue"] = (false, 0, 164, 60, 40),
        ["head_nohat"] = (false, 62, 164, 60, 40), ["head_crown"] = (false, 124, 164, 60, 40),
        ["bow"] = (false, 186, 164, 24, 30), ["bow_red"] = (false, 212, 164, 24, 30), ["bow_blue"] = (false, 238, 164, 24, 30),
        ["corpse"] = (false, 0, 206, 72, 20), ["corpse_red"] = (false, 74, 206, 72, 20), ["corpse_blue"] = (false, 148, 206, 72, 20), ["corpse_flash"] = (false, 222, 206, 72, 20),
        ["statue"] = (false, 296, 206, 20, 20), ["statue_glow"] = (false, 0, 228, 20, 20), ["gem"] = (false, 22, 228, 40, 20), ["aimer"] = (false, 64, 228, 30, 10),
        ["hat"] = (false, 96, 228, 8, 4), ["hat_red"] = (false, 106, 228, 8, 4), ["hat_blue"] = (false, 116, 228, 8, 4),
        ["card_free"] = (true, 0, 0, 60, 120), ["card"] = (true, 62, 0, 60, 120), ["win"] = (true, 124, 0, 50, 50), ["lose"] = (true, 176, 0, 50, 50), ["gem_menu"] = (true, 0, 122, 160, 40),
    };

    /// <summary>The sheets, or empty when the look is made of <see cref="Pictures"/>.</summary>
    public IReadOnlyList<Sheet> Sheets { get; init; } = Array.Empty<Sheet>();

    /// <summary>The size of <see cref="Large"/>.</summary>
    public const int LargeWidth = 100, LargeHeight = 200;

    /// <summary>The bot drawn large, as BOT LEAGUE's page of a bot shows it: the PNG entry of the bot chosen (its weapon ready) and of the bot not chosen yet. Null: none, the cards are enlarged.</summary>
    public (string Card, string? Free)? Large { get; init; }

    /// <summary>The lighter colour that goes with <see cref="Color"/>, 0xRRGGBB, or null: made from it.</summary>
    public int? LightColor { get; init; }

    /// <summary>male, female or other: how the game's awards speak of the bot.</summary>
    public string Gender { get; init; } = "female";

    /// <summary>The middle of the head on <c>card_free</c> (60 x 120): small pictures of the bot are centred on it.</summary>
    public (int X, int Y) Head { get; init; } = (30, 27);

    /// <summary>Where the bow is held, from the left of its 12 x 10 frame, with <see cref="Sheets"/>: 2 for a bow, more for what is held by its middle.</summary>
    public int BowOrigin { get; init; } = 2;

    /// <summary>The bot's colour, 0xRRGGBB: its texts and its light.</summary>
    public int Color { get; init; }

    /// <summary>The colours of the bot's name, 0xRRGGBB: with the plain look, then with each of <see cref="Shades"/>. Empty, or cut short: <see cref="Color"/>.</summary>
    public IReadOnlyList<int> NameColors { get; init; } = Array.Empty<int>();

    /// <summary>One picture: its PNG entry in the file, and the size its header gives.</summary>
    public readonly record struct Picture(string File, int Width, int Height);

    /// <summary>The picture of each of <see cref="Parts"/>, and of any part not known here (ignored by the game side).</summary>
    public IReadOnlyDictionary<string, Picture> Pictures { get; init; } = new Dictionary<string, Picture>();

    /// <summary>Reads <c>character</c>. Whatever is wrong in it costs the bot its look, never its seat: null, and <paramref name="why"/>.</summary>
    internal static TfBotCharacter? Read(JsonElement e, IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, byte[]> data, out string? why)
    {
        why = null;
        try
        {
            var all = TfBotReader.Obj(e, "character");
            int color = Rgb(TfBotReader.Need(all, "color"), "color");
            int[] names = [];
            if (all.TryGetValue("name_colors", out var given))
            {
                if (given.ValueKind != JsonValueKind.Array || given.GetArrayLength() > 1 + Shades.Count) throw new TfBotException($"character.name_colors: a list of {1 + Shades.Count} colours at most expected");
                names = given.EnumerateArray().Select(v => Rgb(v, "name_colors")).ToArray();
            }
            int? light = all.TryGetValue("light_color", out var lighter) ? Rgb(lighter, "light_color") : null;
            int bow = 2;
            if (all.TryGetValue("bow_origin", out var held) && (held.ValueKind != JsonValueKind.Number || !held.TryGetInt32(out bow) || bow is < 0 or > 12)) throw new TfBotException("character.bow_origin: 0 to 12 expected");
            (int X, int Y) head = (30, 27);
            if (all.TryGetValue("head", out var middle))
            {
                if (middle.ValueKind != JsonValueKind.Array || middle.GetArrayLength() != 2 || middle[0].ValueKind != JsonValueKind.Number || middle[1].ValueKind != JsonValueKind.Number
                    || !middle[0].TryGetInt32(out head.X) || !middle[1].TryGetInt32(out head.Y) || head.X is < 0 or >= 60 || head.Y is < 0 or >= 120) throw new TfBotException("character.head: [x, y] on the 60 x 120 card expected");
            }
            string gender = "female";
            if (all.TryGetValue("gender", out var g)) gender = g.ValueKind == JsonValueKind.String && g.GetString() is "male" or "female" or "other" ? g.GetString()! : throw new TfBotException("character.gender: male, female or other expected");
            (string, string?)? large = null;
            if (all.TryGetValue("large", out var drawn))
            {
                var two = TfBotReader.Obj(drawn, "character.large");
                string One(JsonElement v, string which)
                {
                    string? file = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    if (file == null || !file.EndsWith(".png", StringComparison.Ordinal)) throw new TfBotException($"character.large.{which}: the name of a .png entry expected");
                    if (!files.ContainsKey(file)) throw new TfBotException($"character.large.{which}: {file} is not listed in files");
                    if (Size(data[file], file) is var size && size != (LargeWidth, LargeHeight)) throw new TfBotException($"character.large.{which}: {size.Width} x {size.Height}, {LargeWidth} x {LargeHeight} expected");
                    Pixels(data[file], file);
                    return file;
                }
                large = (One(TfBotReader.Need(two, "card"), "card"), two.TryGetValue("card_free", out var free) ? One(free, "card_free") : null);
            }
            if (all.TryGetValue("sheets", out var sheets))
            {
                if (sheets.ValueKind != JsonValueKind.Array || sheets.GetArrayLength() is 0 or > 3) throw new TfBotException("character.sheets: a list of 1 to 3 pairs of sheets expected");
                string One(Dictionary<string, JsonElement> pair, string which, int width, int height)
                {
                    var v = TfBotReader.Need(pair, which); string? file = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    if (file == null || !file.EndsWith(".png", StringComparison.Ordinal)) throw new TfBotException($"character.sheets.{which}: the name of a .png entry expected");
                    if (!files.ContainsKey(file)) throw new TfBotException($"character.sheets.{which}: {file} is not listed in files");
                    if (Size(data[file], file) is var size && size != (width, height)) throw new TfBotException($"character.sheets.{which}: {size.Width} x {size.Height}, {width} x {height} expected");
                    Pixels(data[file], file);
                    return file;
                }
                var read = new List<Sheet>();
                foreach (var one in sheets.EnumerateArray()) { var pair = TfBotReader.Obj(one, "character.sheets"); read.Add(new Sheet(One(pair, "atlas", SheetWidth, SheetHeight), One(pair, "menu", MenuWidth, MenuHeight))); }
                return new TfBotCharacter { Head = head, Large = large, Sheets = read, BowOrigin = bow, Color = color, LightColor = light, Gender = gender, NameColors = names };
            }
            var pictures = new Dictionary<string, Picture>(StringComparer.Ordinal);
            foreach (var (part, v) in TfBotReader.Obj(TfBotReader.Need(all, "pictures"), "character.pictures"))
            {
                if (part.Length is 0 or > MaxPart || !part.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')) throw new TfBotException($"character.pictures: a part's name is [a-z0-9_-], 1 to {MaxPart} characters");
                string? file = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (file == null || !file.EndsWith(".png", StringComparison.Ordinal)) throw new TfBotException($"character.pictures.{part}: the name of a .png entry expected");
                if (!files.ContainsKey(file)) throw new TfBotException($"character.pictures.{part}: {file} is not listed in files");
                var (width, height) = Size(data[file], file);
                string? of = PartOf(part); (int Width, int Height) want = default;
                if (of != null) Of(of, out want);
                if (of == "hat" ? width > MaxHatSide || height > MaxHatSide : of != null && want != (width, height))
                    throw new TfBotException($"character.pictures.{part}: {width} x {height}, " + (of == "hat" ? $"at most {MaxHatSide} x {MaxHatSide}" : $"{want.Width} x {want.Height}") + " expected");
                if (of != null) Pixels(data[file], file);   // a picture that cannot be opened is found here, not in the game
                pictures[part] = new Picture(file, width, height);
            }
            if (Parts.Keys.FirstOrDefault(p => !pictures.ContainsKey(p)) is { } missing) throw new TfBotException($"character.pictures.{missing}: missing");
            return new TfBotCharacter { Head = head, Large = large, Pictures = pictures, Color = color, LightColor = light, Gender = gender, NameColors = names };
        }
        // An escaped half of a surrogate pair fails only when the string is read.
        catch (Exception x) when (x is TfBotException or InvalidOperationException) { why = x.Message; return null; }
    }

    static int Rgb(JsonElement v, string field) =>
        v.ValueKind == JsonValueKind.String && v.GetString() is { Length: 6 } s && s.All(char.IsAsciiHexDigit) ? Convert.ToInt32(s, 16) : throw new TfBotException($"character.{field}: RRGGBB expected");

    /// <summary>A picture's pixels, 4 bytes each (red, green, blue, opacity), row by row. PNG of 8 bits a channel with opacity, not interlaced:
    /// anything else is refused, and so is what does not hold exactly the size its header gives.</summary>
    public static byte[] Pixels(byte[] b, string file)
    {
        var (width, height) = Size(b, file);
        if (b[24] != 8 || b[25] != 6 || b[26] != 0 || b[27] != 0 || b[28] != 0) throw new TfBotException($"character: {file}: 8 bits a channel, with opacity, not interlaced, expected");
        using var packed = new MemoryStream();
        for (int at = 33; at + 12 <= b.Length;)
        {
            uint n = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
            if (n > b.Length - at - 12) throw new TfBotException($"character: {file} is cut");
            if (b.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8)) packed.Write(b, at + 8, (int)n);
            at += 12 + (int)n;
        }
        int row = 4 * width; var raw = new byte[(row + 1) * height]; packed.Position = 0;
        try
        {
            using var z = new ZLibStream(packed, CompressionMode.Decompress);
            z.ReadExactly(raw);
            if (z.ReadByte() >= 0) throw new TfBotException($"character: {file} holds more than its size");
        }
        catch (Exception x) when (x is InvalidDataException or EndOfStreamException) { throw new TfBotException($"character: {file} cannot be opened"); }
        // Each row says what was taken off its bytes: the pixel before, the one above, their mean, or the nearest of three (Paeth).
        var o = new byte[row * height];
        for (int y = 0; y < height; y++)
        {
            int how = raw[y * (row + 1)];
            if (how > 4) throw new TfBotException($"character: {file} cannot be opened");
            for (int x = 0; x < row; x++)
            {
                int at = y * row + x, left = x >= 4 ? o[at - 4] : 0, up = y > 0 ? o[at - row] : 0, corner = x >= 4 && y > 0 ? o[at - row - 4] : 0;
                int p = left + up - corner, pl = Math.Abs(p - left), pu = Math.Abs(p - up), pc = Math.Abs(p - corner);
                o[at] = (byte)(raw[y * (row + 1) + 1 + x] + how switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2, _ => pl <= pu && pl <= pc ? left : pu <= pc ? up : corner });
            }
        }
        return o;
    }

    /// <summary>A PNG's size from its header alone: a picture is never opened before its size is known.</summary>
    static (int Width, int Height) Size(byte[] b, string file)
    {
        if (b.Length > MaxPictureBytes) throw new TfBotException($"character: {file} is larger than {MaxPictureBytes} bytes");
        // The signature, then the first chunk: 13 bytes of IHDR, its width and height first.
        ReadOnlySpan<byte> start = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' };
        if (b.Length < 33 || !b.AsSpan(0, 16).SequenceEqual(start)) throw new TfBotException($"character: {file} is not a PNG");
        uint width = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(16)), height = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(20));
        if (width is 0 or > MaxPictureSide || height is 0 or > MaxPictureSide) throw new TfBotException($"character: {file} is {width} x {height}, at most {MaxPictureSide} x {MaxPictureSide} pixels");
        return ((int)width, (int)height);
    }
}
