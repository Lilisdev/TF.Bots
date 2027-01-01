using System;
using System.Text.Json;
using TfBot;

namespace TfMatch;

/// <summary>What a bot's <c>updateCheckUrl</c> answers (docs/tfbot.md, "Updates"): the newest release of that one bot, and where its file is.</summary>
public sealed record BotNotice(BotOffer Offer, string Url)
{
    public const string Format = "tfbot-update/1";
    public const int MaxBytes = 16 << 10;
    sealed record Body(string? Format, string? Id, int Release, string? Version, long Size, string? Sha256, string? Url, string? MinMod);
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, MaxDepth = 4 };

    /// <summary>The notice for <paramref name="bot"/>, or a <see cref="TfMatchException"/>. Without its own <c>url</c>, the file is at the bot's <c>downloadUrl</c>.</summary>
    public static BotNotice Read(byte[] bytes, TfBotFile bot)
    {
        if (bytes.Length > MaxBytes) throw new TfMatchException("the notice is too large");
        Body? b; try { b = JsonSerializer.Deserialize<Body>(bytes, Json); } catch (JsonException) { throw new TfMatchException("not a notice"); }
        if (b?.Format != Format) throw new TfMatchException("a notice of another format");
        if (b.Id != bot.Id) throw new TfMatchException("the notice is another bot's");
        var offer = new BotOffer(bot.Id, b.Release, bot.Name, b.Version ?? "", b.Size, b.Sha256 ?? "", b.MinMod ?? "0.0.0");
        if (!BotIndex.Valid(offer)) throw new TfMatchException("the notice is not valid");
        string? url = b.Url ?? bot.DownloadUrl;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var at) || at.Scheme != Uri.UriSchemeHttps || at.Host == "" || at.UserInfo != "") throw new TfMatchException("the notice gives no HTTPS address for the file");
        return new(offer, url!);
    }
}
