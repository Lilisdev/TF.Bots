using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using FortRise;
using Microsoft.Extensions.Logging;
using TfBot;
using TowerFall;

namespace TF.Bots;

/// <summary>TF.Bots (lili.tf.bots), the FortRise mod: every <c>.tfbot</c> of <c>&lt;TowerFall&gt;/Bots/</c>
/// (created at the first start) and of this mod's <c>bots/</c> folder becomes a bot a Local Play
/// seat can pick, in the modes its file allows. The files are read on load and again each time a
/// seat menu lists the bots (BotRegistry.Listing). The built-in engines handle <c>hyperfold.search</c>
/// through BotRegistry.RegisterSearch, <c>hyperfold.neural</c> through RegisterNeural, <c>ebe1kenobi.nova</c> through Register. A refused file
/// is logged with the reason; a file of a brain kind this reader does not know is listed ("needs a
/// newer TF.Bots") and never registered. Learning bots play their live copy
/// (<c>Bots/.live/ID/current.tfbot</c>, TfBotLive). A learning <c>hyperfold.search</c> bot (its file's
/// <c>learning.mode</c> "online") learns its listed weights in Local Play Versus (TfBotLearn): its kind is
/// registered with the point the next match plays, and at the match end its result is reported (a new
/// generation is saved) and the kind registered again with the next point.</summary>
public sealed class TfBotsMod : Mod
{
    public static TfBotsMod? Instance { get; private set; }
    readonly ILogger log;
    /// <summary>The ids this mod registered, with the identity hash of what plays (unchanged files are not registered again).</summary>
    readonly Dictionary<string, string> registered = new(StringComparer.Ordinal);
    /// <summary>Each folder's file list and dates at the last scan (a scan without change does nothing).</summary>
    string lastStamp = "";

