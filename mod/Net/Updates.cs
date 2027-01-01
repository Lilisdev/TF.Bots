using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TfBot;
using TfMatch;

namespace TF.Bots;

/// <summary>The updates of the shipped bots, and of the files that say where theirs are: <c>Bots/.updates/ID/current.tfbot</c>, the one before it in <c>previous.tfbot</c>, and
/// <c>state.json</c>. The player's own files and the shipped ones are never written.</summary>
internal sealed class Updates(string root, Version mod)
{
    /// <summary><see cref="Release"/>: the one installed (0: none, the shipped bot plays). <see cref="Refused"/>: the last one the player went back from.
    /// <see cref="Seen"/>: the highest ever installed. <see cref="Over"/>: the identity of the shipped bot it replaces.</summary>
    internal sealed record State(int Release = 0, int Previous = 0, int Seen = 0, int Refused = 0, string Over = "");

    string Dir(string id) => TfBotReader.ValidId(id) ? Path.Combine(root, id) : throw new TfMatchException("bot id");
    internal string Current(string id) => Path.Combine(Dir(id), "current.tfbot");
    string Previous(string id) => Path.Combine(Dir(id), "previous.tfbot");

    internal State Of(string id)
    {
        try { return JsonSerializer.Deserialize<State>(File.ReadAllBytes(Path.Combine(Dir(id), "state.json"))) ?? new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    void Save(string id, State s) => TfBotWriter.WriteAtomic(Path.Combine(Dir(id), "state.json"), JsonSerializer.SerializeToUtf8Bytes(s));

    /// <summary>The update to play instead of <paramref name="shipped"/>, or null. A TF.Bots that ships another file than the one the update
    /// replaced is newer than the update.</summary>
    internal string? For(TfBotFile shipped)
    {
        var s = Of(shipped.Id);
        return s.Release > 0 && s.Over == shipped.IdentityHash && File.Exists(Current(shipped.Id)) ? Current(shipped.Id) : null;
    }

    /// <summary>What the server offers for the shipped bots and is not installed. A release the player went back from is not offered again,
    /// nor one older than any installed before (an old list sent again).</summary>
    internal IReadOnlyList<BotOffer> Offers(IReadOnlyList<BotOffer> index, IReadOnlyDictionary<string, TfBotFile> shipped) => index.Where(o =>
    {
        if (!shipped.TryGetValue(o.Id, out var bot) || Version.Parse(o.MinMod) > mod) return false;
        var s = Of(o.Id);
        if (o.Release <= Math.Max(s.Seen, s.Refused) || bot.Source == null) return false;
        return Hash(File.ReadAllBytes(For(bot) ?? bot.Source)) != o.Sha256;
    }).ToList();

    static string Hash(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

    /// <summary>Checks the bytes received against the signed offer, then the file itself, then puts it in place.</summary>
    internal TfBotFile Install(BotOffer offer, byte[] bytes, TfBotFile shipped)
    {
        if (bytes.Length != offer.Size || Hash(bytes) != offer.Sha256) throw new TfMatchException("the file is not the one announced");
        TfBotFile bot; try { bot = TfBotReader.Read(bytes); } catch (TfBotException e) { throw new TfMatchException("the file is refused: " + e.Message); }
        if (bot.Id != offer.Id || shipped.Id != offer.Id) throw new TfMatchException("the file is another bot's");
        if (!bot.Brain.Known) throw new TfMatchException("the file cannot play here: " + bot.Brain.WhyUnknown);
        if (bot.Learns) throw new TfMatchException("a bot that learns is not updated");
        var s = Of(offer.Id);
        if (offer.Release <= s.Seen) throw new TfMatchException("an older release");
        Directory.CreateDirectory(Dir(offer.Id));
        int before = 0;
        if (For(shipped) is { } now) { TfBotWriter.WriteAtomic(Previous(offer.Id), File.ReadAllBytes(now)); before = s.Release; }
        else if (File.Exists(Previous(offer.Id))) File.Delete(Previous(offer.Id));
        // The state is written last: a crash before it leaves an older release number, and the same update is offered again.
        TfBotWriter.WriteAtomic(Current(offer.Id), bytes);
        Save(offer.Id, new State(offer.Release, before, offer.Release, s.Refused, shipped.IdentityHash));
        return bot;
    }

    internal bool CanGoBack(TfBotFile shipped) => For(shipped) != null;

    /// <summary>The release before (the shipped bot when there was none). The one left is not offered again.</summary>
    internal void GoBack(TfBotFile shipped)
    {
        string id = shipped.Id; var s = Of(id);
        if (For(shipped) == null) return;
        if (s.Previous > 0 && File.Exists(Previous(id)))
        {
            TfBotWriter.WriteAtomic(Current(id), File.ReadAllBytes(Previous(id))); File.Delete(Previous(id));
            Save(id, s with { Release = s.Previous, Previous = 0, Refused = s.Release });
        }
        else { Save(id, s with { Release = 0, Previous = 0, Refused = s.Release }); File.Delete(Current(id)); }
    }

    // ---------------------------------------------------------------- the server

    internal static async Task<IReadOnlyList<BotOffer>> Ask(HttpClient http, ServerAddress server, CancellationToken stop = default) =>
        BotIndex.Read(await Get(http, new Uri(server.Url, "/v1/bots"), BotIndex.MaxBytes, stop), server.PublicKey);

    internal static Task<byte[]> Download(HttpClient http, ServerAddress server, BotOffer offer, CancellationToken stop = default) =>
        Get(http, new Uri(server.Url, $"/v1/bots/{offer.Id}/{offer.Release}"), offer.Size, stop);

    /// <summary>Never more than <paramref name="most"/> bytes, whatever the answer claims.</summary>
    internal static async Task<byte[]> Get(HttpClient http, Uri url, long most, CancellationToken stop = default)
    {
        // The client's own delay ends with the headers: a server that stops in the middle of a file must not be waited for without end.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop); limit.CancelAfter(TimeSpan.FromMinutes(5)); stop = limit.Token;
        using var answer = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stop);
        answer.EnsureSuccessStatusCode();
        await using var from = await answer.Content.ReadAsStreamAsync(stop); using var to = new MemoryStream(); var buffer = new byte[1 << 16];
        for (int n; (n = await from.ReadAsync(buffer, stop)) > 0;) { if (to.Length + n > most) throw new TfMatchException("the answer is too large"); to.Write(buffer, 0, n); }
        return to.ToArray();
    }

    /// <summary><paramref name="redirects"/>: for the address an author gives, whose file may be kept elsewhere (never from HTTPS to HTTP). Otherwise no redirection: the address and its HTTPS are the ones written in the mod. A browser refuses to be told about cookies
    /// (PlatformNotSupportedException): there it follows its own rules, none sent to another site.</summary>
    internal static HttpClient Client(bool redirects = false)
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = redirects };
        if (!OperatingSystem.IsBrowser()) handler.UseCookies = false;
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
    }
}
