using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using FortRise;
using HarmonyLib;
using TfMatch;
using TowerFall;

namespace TF.Bots;

/// <summary>The TF.Bots server as the player meets it: one question at the first start, then the options. Everything that waits for the
/// network runs on another thread; what it brings is applied in the main menu.</summary>
internal static class Online
{
    static readonly HttpClient http = Updates.Client();
    static readonly ConcurrentQueue<Action<MainMenu>> toDo = new();
    static Outbox? outbox; static bool looked, busy;
    static readonly HashSet<(string, int)> postponed = new();

    internal static readonly ServerAddress? Server = ServerAddress.Current;
    static BotSettings? Options => TfBotsMod.Instance?.GetSettings<BotSettings>();
    static void Say(string line) => Console.WriteLine("[TF.Bots] server: " + line);
    static Outbox Box => outbox ??= new Outbox(Path.Combine(TfBotsMod.PlayerFolder, ".waiting"), Say);

    /// <summary>The player was told and did not say no, and there is a server.</summary>
    internal static bool Allowed => Server != null && Options?.SendMatches == true;

    internal static void Choose(bool yes)
    {
        if (Options is not { } o) return;
        o.SendMatches = yes;
        if (!yes) try { Box.Empty(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say("the waiting matches were not deleted: " + e.Message); }
    }

    internal static void Finished(TfMatchFile match) => Task.Run(async () =>
    {
        try
        {
            if (!Allowed) return;
            Box.Put(match); Say($"a match of {match.Rounds.Count} rounds waits to be sent");
            // The answer may have changed while it was written.
            if (!Allowed) { Box.Empty(); return; }
            await SendWaiting();
        }
        catch (Exception e) { Say("the match was not kept: " + e.Message); }
    });

    static async Task SendWaiting()
    {
        if (Server is not { } server || !Allowed) return;
        int sent = await Box.Send(http, server, () => Allowed);
        if (sent > 0) Say($"{sent} sent");
    }

    internal static void Menu(MainMenu menu)
    {
        if (Options is not { } options || menu.State != MainMenu.MenuState.Main || menu.Transitioning || !menu.CanAct) return;
        if (options.LookForUpdates && TfBotsMod.Instance is { } mod) AuthorUpdates.Menu(mod);
        if (Server == null) return;
        if (options.SendMatches == null) { TellOnce(menu, options); return; }
        if (!looked) { looked = true; Task.Run(async () => { try { await SendWaiting(); } catch (Exception e) { Say(e.Message); } }); if (options.LookForUpdates) Look(false); }
        if (toDo.TryDequeue(out var next)) next(menu);
    }

    static void TellOnce(MainMenu menu, BotSettings options)
    {
        void Answer(bool yes) { Choose(yes); menu.SaveOnTransition = true; Say(yes ? "matches will be sent" : "nothing will be sent"); }
        Modal(menu, "TF.Bots", ["Your local matches with bots are sent", "to make the bots better.", "Moves and results only:", "no name, no account.", "You can change this in the options."],
            () => Answer(true), ("Send", () => Answer(true)), ("Do not send", () => Answer(false)));
    }

    /// <summary>Asks the server for its list; <paramref name="asked"/>: by the player, who gets an answer in any case.</summary>
    internal static void Look(bool asked)
    {
        if (Server is not { } server || busy) return;
        busy = true;
        Task.Run(async () =>
        {
            try
            {
                var index = await Updates.Ask(http, server);
                toDo.Enqueue(menu =>
                {
                    var offers = TfBotsMod.Instance!.Offers(index).Where(o => asked || !postponed.Contains((o.Id, o.Release))).ToList();
                    Say($"{offers.Count} bot updates");
                    foreach (var o in offers) toDo.Enqueue(m => Offer(m, server, o));
                    if (offers.Count == 0 && asked) Tell(menu, "Your bots are up to date");
                });
            }
            catch (Exception e) { Say("no list of bots: " + e.Message); if (asked) toDo.Enqueue(m => Tell(m, "The server does not answer")); }
            finally { busy = false; }
        });
    }

    static void Offer(MainMenu menu, ServerAddress server, BotOffer o) =>
        Modal(menu, "Bot update", [$"{o.Name} {o.Version} is ready", "The one you have is kept."], () => postponed.Add((o.Id, o.Release)),
            ("Install", () => Task.Run(async () =>
            {
                try { var bytes = await Updates.Download(http, server, o); toDo.Enqueue(m => Install(m, o, bytes)); }
                catch (Exception e) { Say($"{o.Id}: not received: {e.Message}"); toDo.Enqueue(m => Tell(m, "The update was not received")); }
            })),
            ("Later", () => postponed.Add((o.Id, o.Release))));

    static void Install(MainMenu menu, BotOffer o, byte[] bytes)
    {
        try { TfBotsMod.Instance!.Install(o, bytes); Say($"{o.Id} release {o.Release} installed"); Tell(menu, $"{o.Name} {o.Version} installed"); }
        catch (Exception e) when (e is TfMatchException or IOException or UnauthorizedAccessException or KeyNotFoundException) { Say($"{o.Id}: refused: {e.Message}"); Tell(menu, "The update was refused"); }
    }

    static void Tell(MainMenu menu, string what) => Modal(menu, "TF.Bots", [what], () => { }, ("OK", () => { }));

    static void Modal(MainMenu menu, string title, string[] text, Action back, params (string Name, Action Do)[] items)
    {
        var selected = menu.Layers.Values.SelectMany(l => l.Entities).OfType<MenuItem>().FirstOrDefault(i => i.Selected);
        if (selected != null) selected.Selected = false;
        menu.CanAct = false;
        void Close(Action then) { menu.CanAct = true; if (selected != null) selected.Selected = true; then(); }
        var modal = new UIModal(0) { Width = 240 }; modal.SetTitle(title);
        foreach (var line in text) modal.AddFiller(line);
        foreach (var (name, action) in items) modal.AddItem(name, () => Close(action));
        modal.SetOnBackCallBack(() => Close(back));
        menu.Add(modal);
        Say("shown: " + string.Join(" / ", text) + " [" + string.Join(", ", items.Select(i => i.Name)) + "]");
    }
}

[HarmonyPatch(typeof(MainMenu), nameof(MainMenu.Update))]
internal static class OnlineMenu
{
    static bool said;
    static void Postfix(MainMenu __instance)
    {
        try { Online.Menu(__instance); }
        catch (Exception e) { if (!said) Console.WriteLine("[TF.Bots] server: " + e); said = true; }
    }
}
