using System.IO.Compression;
using System.Net;
using TfBots.Server;
using TfMatch;

static partial class Checks
{
    static int failures, checks;
    static void Check(bool ok, string what) { checks++; if (!ok) failures++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }
    static void Refused(string what, byte[] opened, string why)
    {
        try { TfMatchFile.Read(opened); Check(false, $"refused: {what} (it was read)"); }
        catch (TfMatchException e) { Check(e.Message.Contains(why), $"refused: {what} ({e.Message})"); }
        catch (Exception e) { Check(false, $"refused: {what} ({e.GetType().Name} instead)"); }
    }
    static readonly DateTimeOffset Now = new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

    static TfMatchFile Match(int updates = 21, Guid? id = null, DateOnly? day = null, MatchMode mode = MatchMode.LastManStanding)
    {
        bool teams = mode == MatchMode.TeamDeathmatch;
        var m = new TfMatchFile
        {
            Id = id ?? Guid.NewGuid(), Day = day ?? DateOnly.FromDateTime(DateTime.UtcNow), ModVersion = "0.3.0", Mode = mode,
            Seats = [new(0, teams ? (byte)0 : (byte)255, SeatKind.Human), new(2, teams ? (byte)1 : (byte)255, SeatKind.Bot, "lili.oracle", "2025b6", new string('a', 64), 50)],
            Winner = teams ? (sbyte)1 : (sbyte)2, Scores = teams ? [0, 1, 0, 0] : [0, 0, 1, 0],
        };
        var r = new MatchRound { Winner = m.Winner }; r.Solid[3] = 0x81;
        for (int t = 0; t < updates; t++)
        {
            r.Buttons.Add([new(-1, 1, true, false, t % 2 == 0, false, 0), new(1, 0, false, true, false, true, (byte)t)]);
            if (t % 4 == 0) r.Snapshots.Add(new([new(true, 800, -5, 12, -300, 2, 3, 1, true, false, true, true, 9), new(false, 0, 0, 0, 0, 0, 0, 0, false, true, false)], [new(3, 2, 100, 200, -1280, 5, 40)], [new(true, 640, 80), new(false, 8, 9)], new(true, 30, 12)));
        }
        m.Rounds.Add(r); return m;
    }

    static byte[] With(byte[] b, int at, byte v) { var c = (byte[])b.Clone(); c[at] = v; return c; }

