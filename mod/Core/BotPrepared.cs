using System;
using System.Diagnostics;

namespace TF.Bots.Core;

/// <summary>The decisions of a network, each good for <c>repeat</c> frames, made on another thread; the game never waits (docs/commands.md).
/// The game's thread reads the level, then <see cref="Ask"/>s; <c>think</c> may touch only what was read. While a decision is late the
/// last one goes on for <see cref="HoldMax"/> frames, nothing pressed anew, then no button.</summary>
internal sealed class BotPrepared(Action think, int repeat)
{
    internal const int HoldMax = 6;
    internal Func<Action, IBotWork> Worker = run => new BotWork(run);
    /// <summary>TFBOTS_PREVIEW=botwait: the game waits, as before 30/12.</summary>
    internal bool Waits = BotWork.Waits;

    IBotWork? work;
    bool awaited, any;
    int played;
    double ms;

    /// <summary>Being computed, perhaps for a round that is over: nothing <c>think</c> reads may be touched.</summary>
    internal bool Busy => work is { Done: false };
    /// <summary>The next frame needs a decision nobody has asked for.</summary>
    internal bool Due => !awaited && !Busy && (!any || played >= repeat);
    /// <summary>Whole frames played, and those of them that came while their decision was still being computed.</summary>
    internal long Frames, Late;
    /// <summary>How long the decision begun this frame took to compute; 0 on the others.</summary>
    internal double FreshMs { get; private set; }

    internal void Ask() { awaited = true; (work ??= Worker(Run)).Start(); }
    void Run() { long from = Stopwatch.GetTimestamp(); think(); ms = Stopwatch.GetElapsedTime(from).TotalMilliseconds; }

    /// <summary>A new round: nothing made before is played.</summary>
    internal void Forget() { awaited = any = false; played = 0; FreshMs = 0; }

    /// <summary>One whole frame: which frame of the decision it plays, 0 the first one of a new decision; -1: no button.</summary>
    internal int Take()
    {
        Frames++; FreshMs = 0;
        if (awaited && (Waits || !Busy))
        {
            awaited = false; work!.Wait();   // over, unless Waits: this only throws its failure
            any = true; played = 1; FreshMs = ms;
            return 0;
        }
        if (Busy && (!any || played >= repeat)) Late++;
        if (!any || played >= repeat + HoldMax) return -1;
        return played++;
    }

    /// <summary>No decision was possible (nobody to play against): the last one goes on.</summary>
    internal void GoOn() { if (any) played = Math.Min(played, repeat); }
}
