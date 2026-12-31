using System;

namespace TF.Bots.Core;

/// <summary>Where a brain's plans are made: another core (<see cref="BotWork"/>), or Bot.Arena's simulated device.</summary>
internal interface IBotWork
{
    void Start();
    bool Done { get; }
    /// <summary>Until the plan is over; the milliseconds waited. Throws when the plan failed.</summary>
    double Wait();
}

/// <summary>Plans asked for in advance (docs/commands.md, ADR 0015): what the mod does since 0.4.2, with no frame promised. The next <see cref="Lead"/> frames' buttons are
/// promised: no later plan changes them (only a reflex does, and it voids the plan too). A plan is asked for the frame after them, from the state they lead to
/// (BotSearch.SetPending). The game only ever looks whether it is over: when it is not, the running move goes on for
/// <see cref="HoldMax"/> frames after its script, then no button, and those frames are counted.
/// What is played then depends on how long a plan took: a match played again needs the buttons recorded, not a new computation.</summary>
internal sealed partial class BotBrain
{
    /// <summary>Frames promised; below 0: off, the game waits for each plan.</summary>
    internal int Lead = -1;
    /// <summary>tfbot-v2's hold_max.</summary>
    internal const int HoldMax = 6;
    internal const int DefaultLead = 2;

    /// <summary>The words of TFBOTS_PREVIEW: "botahead", or "botahead0" to "botahead9" for another lead.</summary>
    internal static int LeadOf(string preview) => LeadIn(preview.Split(','), "");

    /// <summary>The same for one kind: "botahead2:ID" is that kind's alone, so that a duel can tell; it wins over the word for all.</summary>
    internal static int LeadIn(string[] words, string kindId)
    {
        int all = -1;
        foreach (string word in words)
        {
            const string start = "botahead";
            if (!word.StartsWith(start, StringComparison.Ordinal)) continue;
            int at = start.Length, lead = DefaultLead;
            if (at < word.Length && char.IsAsciiDigit(word[at])) lead = word[at++] - '0';
            if (at == word.Length) all = lead;
            else if (word[at] == ':' && word.AsSpan(at + 1).SequenceEqual(kindId)) return lead;
        }
        return all;
    }

    internal Func<Action, IBotWork> Worker = run => new BotWork(run);
    IBotWork? work;
    /// <summary>The warm-up's own search (BotBrain.Warm), while <see cref="warming"/>: what a search remembers from one plan
    /// to the next (its strategy, its taunt) stays the real one's.</summary>
    BotSearch? spare; bool warming;
    /// <summary>The real search is in use by another thread; a warm-up's plan leaves it free.</summary>
    internal bool SearchBusy => Busy && !warming;
    uint seed; int seat;
    (bool jump, bool dodge, BotMacro? running, int clock, BotMacro? goTo) asked;
    long askedAt; double wokeMs;
    /// <summary>Done once just before the next plan, on its thread (the share of the graph of moves: BotPlatform.Make).</summary>
    internal Action? Before;

    static double Ms(long from) => System.Diagnostics.Stopwatch.GetElapsedTime(from).TotalMilliseconds;

    void Run()
    {
        // The clock is only measured for the log line; it never changes a decision.
        wokeMs = Ms(askedAt);
        if (Before is { } before) { Before = null; before(); }
        watch.Restart();
        (spare ?? search).Run(asked.jump, asked.dodge, asked.running, asked.clock, asked.goTo);
        watch.Stop();
    }

    readonly SimInput[] promised = new SimInput[BotSearch.MaxPending], taken = new SimInput[BotSearch.MaxPending + 1];
    int promisedCount, takenCount, inFlight, overdue;
    bool awaited;

    /// <summary>Buttons promised and not yet played: <see cref="Clock"/> is that many frames in front of the archer's buttons.</summary>
    internal int Promised => promisedCount;
    /// <summary>A plan is being made (perhaps one nobody awaits any more): the search is not to be touched.</summary>
    internal bool Busy => work is { Done: false };
    /// <summary>Plans played, those of them that came after their first frame, frames played without the plan due, and
    /// those among them with no button left to hold.</summary>
    internal long PlansPlayed, PlansLate, FramesHeld, FramesNeutral, FramesPlayed;

    void Forget() { promisedCount = takenCount = overdue = 0; awaited = false; }