    /// <summary>The live copies of learning bots, by id (TF.Bots' save API: <see cref="TfBotLive.Save"/>).</summary>
    public IReadOnlyDictionary<string, TfBotLive> Live => live;
    readonly Dictionary<string, TfBotLive> live = new(StringComparer.Ordinal);
    /// <summary>The learners of learning search bots, by id.</summary>
    readonly Dictionary<string, TfBotLearn> learners = new(StringComparer.Ordinal);
    /// <summary>The session whose result was reported (a match reports once).</summary>
    Session? reported;
    /// <summary>The bot kind id of each seat playing <see cref="seatsSession"/> (null: not a bot, or not playing), read at its levels' start.</summary>
    readonly string?[] seatKinds = new string?[4];
    Session? seatsSession;
    public override ModuleSettings CreateSettings() => new BotSettings();
    internal static bool NetworkModLoaded => AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "TF.EX.Domain");

    public TfBotsMod(IModContent content, IModuleContext context, ILogger logger) : base(content, context, logger)
    {
        Instance = this; log = logger;
        context.Harmony.PatchAll(typeof(TfBotsMod).Assembly);
        // Nothing of ours is in a match's state (the bots' buttons go through the seats' inputs, as a
        // controller's): known to TF.State, so TF.EX does not list this mod as a desync risk.
        bool declared = NetplayDeclaration.Declare(this, m => logger.LogWarning("{m}", m));
        try { Directory.CreateDirectory(PlayerFolder); }
        catch (Exception e) { logger.LogWarning("cannot create {dir}: {e}", PlayerFolder, e.Message); }
        Scan(true);
        BotRegistry.Listing += () => Scan(false);
        // A match ends when its last level ends (REMATCH, ARCHER SELECT, QUIT ...) with a winner. The seats are
        // read when a level starts: QUIT and ARCHER SELECT clear TFGame.Players before the level ends (seen in game 17/12).
        context.Events.Level.LevelEntered += (_, level) => SeatsPlaying(level);
        context.Events.Level.LevelExited += (_, level) => MatchEnded(level);
        logger.LogInformation("TF.Bots loaded ({count} bots from {player} and {shipped}, known to TF.State: {declared})",
            registered.Count, PlayerFolder, ShippedFolder ?? "-", declared);
    }

    /// <summary>The player's folder: <c>&lt;TowerFall&gt;/Bots</c>. The game's folder is where TowerFall's assembly
    /// is (as FortRise finds Mods/), not the process's base folder: a launcher (FortLauncher, mkpatch) runs from
    /// its own folder (seen in game 17/12).</summary>
    public static string PlayerFolder => Path.Combine(Path.GetDirectoryName(typeof(TFGame).Assembly.Location) is { Length: > 0 } d ? d : AppContext.BaseDirectory, "Bots");
    /// <summary>The live copies of learning bots: <c>&lt;TowerFall&gt;/Bots/.live</c>. In a browser only the game's
    /// Saves folder outlives the page: what a bot learned anywhere else was gone at the next load.</summary>
    public static string LiveFolder => BotFiles.LiveFolder(PlayerFolder, OperatingSystem.IsBrowser());
    /// <summary>The bots this mod ships with: <c>&lt;mod folder&gt;/bots</c> (null when the mod is a zip).</summary>
    string? ShippedFolder => string.IsNullOrEmpty(Meta?.PathDirectory) ? null : Path.Combine(Meta.PathDirectory, "bots");

    // The browser mirrors OPFS game/Saves at startup; downloads never replace shipped or player files.
    static string? BrowserUpdates => OperatingSystem.IsBrowser() ? "/Saves/TF.Bots/Updates" : null;

    /// <summary>Reads the folders and registers what changed. <paramref name="force"/>: even when no file changed.</summary>
    public void Scan(bool force)
    {
        List<string> files;
        try { files = BotFiles.List(BrowserUpdates, PlayerFolder, ShippedFolder, log.LogWarning).ToList(); }
        catch (Exception e) { log.LogWarning("scan: {e}", e.Message); return; }
        string stamp = string.Join("|", files.Select(f => { try { var i = new FileInfo(f); return f + ":" + i.Length + ":" + i.LastWriteTimeUtc.Ticks; } catch { return f; } }));
        if (!force && stamp == lastStamp) return;
        lastStamp = stamp;

        var chosen = BotFiles.Choose(files, BrowserUpdates, log.LogWarning);
        foreach (var (id, placed) in chosen)
        {
            try { Register(placed); }
            catch (Exception e) when (e is ArgumentException or TfBotException or IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                log.LogWarning("refused {file}: {why}", placed.Source, e.Message);
            }
        }
        // A file taken away: its bot leaves the list (a seat playing it falls back to OPTIONS' bot).
        foreach (var id in registered.Keys.Where(id => !chosen.ContainsKey(id)).ToList())
        {
            try { BotRegistry.Unregister(id); } catch (ArgumentException) { }
            registered.Remove(id); live.Remove(id); learners.Remove(id);
            log.LogInformation("{id}: its file is gone, bot removed", id);
        }
    }

    void Register(TfBotFile placed)
    {
        // A learning bot plays its live copy (the placed file is never written).
        TfBotFile plays = placed;
        string how = "";
        if (placed.Learns)
        {
            // The same placed file keeps its live copy and learner (games not saved yet stay counted).
            if (!live.TryGetValue(placed.Id, out var l) || l.Placed.IdentityHash != placed.IdentityHash)
            {
                l = TfBotLive.Open(placed, LiveFolder);
                live[placed.Id] = l; learners.Remove(placed.Id);
                if (l.Current.Brain.Kind == TfBotReader.SearchKind)
                {
                    try { learners[placed.Id] = TfBotLearn.Open(l); }
                    catch (InvalidOperationException e) { log.LogWarning("{id}: does not learn: {why}", placed.Id, e.Message); }
                }
            }
            plays = l.Current;
            how = $", live copy generation {l.Generation} ({l.How})" + (learners.TryGetValue(placed.Id, out var learn) ? $", learning {learn.Names.Count} weights, step {learn.Spsa.Step} ({learn.How})" : "");
        }
        else { live.Remove(placed.Id); learners.Remove(placed.Id); }
        RegisterKind(placed, plays, how);
    }

    /// <summary>Registers what plays for <paramref name="placed"/> (a learner's: the point its next match plays),
    /// unless the same file and weights are registered already.</summary>
    void RegisterKind(TfBotFile placed, TfBotFile plays, string how)
    {
        var weights = learners.TryGetValue(placed.Id, out var learn) ? learn.ParamsForNextGame() : plays.Brain.Params;
        string signature = plays.IdentityHash + " " + string.Join(",", weights.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => k.Key + "=" + BitConverter.SingleToInt32Bits(k.Value)));
        if (registered.TryGetValue(placed.Id, out var had) && had == signature) return;

        var modes = (plays.Modes.HasFlag(TfBotModes.Versus) ? BotModes.Versus : 0) | (plays.Modes.HasFlag(TfBotModes.Coop) ? BotModes.Coop : 0);
        string modeNames = modes.ToString();
        if (plays.Brain.Kind == TfBotReader.SearchKind)
        {
            var vn = plays.Brain.ValueNet;
            BotRegistry.RegisterSearch(plays.Id, plays.Name, plays.Version, new SearchBotSpec {
                Params = weights, ValueNet = vn != null ? plays.FileBytes[vn.File] : null,
                ValueWeight = vn?.Weight ?? 0f, ValueScale = vn?.Scale ?? 1f, ValueTopK = vn?.TopK ?? 0,
                ValueIncremental = vn?.Incremental ?? false, Walls = plays.Brain.Models?.Walls,
                Blasts = plays.Brain.Models?.Blasts, Specials = plays.Brain.Models?.Specials,
                ReactionMs = plays.ReactionMs
            }, modes);
        }
        else if (plays.Brain.Kind == TfBotReader.NeuralKind)
            BotRegistry.RegisterNeural(plays.Id, plays.Name, plays.Version, plays.FileBytes[plays.Brain.PolicyNet!], modes, plays.ReactionMs);
        else if (plays.Brain.Kind == TfBotReader.EchoKind)
            BotRegistry.RegisterEcho(plays.Id, plays.Name, plays.Version, plays.FileBytes[plays.Brain.PolicyNet!], modes, plays.ReactionMs);
        else if (plays.Brain.Kind == TfBotReader.NovaKind)
            BotRegistry.Register(plays.Id, plays.Name, () => new TF.Bots.Core.NovaBot(), plays.Version, modes);
        else return;
        registered[placed.Id] = signature;
        log.LogInformation("{id}: {name} {version} ({kind}, {modes}, identity {hash}) from {file}{how}",
            plays.Id, plays.Name, plays.Version, plays.Brain.Kind, modeNames, plays.ShortHash, placed.Source, how);
    }

    /// <summary>A level ended: if it ended a Local Play Versus match (a winner), each learning bot that played
    /// it reports its result (win: its seat or team won). A bot in seats that won and lost (it played itself)
    /// reports nothing; nor does a match quit before its end, a Co-op match or an online match.</summary>
    void MatchEnded(Level level)
    {
        try
        {
            var session = level.Session;
            if (learners.Count == 0 || session == null || ReferenceEquals(session, reported) || session.MatchSettings.SoloMode) return;
            int winner = session.GetWinner();
            if (winner < 0) return;
            reported = session;
            if (OnlineMatch()) return;
            var results = new Dictionary<string, TfBotGameResult?>(StringComparer.Ordinal);
            if (!ReferenceEquals(seatsSession, session)) return;
            for (int seat = 0; seat < seatKinds.Length; seat++)
            {
                if (seatKinds[seat] is not string id || !learners.ContainsKey(id)) continue;
                var r = session.GetScoreIndex(seat) == winner ? TfBotGameResult.Win : TfBotGameResult.Loss;
                results[id] = results.TryGetValue(id, out var had) && had != r ? null : r;
            }
            foreach (var (id, result) in results)
            {
                var learn = learners[id];
                if (result is not TfBotGameResult r) { log.LogInformation("{id}: played on both sides of the match: no result", id); continue; }
                var saved = learn.Report(r);
                log.LogInformation("{id}: {result} reported (step {step}{saved})", id, r, learn.Spsa.Step,
                    saved != null ? $", generation {saved.Lineage!.Generation} saved, identity {saved.ShortHash}" : "");
                var l = learn.Live;
                RegisterKind(l.Placed, l.Current, $", live copy generation {l.Generation}, next point of step {learn.Spsa.Step}");
            }
        }
        catch (Exception e) when (e is TfBotException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            log.LogWarning("learning: the match result was not saved: {why}", e.Message);
        }
    }

    /// <summary>A level starts: the seats playing it and their bot kinds, for its match's result (MatchEnded).</summary>
    void SeatsPlaying(Level level)
    {
        if (level.Session == null) return;
        seatsSession = level.Session;
        for (int seat = 0; seat < seatKinds.Length; seat++)
            seatKinds[seat] = seat < TFGame.PlayerInputs.Length && seat < TFGame.Players.Length && TFGame.Players[seat] ? KindIdOf(TFGame.PlayerInputs[seat]) : null;
    }

    static string? KindIdOf(PlayerInput? input) => BotHost.KindId(input);

    // Without a network adapter, fail closed if a network mod is present.
    bool OnlineMatch()
    {
        try
        {
            return BotHost.Managed ? BotHost.InMatch() : NetworkModLoaded;
        }
        catch (Exception e) { log.LogWarning("learning: {why}: match not counted", (e.InnerException ?? e).Message); return true; }
    }
}

/// <summary>TF.EX lists every loaded mod with a DLL as a desync risk unless it registered state events
/// with TF.State (its RegisterVariantStateEvents, found by reflection: TF.State is optional). This mod
/// changes no simulated state, so it declares an empty one.</summary>
internal static class NetplayDeclaration
{
    public static bool Declare(Mod module, Action<string>? log = null)
    {
        try
        {
            Type? exports = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                exports = assembly.GetType("TF.State.Core.Api.ModExports", false);
                if (exports != null) break;
            }
            MethodInfo? register = exports?.GetMethod("RegisterVariantStateEvents", BindingFlags.Public | BindingFlags.Static);
            if (register == null) { log?.Invoke("TF.State not loaded: nothing to declare"); return false; }
            Func<byte[]> save = () => Array.Empty<byte>();
            Action<byte[]> load = _ => { };
            register.Invoke(null, new object[] { module, "none", save, load });
            return true;
        }
        catch (Exception e)
        {
            log?.Invoke("TF.State declaration failed: " + (e.InnerException ?? e).Message);
            return false;
        }
    }
}
