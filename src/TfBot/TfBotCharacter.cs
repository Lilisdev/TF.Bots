using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace TfBot;

/// <summary><c>character</c>: the look a bot brings with it, optional (docs/tfbot.md). It changes nothing in how the bot plays.</summary>
public sealed class TfBotCharacter
{
    public const int MaxPictureBytes = 1 << 20, MaxPictureSide = 1024, MaxPart = 32;

    /// <summary>One picture: its PNG entry in the file, and the size its header gives.</summary>
    public readonly record struct Picture(string File, int Width, int Height);

    /// <summary>What each picture shows ("body", "head"...) and the picture. Which parts are drawn is the game side's: one it does not know is ignored.</summary>
    public IReadOnlyDictionary<string, Picture> Pictures { get; init; } = new Dictionary<string, Picture>();

    /// <summary>Reads <c>character</c>. Whatever is wrong in it costs the bot its look, never its seat: null, and <paramref name="why"/>.</summary>
    internal static TfBotCharacter? Read(JsonElement e, IReadOnlyDictionary<string, string> files, IReadOnlyDictionary<string, byte[]> data, out string? why)
    {
        why = null;
        try
        {
            var pictures = new Dictionary<string, Picture>(StringComparer.Ordinal);
            foreach (var (part, v) in TfBotReader.Obj(TfBotReader.Need(TfBotReader.Obj(e, "character"), "pictures"), "character.pictures"))
            {
                if (part.Length is 0 or > MaxPart || !part.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-')) throw new TfBotException($"character.pictures: a part's name is [a-z0-9_-], 1 to {MaxPart} characters");
                string? file = v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (file == null || !file.EndsWith(".png", StringComparison.Ordinal)) throw new TfBotException($"character.pictures.{part}: the name of a .png entry expected");
                if (!files.ContainsKey(file)) throw new TfBotException($"character.pictures.{part}: {file} is not listed in files");
                var (width, height) = Size(data[file], file);
                pictures[part] = new Picture(file, width, height);
            }
            if (pictures.Count == 0) throw new TfBotException("character.pictures: empty");
            return new TfBotCharacter { Pictures = pictures };
        }
        // An escaped half of a surrogate pair fails only when the string is read.
        catch (Exception x) when (x is TfBotException or InvalidOperationException) { why = x.Message; return null; }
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
