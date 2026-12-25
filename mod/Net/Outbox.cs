using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using TfMatch;

namespace TF.Bots;

/// <summary>The matches waiting to be sent: one file each, oldest first, <see cref="MaxWaiting"/> at most. Nothing enters without the
/// player's yes, and a no empties it.</summary>
internal sealed class Outbox(string folder, Action<string>? say = null)
{
    internal const int MaxWaiting = 20;
    readonly SemaphoreSlim one = new(1); readonly object files = new(); int number;
    /// <summary>The server reads another format: nothing more is sent by this version of TF.Bots until the game restarts.</summary>
    internal bool Outdated { get; private set; }

    internal string[] Waiting() { lock (files) return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.tfmatch").Order(StringComparer.Ordinal).ToArray() : []; }

    internal void Put(TfMatchFile match)
    {
        byte[] sent = TfMatchFile.Close(match.ToBytes());
        if (sent.Length > TfMatchFile.MaxSent) { say?.Invoke("a match too long to be sent"); return; }
        lock (files)
        {
            Directory.CreateDirectory(folder);
            TfBot.TfBotWriter.WriteAtomic(Path.Combine(folder, $"{DateTime.UtcNow.Ticks:D19}-{number++:D4}.tfmatch"), sent);
            foreach (var old in Waiting().SkipLast(MaxWaiting)) File.Delete(old);
        }
    }

    internal void Empty() { lock (files) if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    /// <summary>Tries each waiting match once. Stops at the first sign that the server cannot take more now, or when
    /// <paramref name="allowed"/> says the player changed their mind.</summary>
    internal async Task<int> Send(HttpClient http, ServerAddress server, Func<bool> allowed, CancellationToken stop = default)
    {
        if (Outdated || !await one.WaitAsync(0, stop)) return 0;
        int kept = 0;
        try
        {
            foreach (var path in Waiting())
            {
                if (!allowed()) return kept;
                byte[] sent; try { sent = await File.ReadAllBytesAsync(path, stop); } catch (IOException) { continue; }
                using var answer = await http.PostAsync(new Uri(server.Url, "/v1/matches"), new ByteArrayContent(sent), stop);
                int code = (int)answer.StatusCode;
                if (code == 415) { Outdated = true; say?.Invoke("the server needs a newer TF.Bots: nothing more is sent"); return kept; }
                if (code is not (200 or 201 or 400 or 413)) { say?.Invoke($"the server is busy ({code}): another time"); return kept; }
                lock (files) File.Delete(path);
                if (code is 200 or 201) kept++; else say?.Invoke("the server refused a match: " + code);
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { say?.Invoke("not sent now: " + e.Message); }
        finally { one.Release(); }
        return kept;
    }
}
