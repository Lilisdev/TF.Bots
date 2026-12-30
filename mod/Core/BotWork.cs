using System;
using System.Diagnostics;
using System.Threading;

namespace TF.Bots.Core;

/// <summary>A bot's plan on another core (user, 24/12: "on peut utiliser 1 CPU différent pour les bots"): started when the
/// game's update is over, it runs while the picture is drawn; the next update waits for what is left of it. The
/// same plan, bit for bit, as on the game's thread: nothing depends on how long it took.
/// TFBOTS_PREVIEW=botsync: started at the same moment on the game's own thread. botold: when the archer moves, as before 25/12.
/// botcheck: made twice and compared. botahead: asked for in advance, the game never waits (BotBrain.Ahead.cs).
/// botslow: one plan in ten takes 60 ms more, as a slow device's worst ones. botcold: nothing made ready while the archers
/// are frozen (to compare: the decisions are the same either way).</summary>
internal sealed class BotWork : IBotWork
{
    static readonly string preview = Environment.GetEnvironmentVariable("TFBOTS_PREVIEW") ?? "";
    internal static readonly bool Checks = preview.Contains("botcheck"), Early = !preview.Contains("botold");
    /// <summary>TFBOTS_PREVIEW=botbudget, off by default: a slow device plans less often (BotBrain.Spare). It changes what the bot does.</summary>
    internal static readonly bool Budget = preview.Contains("botbudget");
    static readonly string[] words = preview.Split(',');
    internal static readonly bool Waits = Array.IndexOf(words, "botwait") >= 0;
    /// <summary>Frames promised: 0 unless a trial says otherwise, the game never waits (docs/commands.md). "botwait": it waits, as before 30/12.</summary>
    internal static int LeadFor(string kindId) => Waits ? -1 : Math.Max(0, BotBrain.LeadIn(words, kindId));
    internal static readonly bool Cold = preview.Contains("botcold");
    static readonly bool slow = preview.Contains("botslow");
    int made;
    static readonly bool sync = preview.Contains("botsync");
    static bool threads = !sync;
    /// <summary>Plans may be asked ahead (botahead): on another core, or in a trial with botsync, where each is over at once, as on a device
    /// fast enough: a duel then tells what deciding earlier costs, not what late plans do.</summary>
    internal static bool Leads => threads || sync;
    /// <summary>Off for good once the device refused a thread.</summary>
    internal static bool Threads => threads;

    readonly Action what;
    readonly ManualResetEventSlim go = new(false), done = new(true);
    readonly object gate = new();
    Exception? failed;
    bool running;
    const int IdleMs = 10000;

    internal BotWork(Action what) => this.what = what;

    public void Start()
    {
        failed = null;
        if (!threads) { what(); return; }
        lock (gate)
        {
            done.Reset(); go.Set();
            if (running) return;
            try { new Thread(Loop) { IsBackground = true, Name = "bot" }.Start(); running = true; return; }
            catch (Exception e) { threads = false; go.Reset(); done.Set(); Console.WriteLine("[TF.Bots] bot: no other thread here, plans on the game's own: " + e.Message); }
        }
        what();
    }

    void Loop()
    {
        while (true)
        {
            // A bot removed, or its match over: its thread ends, the next plan makes another.
            if (!go.Wait(IdleMs)) lock (gate) { if (!go.IsSet) { running = false; return; } }
            go.Reset();
            try { if (slow && ++made % 10 == 0) Thread.Sleep(60); what(); } catch (Exception e) { failed = e; }
            done.Set();
        }
    }

    public bool Done => done.IsSet;

    /// <summary>Until the plan is over; how long that took, in milliseconds.</summary>
    public double Wait()
    {
        double ms = 0;
        if (!done.IsSet) { long from = Stopwatch.GetTimestamp(); done.Wait(); ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds; }
        if (failed is { } e) { failed = null; throw new InvalidOperationException("the plan failed", e); }
        return ms;
    }
}