    static void FormatChecks()
    {
        var m = Match(); var b = m.ToBytes(); var r = TfMatchFile.Read(TfMatchFile.Open(TfMatchFile.Close(b)));
        Check(r.ToBytes().SequenceEqual(b), "a match read back gives the same bytes");
        Check(r.Id == m.Id && r.Day == m.Day && r.Seats.SequenceEqual(m.Seats) && r.Winner == 2 && r.Scores[2] == 1 && r.Rounds[0].Solid[3] == 0x81, "its header and result are the ones written");
        Check(r.Rounds[0].Buttons.Count == 21 && r.Rounds[0].Buttons[20].SequenceEqual(m.Rounds[0].Buttons[20]) && r.Rounds[0].Snapshots.Count == 6
            && r.Rounds[0].Snapshots[5].Archers.SequenceEqual(m.Rounds[0].Snapshots[5].Archers) && r.Rounds[0].Snapshots[5].Arrows.SequenceEqual(m.Rounds[0].Snapshots[5].Arrows)
            && r.Rounds[0].Snapshots[5].Items.SequenceEqual(m.Rounds[0].Snapshots[5].Items) && r.Rounds[0].Snapshots[5].Miasma == new MatchMiasma(true, 30, 12), "so are its buttons, archers and arrows");
        Check(TfMatchFile.Read(Match(mode: MatchMode.TeamDeathmatch).ToBytes()).Winner == 1, "a team match reads");

        bool cut = true;
        for (int n = 0; n < b.Length; n++) { try { TfMatchFile.Read(b[..n]); cut = false; } catch (TfMatchException) { } catch (Exception) { cut = false; } }
        Check(cut, "cut anywhere, it is refused");
        int odd = 0; var rng = new Random(1);
        for (int k = 0; k < 20000; k++) { var c = (byte[])b.Clone(); for (int j = rng.Next(1, 4); j > 0; j--) c[rng.Next(c.Length)] = (byte)rng.Next(256); try { TfMatchFile.Read(c); } catch (TfMatchException) { } catch { odd++; } }
        Check(odd == 0, $"20,000 damaged copies: read or refused, never another failure ({odd})");
        Refused("a byte after the end", [.. b, 0], "after the end");
        Refused("another file", "PK not a match at all"u8.ToArray(), "not tfmatch/1");
        int seats = 8 + 16 + 4 + 1 + 5 + 1 + 1;   // magic, id, day, "0.3.0", mode, variants
        Check(b[seats] == 2, "the offsets used below are the right ones");
        Refused("9 seats", With(b, seats, 9), "9 seats");
        Refused("an unknown mode", With(b, seats - 2, 7), "mode");
        Refused("a control character in a text", With(b, seats - 4, 7), "characters");
        Refused("variants neither on nor off", With(b, seats - 1, 2), "a flag");
        Refused("seats out of order", With(b, seats + 4, 0), "out of order");
        Refused("a team outside a team match", With(b, seats + 2, 1), "team");
        Refused("a winner who does not play", With(b, b.Length - 9, 1), "nobody");
        Refused("a winner with a lower score", With(b, b.Length - 8, 9), "scores");
        Refused("a score for an empty seat", With(b, b.Length - 6, 1), "scores");
        bool Throws(Action<TfMatchFile> spoil) { var x = Match(); spoil(x); try { x.ToBytes(); return false; } catch (TfMatchException) { return true; } }
        Check(Throws(x => x.Rounds[0].Winner = 0), "written: a winner who won no round is refused");
        Check(Throws(x => x.Rounds[0].Snapshots.RemoveAt(0)), "written: a missing snapshot is refused");
        Check(Throws(x => x.Rounds.Clear()), "written: no round is refused");
        var human = new TfMatchFile { Day = m.Day, ModVersion = "1", Seats = [m.Seats[0], m.Seats[0] with { Index = 2 }], Winner = 2, Scores = m.Scores }; human.Rounds.AddRange(m.Rounds);
        bool alone = false; try { human.ToBytes(); } catch (TfMatchException e) { alone = e.Message.Contains("no bot"); } Check(alone, "a match without a bot is refused");
        var named = new TfMatchFile { Day = m.Day, ModVersion = "1", Seats = [m.Seats[0] with { BotId = "some.body" }, m.Seats[1]], Winner = 2, Scores = m.Scores }; named.Rounds.AddRange(m.Rounds);
        bool name = false; try { named.ToBytes(); } catch (TfMatchException e) { name = e.Message.Contains("a name"); } Check(name, "a person's seat can carry no name");

        var bomb = TfMatchFile.Close(new byte[TfMatchFile.MaxOpened + 1]); long before = GC.GetAllocatedBytesForCurrentThread();
        bool stopped = false; try { TfMatchFile.Open(bomb); } catch (TfMatchException e) { stopped = e.Message.Contains("once opened"); }
        Check(bomb.Length < 100000 && stopped, $"a bomb ({bomb.Length} bytes) is stopped at the limit");
        bool notGzip = false; try { TfMatchFile.Open(new byte[500]); } catch (TfMatchException) { notGzip = true; } Check(notGzip, "what is not gzip is refused");
    }

    static void StoreChecks(string root)
    {
        var clock = Now; var today = DateOnly.FromDateTime(Now.UtcDateTime);
        var s = new Matches(root, 1 << 20, () => clock); var id = Guid.NewGuid(); var sent = TfMatchFile.Close(Match(id: id, day: today).ToBytes());
        Check(s.Add(sent).Item1 == Received.Kept && s.Files().Count() == 1, "store: a match is kept");
        Check(s.Add(sent).Item1 == Received.Duplicate, "store: the same again is a duplicate");
        using (var ms = new MemoryStream()) { using (var z = new GZipStream(ms, CompressionLevel.NoCompression, true)) z.Write(TfMatchFile.Open(sent)); Check(s.Add(ms.ToArray()).Item1 == Received.Duplicate, "store: the same compressed otherwise is a duplicate"); }
        Check(s.Add(TfMatchFile.Close(Match(25, id, today).ToBytes())).Item1 == Received.Duplicate, "store: another content under the same id is a duplicate");
        Check(s.Add([1, 2, 3]).Item1 == Received.Refused && s.Files().Count() == 1, "store: a broken file leaves nothing");
        Check(s.Add(TfMatchFile.Close(Match(day: today.AddDays(3)).ToBytes())).Item1 == Received.Refused && s.Add(TfMatchFile.Close(Match(day: today.AddDays(-90)).ToBytes())).Item1 == Received.Refused, "store: a day to come or long past is refused");
        var next = Match().ToBytes(); next[7] = (byte)'2'; Check(s.Add(TfMatchFile.Close(next)).Item1 == Received.UnknownFormat, "store: a later format is told as such");
        File.WriteAllText(Path.Combine(root, "matches", "x.tmp"), "half");
        var again = new Matches(root, 1 << 20, () => clock);
        Check(again.Count == 1 && again.Add(sent).Item1 == Received.Duplicate && !File.Exists(Path.Combine(root, "matches", "x.tmp")), "store: duplicates are known after a restart, half files are gone");
        Check(new Matches(root, 10, () => clock).Add(TfMatchFile.Close(Match(day: today).ToBytes())).Item1 == Received.Full && again.Files().Count() == 1, "store: over its quota nothing is written");
        clock = Now.AddDays(Matches.KeepDays); Check(again.Expire() == 0, "store: kept 180 days");
        clock = Now.AddDays(Matches.KeepDays + 1); Check(again.Expire() == 1 && again.Count == 0 && !again.Files().Any(), "store: then deleted");

        var l = new Limits(2, 3, () => clock); IPAddress a = IPAddress.Parse("10.0.0.1"), v6 = IPAddress.Parse("2001:db8::1"), same = IPAddress.Parse("2001:db8::ffff");
        Check(l.Allow(a) && l.Allow(a) && !l.Allow(a), "limits: an address has its share"); Check(l.Allow(v6) && !l.Allow(IPAddress.Parse("10.0.0.9")), "limits: so has everyone together");
        clock = clock.AddHours(1); Check(l.Allow(v6) && l.Allow(same) && !l.Allow(v6), "limits: an hour later they start again; a /64 is one address");
    }

