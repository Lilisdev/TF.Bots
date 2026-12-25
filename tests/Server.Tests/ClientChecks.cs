using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using TF.Bots;
using TfBot;
using TfBots.Server;
using TfMatch;

/// <summary>The mod's own sending and updating, against the real server on this machine.</summary>
static class ClientChecks
{
    internal delegate TfMatchFile Maker(int updates = 21, Guid? id = null, DateOnly? day = null, MatchMode mode = MatchMode.LastManStanding);

    static byte[] Bot(string id, string version, double approach) => TfBotWriter.Pack(new JsonObject
    {
        ["format"] = "tfbot/1", ["id"] = id, ["name"] = "TEST", ["version"] = version, ["modes"] = new JsonArray("versus"),
        ["brain"] = new JsonObject { ["kind"] = "tfbots.search", ["version"] = 1, ["params"] = new JsonObject { ["Approach"] = approach } },
    }, new Dictionary<string, byte[]>());

    static async Task<string?> Fails(Func<Task> what) { try { await what(); return null; } catch (TfMatchException e) { return e.Message; } }

    internal static async Task Run(string root, Action<bool, string> check, Maker match)
    {
        check(ServerAddress.Of("http://127.0.0.1:1", "") != null && ServerAddress.Of("https://example.org", "") == null && ServerAddress.Of("http://10.0.0.1", "") == null
            && ServerAddress.Of("file:///etc", "") == null && ServerAddress.Of(null, null) == null, "client: a test's server is on this machine or refused");
        string data = Path.Combine(root, "server"), box = Path.Combine(root, "waiting");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256); using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        await using var app = Program.Build(new Options(data, 0)); await app.StartAsync();
        var server = new ServerAddress(new Uri(app.Urls.Single()), pub); using var http = Updates.Client();
        int Kept() => Directory.Exists(Path.Combine(data, "matches")) ? Directory.GetFiles(Path.Combine(data, "matches"), "*.tfmatch", SearchOption.AllDirectories).Length : 0;

        // ------------------------------------------------------------ matches
        var o = new Outbox(box);
        for (int k = 0; k < 3; k++) o.Put(match());
        check(o.Waiting().Length == 3 && await o.Send(http, server, () => false) == 0 && Kept() == 0 && o.Waiting().Length == 3, "client: without the player's yes nothing leaves");
        int asked = 0; check(await o.Send(http, server, () => asked++ == 0) == 1 && Kept() == 1, "client: a no in the middle stops the sending");
        check(await o.Send(http, server, () => true) == 2 && Kept() == 3 && o.Waiting().Length == 0, "client: what is kept by the server no longer waits");
        var same = match(); o.Put(same); o.Put(same); check(await o.Send(http, server, () => true) == 2 && Kept() == 4 && o.Waiting().Length == 0, "client: a match sent twice is kept once");
        Directory.CreateDirectory(box); File.WriteAllBytes(Path.Combine(box, "0.tfmatch"), new byte[50]); o.Put(match());
        check(await o.Send(http, server, () => true) == 1 && o.Waiting().Length == 0, "client: a refused file does not hold the next ones");
        for (int k = 0; k < Outbox.MaxWaiting + 5; k++) o.Put(match());
        string last = o.Waiting()[^1]; o.Put(match()); check(o.Waiting().Length == Outbox.MaxWaiting && o.Waiting()[^2] == last, "client: twenty wait at most, the oldest leave");
        o.Empty(); check(o.Waiting().Length == 0, "client: a no empties what waits");
        o.Put(match()); var nobody = new ServerAddress(new Uri("http://127.0.0.1:9"), pub);
        check(await o.Send(http, nobody, () => true) == 0 && o.Waiting().Length == 1, "client: no server, the match waits");
        var later = match().ToBytes(); later[7] = (byte)'2'; File.WriteAllBytes(Path.Combine(box, "0.tfmatch"), TfMatchFile.Close(later));
        check(await o.Send(http, server, () => true) == 0 && o.Outdated && o.Waiting().Length == 2, "client: a server of another format, nothing more is sent");