    /// <summary>An update is over. True: a new plan is due, the caller sets the search's state from the level now, then
    /// <see cref="Ask"/>. <paramref name="delay"/>: frames between the bot's buttons and its archer.</summary>
    internal bool Look(int delay, int arrowSig)
    {
        Ready();
        if (Busy) return false;
        search.InputDelay = inFlight = Math.Clamp(delay, 0, BotSearch.MaxPending);
        int lead = Math.Min(Lead, BotSearch.MaxPending - inFlight);
        while (promisedCount < lead) promised[promisedCount++] = GoOn();
        return PlanDue(arrowSig);
    }

    /// <summary>Starts the plan for the first frame not promised: its runs play the buttons in flight, then the promised ones.</summary>
    internal void Ask(BotMacro? goTo, uint seed, int seat)
    {
        Span<SimInput> first = stackalloc SimInput[BotSearch.MaxPending];
        for (int k = 0; k < inFlight; k++) first[k] = Taken(inFlight - 1 - k);
        promised.AsSpan(0, promisedCount).CopyTo(first.Slice(inFlight));
        search.SetPending(first.Slice(0, inFlight + promisedCount));
        var last = Taken(inFlight);
        asked = (last.Jump, last.DodgeCheck, Clock > 0 && Clock < RunningFor(Current) ? Current : null, Clock, goTo);
        this.seed = seed; this.seat = seat;
        awaited = true; overdue = 0; askedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        (work ??= Worker(Run)).Start();
    }

    /// <summary>This frame's buttons; never waits.</summary>
    internal SimInput Take()
    {
        Ready();
        FramesPlayed++;
        SimInput b;
        if (promisedCount > 0)
        {
            b = promised[0];
            Array.Copy(promised, 1, promised, 0, --promisedCount);
        }
        else
        {
            if (Busy)
            {
                FramesHeld++; if (awaited) overdue++;
                if (Clock >= Current.Length + HoldMax) FramesNeutral++;
            }
            b = GoOn();
        }
        taken[takenCount++ % taken.Length] = b;
        return b;
    }

    /// <summary>The plan awaited, if it is over: its move follows the promised buttons. A late one starts now, from its first
    /// button (a dodge or a shot is one press: cut into, it would be lost).</summary>
    void Ready()
    {
        if (!awaited || Busy) return;
        awaited = false;
        work!.Wait();   // over: this only throws its failure
        PlansPlayed++; if (overdue > 0) PlansLate++;
        // BOT CPU (1/1): the plans made ahead count against the budget too; before, only those waited for did.
        if (BotWork.Budget || BudgetMs > 0) Spare(TestPlanMs ?? watch.Elapsed.TotalMilliseconds);
        bool says = LogPlans && sinceLog >= 60;
        Pick(seed, seat);
        if (says) Console.WriteLine($"[TF.Bots] bot ahead P{seat + 1}: {Lead} frames promised, {PlansPlayed} plans, {PlansLate} late, {FramesHeld} frames held without a plan, {FramesNeutral} of them neutral");
    }

    SimInput GoOn()
    {
        bool spent = Clock >= Current.Length + HoldMax;
        var b = Advance();
        return spent ? default : b;
    }

    /// <summary>The buttons played <paramref name="ago"/> frames before the last ones.</summary>
    SimInput Taken(int ago) => ago < takenCount ? taken[(takenCount - 1 - ago) % taken.Length] : default;

    /// <summary>Milliseconds of search a 60 Hz frame may take on average (the BOT CPU option, BotHost.SetCpu); 0: no limit, 6 with botbudget.</summary>
    public double BudgetMs;
    double usualMs;
    /// <summary>Tests: the milliseconds a plan made ahead is taken to have lasted.</summary>
    internal double? TestPlanMs;

    /// <summary>A time budget (BotWork.Budget): as many frames between plans, 1 to 4, as keep the search under BudgetMs a frame.
    /// Not fewer nodes a plan: the candidates cut first would be the last listed, the shots. A new arrow is still planned for
    /// at once.</summary>
    void Spare(double planMs)
    {
        usualMs += (planMs - usualMs) * 0.1;
        int every = Math.Clamp((int)Math.Ceiling(usualMs / (BudgetMs > 0 ? BudgetMs : 6)), 1, 4);
        if (every == ReplanEvery) return;
        ReplanEvery = every;
        if (LogPlans) Console.WriteLine(FormattableString.Invariant($"[TF.Bots] bot budget P{seat + 1}: a plan every {every} frames ({usualMs:0.0} ms a plan)"));
    }

}