    static async Task HttpChecks(string root)
    {
        await using var app = Program.Build(new Options(root, 0, EachHour: 12)); await app.StartAsync();
        string url = app.Urls.Single(); Check(url.StartsWith("http://127.0.0.1:"), "http: it listens on this machine only");
        using var http = new HttpClient { BaseAddress = new Uri(url) };
        async Task<int> Send(byte[] b) { try { return (int)(await http.PostAsync("/v1/matches", new ByteArrayContent(b))).StatusCode; } catch (HttpRequestException e) { Console.WriteLine($"     no answer: {e.Message} / {e.InnerException?.GetType().Name} {e.InnerException?.Message}"); return -1; } }
        var sent = TfMatchFile.Close(Match(600).ToBytes());
        Check((await http.GetAsync("/v1/health")).IsSuccessStatusCode, "http: health");
        Check(await Send(sent) == 201 && await Send(sent) == 200, "http: kept (201), then a duplicate (200)");
        Check(await Send(new byte[100]) == 400, "http: a broken file (400)");
        Check(await Send(TfMatchFile.Close(new byte[TfMatchFile.MaxOpened + 1])) == 400, "http: a bomb (400)");
        Check(await Send(new byte[TfMatchFile.MaxSent + 1]) is 413 or -1, "http: too large (413)");
        var many = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => { var b = TfMatchFile.Close(Match(300).ToBytes()); return Send(b); }));
        Check(many.All(c => c == 201), $"http: six at once are all kept ({string.Join(" ", many)})");
        int last = 0; for (int k = 0; k < 4; k++) last = await Send(sent);
        Check(last == 429, $"http: past the limit it says so ({last})");
        Check(Directory.GetFiles(root, "*.tfmatch", SearchOption.AllDirectories).Length == 7, "http: seven matches on the disk, no more");
        await app.StopAsync();
    }

    /// <summary>One address may send twice an hour here; a broken file counts as well as a good one.</summary>
    static async Task ProxyChecks(string root)
    {
        foreach (bool behind in new[] { false, true })
        {
            await using var app = Program.Build(new Options(Path.Combine(root, behind.ToString()), 0, EachHour: 2, BehindProxy: behind)); await app.StartAsync();
            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
            async Task<int> From(string? who)
            {
                using var ask = new HttpRequestMessage(HttpMethod.Post, "/v1/matches") { Content = new ByteArrayContent(new byte[100]) };
                if (who != null) ask.Headers.TryAddWithoutValidation("X-Forwarded-For", who);
                using var answer = await http.SendAsync(ask); return (int)answer.StatusCode;
            }
            int one = await From("10.0.0.1"), two = await From("10.0.0.1"), other = await From("10.0.0.2");
            if (!behind) Check(one == 400 && two == 400 && other == 429, $"proxy: without one, another address in the header changes nothing ({one} {two} {other})");
            else
            {
                Check(one == 400 && two == 400 && other == 400, $"proxy: behind one, each sender has its own share ({one} {two} {other})");
                int lie = await From("10.0.0.7, 10.0.0.1"); Check(lie == 429, $"proxy: an address the sender made up does not count ({lie})");
                int a = await From(null), b = await From("not an address"), c = await From(null); Check(a == 400 && b == 400 && c == 429, $"proxy: without a readable address, the connection's own counts ({a} {b} {c})");
            }
            await app.StopAsync();
        }
    }

    static async Task<int> Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "tfbots-server-" + Guid.NewGuid().ToString("N")[..8]);
        try { FormatChecks(); StoreChecks(Path.Combine(root, "a")); await HttpChecks(Path.Combine(root, "b")); await ProxyChecks(Path.Combine(root, "p")); await ClientChecks.Run(Path.Combine(root, "c"), Check, Match); }
        catch (Exception e) { Check(false, $"the checks stopped: {e.GetType().Name} {e.Message}"); }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        Console.WriteLine($"{checks - failures}/{checks} checks passed"); return failures == 0 ? 0 : 1;
    }
}
