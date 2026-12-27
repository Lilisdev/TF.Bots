using System.Net;
using System.Security.Cryptography;
using TfMatch;

namespace TfBots.Server;

public sealed record Options(string Data, int Port = 8790, long QuotaBytes = 5L << 30, int EachHour = 60, int AllHour = 3000, bool BehindProxy = false);

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        string? Value(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (args.Length > 0 && args[0] == "publish" && Value("--data") is { } to && Value("--bot") is { } bot && Value("--key") is { } keyFile)
        {
            using var key = ECDsa.Create(); key.ImportFromPem(File.ReadAllText(keyFile));
            var offer = new Published(to).Publish(File.ReadAllBytes(bot), Value("--min-mod") ?? "0.3.0", key);
            Console.WriteLine($"published {offer.Id} release {offer.Release} ({offer.Version}, {offer.Sha256})");
            return 0;
        }
        if (args.Length > 0 && args[0] == "key" && Value("--out") is { } made)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var only = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows()) only.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var w = new StreamWriter(made, only)) w.Write(key.ExportPkcs8PrivateKeyPem());
            Console.WriteLine(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));   // the public half, for the mod
            return 0;
        }
        if (args.Length == 0 || args[0] != "serve" || Value("--data") is not { } data)
        {
            Console.Error.WriteLine("usage: TfBots.Server serve --data DIR [--port 8790] [--each-hour 60] [--behind-proxy]   (listens on this machine only; behind a proxy here, that proxy says who sends)\n       TfBots.Server publish --data DIR --bot FILE.tfbot --key PRIVATE.pem [--min-mod 0.3.0]\n       TfBots.Server key --out PRIVATE.pem   (prints the public key; never overwrites)");
            return 2;
        }
        int each = new Options(data).EachHour;
        // A limit that cannot be read must not become no limit, nor the usual one in silence.
        if (Value("--each-hour") is { } asked && (!int.TryParse(asked, out each) || each < 1)) { Console.Error.WriteLine("--each-hour: a number of matches, 1 at least"); return 2; }
        await using var app = Build(new Options(data, int.TryParse(Value("--port"), out int p) ? p : 8790, EachHour: each, BehindProxy: args.Contains("--behind-proxy")));
        await app.RunAsync();
        return 0;
    }

    /// <summary>The server, on the loopback address only: opening it on the Internet is a decision of its own (docs/adr/0011).</summary>
    public static WebApplication Build(Options o)
    {
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders(); b.Logging.AddSimpleConsole(c => c.SingleLine = true); b.Logging.SetMinimumLevel(LogLevel.Warning);
        b.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, o.Port);
            k.AddServerHeader = false; k.Limits.MaxRequestBodySize = TfMatchFile.MaxSent; k.Limits.MaxConcurrentConnections = 200;
            k.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10); k.Limits.MaxRequestHeadersTotalSize = 8192;
        });
        var app = b.Build();
        var matches = new Matches(o.Data, o.QuotaBytes); var limits = new Limits(o.EachHour, o.AllHour);
        // An opened match takes up to 24 MiB, its objects several times that: two at a time.
        var opening = new SemaphoreSlim(2);
        var daily = new Timer(_ => { try { matches.Expire(); } catch (IOException e) { app.Logger.LogWarning("expiry: {why}", e.Message); } }, null, TimeSpan.FromDays(1), TimeSpan.FromDays(1));
        app.Lifetime.ApplicationStopped.Register(daily.Dispose);

        app.MapGet("/v1/health", () => Results.Json(new { ok = true, format = TfMatchFile.Format }));
        var published = new Published(o.Data);
        app.MapGet("/v1/bots", () => File.Exists(published.IndexPath) ? Results.Bytes(File.ReadAllBytes(published.IndexPath), "application/json") : Results.NotFound());
        app.MapGet("/v1/bots/{id}/{release:int}", (string id, int release) => published.PathOf(id, release) is { } p ? Results.File(p, "application/octet-stream") : Results.NotFound());
        app.MapPost("/v1/matches", async (HttpContext http) =>
        {
            if (!limits.Allow(Sender(http, o.BehindProxy))) return Answer(Received.TooMany, "too many matches, later");
            // The body is not read: the connection cannot serve another request, and the client must know it.
            if (http.Request.ContentLength > TfMatchFile.MaxSent) http.Response.Headers.Connection = "close";
            if (http.Request.ContentLength > TfMatchFile.MaxSent) return Results.Json(new { result = "refused", why = "too large" }, statusCode: 413);
            byte[] sent;
            try { using var to = new MemoryStream(); await http.Request.Body.CopyToAsync(to, http.RequestAborted); sent = to.ToArray(); }
            catch (BadHttpRequestException e) { return Results.Json(new { result = "refused", why = "too large or cut" }, statusCode: e.StatusCode); }
            await opening.WaitAsync(http.RequestAborted);
            try { var (what, why) = await Task.Run(() => matches.Add(sent)); return Answer(what, why); }
            finally { opening.Release(); }
        });
        return app;
    }

    /// <summary>Who sends, for the limits only. Behind a proxy every connection is the proxy's: the address is then the last of X-Forwarded-For,
    /// the one the proxy wrote itself (those before it are the sender's word). Without a proxy the header is anybody's word: not read.</summary>
    static IPAddress? Sender(HttpContext http, bool behindProxy)
    {
        var direct = http.Connection.RemoteIpAddress;
        if (!behindProxy) return direct;
        string last = http.Request.Headers["X-Forwarded-For"].ToString().Split(',')[^1].Trim();
        return IPAddress.TryParse(last, out var said) ? said : direct;
    }

    static IResult Answer(Received what, string why) => Results.Json(new { result = what.ToString().ToLowerInvariant(), why }, statusCode: what switch
    {
        Received.Kept => 201, Received.Duplicate => 200, Received.UnknownFormat => 415, Received.TooMany => 429, Received.Full => 507, _ => 400,
    });
}