        // ------------------------------------------------------------ updates
        string ship = Path.Combine(root, "ship.tfbot"); byte[] v0 = Bot("lili.test", "v0", 0.1), v1 = Bot("lili.test", "v1", 0.2), v2 = Bot("lili.test", "v2", 0.3);
        Directory.CreateDirectory(root); File.WriteAllBytes(ship, v0); var shipped = TfBotReader.Read(ship); var all = new Dictionary<string, TfBotFile> { [shipped.Id] = shipped };
        var published = new Published(data); var u = new Updates(Path.Combine(root, "updates"), new Version(0, 3, 0));
        published.Publish(v0, "0.3.0", key); var index = await Updates.Ask(http, server);
        check(index.Count == 1 && u.Offers(index, all).Count == 0, "updates: the bot shipped is not offered again");
        byte[] first = File.ReadAllBytes(published.IndexPath);
        published.Publish(v1, "0.3.0", key); byte[] second = File.ReadAllBytes(published.IndexPath); index = await Updates.Ask(http, server); var offer = u.Offers(index, all).Single();
        check(offer is { Release: 2, Version: "v1" } && u.For(shipped) == null, "updates: a new release is offered, nothing is installed by itself");
        byte[] got = await Updates.Download(http, server, offer);
        byte[] bad = (byte[])got.Clone(); bad[40] ^= 1;
        check((await Fails(() => { u.Install(offer, bad, shipped); return Task.CompletedTask; }))?.Contains("announced") == true && u.For(shipped) == null, "updates: a byte changed on the way is refused, the bot stays");
        byte[] stranger = Bot("lili.other", "v1", 0.2); var lie = offer with { Size = stranger.Length, Sha256 = Convert.ToHexStringLower(SHA256.HashData(stranger)) };
        check((await Fails(() => { u.Install(lie, stranger, shipped); return Task.CompletedTask; }))?.Contains("another bot") == true, "updates: another bot's file is refused");
        byte[] junk = new byte[90]; check((await Fails(() => { u.Install(offer with { Size = 90, Sha256 = Convert.ToHexStringLower(SHA256.HashData(junk)) }, junk, shipped); return Task.CompletedTask; }))?.Contains("refused") == true, "updates: a file the reader refuses is refused");
        u.Install(offer, got, shipped);
        check(File.ReadAllBytes(u.For(shipped)!).SequenceEqual(v1) && File.ReadAllBytes(ship).SequenceEqual(v0) && u.Offers(index, all).Count == 0, "updates: installed, it plays; the shipped file is untouched; it is offered no more");
        published.Publish(v2, "0.3.0", key); index = await Updates.Ask(http, server); offer = u.Offers(index, all).Single(); u.Install(offer, await Updates.Download(http, server, offer), shipped);
        check(File.ReadAllBytes(u.For(shipped)!).SequenceEqual(v2), "updates: the next one replaces it");
        check(u.Offers(BotIndex.Read(second, pub), all).Count == 0 && await Fails(() => { u.Install(BotIndex.Read(second, pub)[0], v1, shipped); return Task.CompletedTask; }) == "an older release", "updates: an old list sent again brings nothing back");
        u.GoBack(shipped); check(File.ReadAllBytes(u.For(shipped)!).SequenceEqual(v1) && u.Offers(index, all).Count == 0, "updates: going back plays the one before, and the one left is not offered again");
        u.GoBack(shipped); check(u.For(shipped) == null && !u.CanGoBack(shipped), "updates: once more, the shipped bot plays");
        published.Publish(Bot("lili.test", "v3", 0.4), "0.3.0", key); index = await Updates.Ask(http, server); offer = u.Offers(index, all).Single();
        check(offer.Release == 4, "updates: a later release is offered again"); u.Install(offer, await Updates.Download(http, server, offer), shipped);
        var newer = TfBotReader.Read(Bot("lili.test", "v9", 0.9)); check(u.For(newer) == null, "updates: a TF.Bots that ships another bot plays its own");
        published.Publish(Bot("lili.test", "v4", 0.5), "9.0.0", key); check(u.Offers(await Updates.Ask(http, server), all).Count == 0, "updates: a bot for a newer TF.Bots is not offered");

        // ------------------------------------------------------------ the signature
        byte[] forged = BotIndex.Sign(BotIndex.Read(first, pub), other); File.WriteAllBytes(published.IndexPath, forged);
        check((await Fails(() => Updates.Ask(http, server)))?.Contains("not signed") == true, "updates: a list signed by someone else is refused");
        bool again = false; try { published.Publish(v2, "0.3.0", key); } catch (TfMatchException) { again = true; } check(again, "server: it does not sign over a list that is not its own");
        File.WriteAllText(published.IndexPath, "{}"); check(await Fails(() => Updates.Ask(http, server)) != null, "updates: an empty answer is refused");
        File.WriteAllBytes(published.IndexPath, new byte[BotIndex.MaxBytes + 1]); check((await Fails(() => Updates.Ask(http, server)))?.Contains("the answer is too large") == true, "updates: an endless answer is cut");
        check((await http.GetAsync(new Uri(server.Url, "/v1/bots/..%2F..%2Fmatches/1"))).StatusCode == HttpStatusCode.NotFound, "server: no path leaves the published bots");
        await app.StopAsync();
    }
}
