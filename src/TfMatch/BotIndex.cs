using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace TfMatch;

/// <summary>One bot offered: <see cref="Release"/> only grows; <see cref="Sha256"/> is that of the whole file.</summary>
public sealed record BotOffer(string Id, int Release, string Name, string Version, long Size, string Sha256, string MinMod);

/// <summary>The list of published bots, signed (docs/adr/0011). The signature covers the exact bytes of the list.</summary>
public static class BotIndex
{
    public const string Format = "tfbots-index/1";
    public const int MaxBytes = 1 << 20, MaxBots = 500, MaxBotBytes = 16 << 20;
    sealed record Body(string Format, List<BotOffer> Bots);
    sealed record Envelope(byte[] Index, byte[] Signature);
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 8 };

    public static byte[] Sign(IEnumerable<BotOffer> bots, ECDsa key)
    {
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(new Body(Format, bots.OrderBy(b => b.Id, StringComparer.Ordinal).ToList()), Json);
        return JsonSerializer.SerializeToUtf8Bytes(new Envelope(body, key.SignData(body, HashAlgorithmName.SHA256)), Json);
    }

    /// <summary>The offers, or a <see cref="TfMatchException"/>: nothing is read from a list whose signature is not <paramref name="publicKey"/>'s
    /// (base64, SubjectPublicKeyInfo).</summary>
    public static IReadOnlyList<BotOffer> Read(byte[] bytes, string publicKey)
    {
        if (bytes.Length > MaxBytes) throw new TfMatchException("index too large");
        try
        {
            var e = JsonSerializer.Deserialize<Envelope>(bytes, Json);
            if (e?.Index == null || e.Signature == null) throw new TfMatchException("not an index");
            using var key = ECDsa.Create(); key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
            if (!key.VerifyData(e.Index, e.Signature, HashAlgorithmName.SHA256)) throw new TfMatchException("the index is not signed by the TF.Bots server");
            var body = JsonSerializer.Deserialize<Body>(e.Index, Json);
            if (body?.Format != Format) throw new TfMatchException("an index of another format");
            var bots = body.Bots ?? [];
            if (bots.Count > MaxBots || bots.Select(b => b.Id).Distinct().Count() != bots.Count || !bots.All(Valid)) throw new TfMatchException("an index entry is not valid");
            return bots;
        }
        catch (Exception e) when (e is JsonException or FormatException or CryptographicException) { throw new TfMatchException("not an index"); }
    }

    internal static bool Valid(BotOffer b) => b != null && b.Id != null && TfBot.TfBotReader.ValidId(b.Id) && b.Release > 0 && b.Name is { Length: > 0 and <= 12 } && b.Version is { Length: <= 6 }
        && b.Size is > 0 and <= MaxBotBytes && b.Sha256 is { Length: 64 } && b.Sha256.All(char.IsAsciiHexDigitLower) && System.Version.TryParse(b.MinMod, out _);
}
