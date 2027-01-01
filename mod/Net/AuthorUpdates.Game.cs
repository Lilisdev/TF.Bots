using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using TfBot;
using TfMatch;

namespace TF.Bots;

/// <summary>Bots that keep themselves up to date: a file that gives its <c>updateCheckUrl</c> (docs/tfbot.md, "Updates"). Once a start the address is asked,
/// a newer file is received and checked on another thread, and put in place in the main menu. The bot itself never reaches the network.</summary>
internal static class AuthorUpdates
{
    static readonly HttpClient http = Updates.Client(redirects: true);
    /// <summary>What the network brought, done on the game's own thread.</summary>
    static readonly ConcurrentQueue<Action<TfBotsMod>> toDo = new();
    static bool looked;
    static void Say(string line) => Console.WriteLine("[TF.Bots] update: " + line);

    /// <summary>For tests, TFBOTS_UPDATES: this machine answers instead of the addresses in the files. Refused anywhere else.</summary>
    static readonly Uri? stand = ServerAddress.Of(Environment.GetEnvironmentVariable("TFBOTS_UPDATES"), null)?.Url;
    static Uri At(string url) => stand == null ? new Uri(url) : new Uri(stand, new Uri(url).PathAndQuery);

    /// <summary>Each frame of the main menu, when the player lets bots look for updates.</summary>
    internal static void Menu(TfBotsMod mod)
    {
        if (!looked) { looked = true; foreach (var bot in mod.Followed()) Fetch(bot.Id, bot.UpdateCheckUrl!, BotNotice.MaxBytes, (m, bytes) => Read(m, bot, BotNotice.Read(bytes, bot))); }
        while (toDo.TryDequeue(out var next)) next(mod);
    }

    static void Read(TfBotsMod mod, TfBotFile bot, BotNotice notice)
    {
        if (!mod.Wants(notice.Offer)) { Say($"{bot.Id}: up to date"); return; }
        Fetch(bot.Id, notice.Url, notice.Offer.Size, (m, bytes) => { m.Install(notice.Offer, bytes); Say($"{bot.Id} {notice.Offer.Version} installed (release {notice.Offer.Release})"); });
    }

    static void Fetch(string id, string url, long most, Action<TfBotsMod, byte[]> then) => Task.Run(async () =>
    {
        try
        {
            var bytes = await Updates.Get(http, At(url), most);
            toDo.Enqueue(mod =>
            {
                try { then(mod, bytes); }
                catch (Exception e) when (e is TfMatchException or IOException or UnauthorizedAccessException or KeyNotFoundException) { Say($"{id}: refused: {e.Message}"); }
            });
        }
        catch (Exception e) { Say($"{id}: nothing received: {e.Message}"); }
    });
}
