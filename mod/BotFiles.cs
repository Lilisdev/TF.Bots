using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TfBot;

namespace TF.Bots;

/// <summary>Local Play discovery and selection before the chosen bots enter the game registry.</summary>
internal static class BotFiles
{
    internal delegate void Warning(string message, params object?[] args);

    /// <summary>Where learning bots' live copies go: a browser keeps only the game's Saves.</summary>
    internal static string LiveFolder(string playerFolder, bool browser) => browser ? "/Saves/TF.Bots/Live" : Path.Combine(playerFolder, ".live");

    internal static IEnumerable<string> List(string? browserUpdates, string playerFolder, IEnumerable<string> modFolders, Warning warn)
    {
        // An explicitly installed browser update wins over version strings (which can be hashes).
        foreach (var dir in new[] { browserUpdates, playerFolder }.Concat(modFolders))
        {
            if (dir == null || !Directory.Exists(dir)) continue;
            string[] found;
            try { found = Directory.GetFiles(dir, "*.tfbot", SearchOption.TopDirectoryOnly); }
            catch (Exception e) { warn("cannot list {dir}: {e}", dir, e.Message); continue; }
            Array.Sort(found, StringComparer.Ordinal);
            foreach (var f in found) yield return f;
        }
    }

    internal static Dictionary<string, TfBotFile> Choose(IEnumerable<string> files, string? browserUpdates, Warning warn)
    {
        // The first playable browser update wins; otherwise the highest ordinal version (first on a tie).
        var chosen = new Dictionary<string, TfBotFile>(StringComparer.Ordinal);
        foreach (var path in files)
        {
            TfBotFile f;
            try { f = TfBotReader.Read(path); }
            catch (Exception e) when (e is TfBotException or IOException or UnauthorizedAccessException)
            {
                warn("refused {file}: {why}", path, e.Message);
                continue;
            }
            if (!f.Brain.Known)
            {
                warn("{file}: {id} plays brain {kind} version {version}: {why} (not seated)", path, f.Id, f.Brain.Kind, f.Brain.Version, f.Brain.WhyUnknown);
                continue;
            }
            if (chosen.TryGetValue(f.Id, out var had))
            {
                if (browserUpdates != null && Path.GetDirectoryName(had.Source) == browserUpdates) continue;
                int c = string.CompareOrdinal(f.Version, had.Version);
                if (c == 0) warn("{file}: {id} {version} is also in {other}: the first one found is kept", path, f.Id, f.Version, had.Source);
                if (c <= 0) continue;
            }
            // A wrong character costs the bot its look, never its seat (docs/tfbot.md).
            if (f.CharacterWhy != null) warn("{file}: {id} plays without its own look: {why}", path, f.Id, f.CharacterWhy);
            chosen[f.Id] = f;
        }
        return chosen;
    }
}
