using System.Net;
using TfMatch;

namespace TfBots.Server;

public sealed record Options(string Data, int Port = 8790, long QuotaBytes = 5L << 30, int EachHour = 60, int AllHour = 3000);

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        string? Value(string name) { int i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        if (args.Length == 0 || args[0] != "serve" || Value("--data") is not { } data)
        {
            Console.Error.WriteLine("usage: TfBots.Server serve --data DIR [--port 8790]   (listens on this machine only)");
            return 2;
        }
        await using var app = Build(new Options(data, int.TryParse(Value("--port"), out int p) ? p : 8790));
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
        app.MapPost("/v1/matches", async (HttpContext http) =>
        {
            if (!limits.Allow(http.Connection.RemoteIpAddress)) return Answer(Received.TooMany, "too many matches, later");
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

    static IResult Answer(Received what, string why) => Results.Json(new { result = what.ToString().ToLowerInvariant(), why }, statusCode: what switch
    {
        Received.Kept => 201, Received.Duplicate => 200, Received.UnknownFormat => 415, Received.TooMany => 429, Received.Full => 507, _ => 400,
    });
}
