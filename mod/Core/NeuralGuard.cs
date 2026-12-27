using System;
using System.Runtime.InteropServices;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>The level's dangers for a network that has no input for them (SYNAPSE, ECHO: docs/decor.md). It only speaks when the
/// network's own buttons leave no way out: held for the decision, then whatever simple move follows, the archer dies of the
/// level. The decision then becomes the one the network likes best among those that live (else that live longest). SHOOT stays
/// the network's, as is any choice after the dodge (ECHO's aim). Without a danger in the level nothing is read and nothing changes.</summary>
internal static class NeuralGuard
{
    const int H = BotBoxes.Horizon;
    /// <summary>It may stand still up to this many frames before that move: a jump too early lands on what it jumps over.</summary>
    const int LongestWait = 20;
    /// <summary>Simulated frames a decision may cost: past them, the best found so far is played.</summary>
    internal static int MaxSteps = 4000;
    [ThreadStatic] static int steps;
    /// <summary>What the last decision cost.</summary>
    internal static int Steps => steps;
    /// <summary>The last decision's frames lived by the network's buttons and by those played (H: all of them), for the traces.</summary>
    [ThreadStatic] internal static int OwnLives, BestLives;
    /// <summary>What may follow the decision: stay, run, jump on the spot or to a side, dodge to a side or up.</summary>
    static readonly (int X, int Y, bool Jump, bool Dodge)[] Next =
    {
        (0, 0, false, false), (-1, 0, false, false), (1, 0, false, false), (0, 0, true, false), (-1, 0, true, false), (1, 0, true, false),
        (-1, 0, false, true), (1, 0, false, true), (0, -1, false, true),
    };

    /// <summary>How the brain's buttons go: its aim (null: its move), the frames a dodge it chooses stays held, and those an
    /// earlier one is still held for (ECHO's).</summary>
    internal readonly record struct Hands(Vector2? Aim, int Hold, int Held);

    /// <summary>Changes <paramref name="choice"/> (head indices) when it is a death; true when it did. A dodge it chooses then goes
    /// along the move, whatever the aim was.</summary>
    public static bool Apply(NeuralScene s, Span<int> choice, ReadOnlySpan<float> logits, int mask, int repeat, Vector2? aim = null, int hold = 1, int held = 0)
    {
        var own = new Hands(aim, hold, held); var other = new Hands(null, hold, held);
        OwnLives = BestLives = H;
        if (s.Hazards is not { } h || !(h.Any || h.GhostTarget >= 0)) return false;
        steps = 0;
        // Where the tried buttons left the archer; not used when a dodge is held past the decision (ECHO's): two decisions then differ beyond their own frames.
        Span<Run> tried = stackalloc Run[37]; int count = 0;
        int best = Lives(s, h, choice, repeat, own, tried, ref count);
        OwnLives = BestLives = best;
        if (best >= H) return false;
        bool changed = false;
        Span<int> c = stackalloc int[NeuralBrain.Heads], keep = stackalloc int[NeuralBrain.Heads];
        choice[..NeuralBrain.Heads].CopyTo(keep); c[3] = choice[3];
        Span<float> likes = stackalloc float[36];
        for (int k = 0; k < 36; k++) likes[k] = logits[k % 3] + logits[3 + k / 3 % 3] + logits[6 + k / 9 % 2] + logits[10 + k / 18];
        // The network's favourites first: the first that lives through is the one.
        for (int n = 0; n < 36 && best < H && steps < MaxSteps; n++)
        {
            int k = 0;
            for (int j = 1; j < 36; j++) if (likes[j] > likes[k]) k = j;
            likes[k] = float.NegativeInfinity;
            c[0] = k % 3; c[1] = k / 3 % 3; c[2] = k / 9 % 2; c[4] = k / 18;
            if (NeuralMask.Masked(mask, 2, c[2]) || NeuralMask.Masked(mask, 4, c[4])) continue;
            if (hold > repeat) count = 0;
            int lives = Lives(s, h, c, repeat, other, tried, ref count);
            if (lives <= best) continue;
            best = lives; changed = true; c.CopyTo(keep);
        }
        BestLives = best;
        if (changed) keep.CopyTo(choice);
        return changed;
    }

    /// <summary>A run stopped on its way: the frames played (or the one it died at), the archer, the buttons it held last.</summary>
    struct Run
    {
        public int T, Dies;
        public SimArcher Me;
        public BotHazards.Met Met;
        public bool Jump, Dodge;
    }

    /// <summary>The waits a move may follow: 0, then one a decision (4 frames at least) up to <see cref="LongestWait"/>.</summary>
    const int MostWaits = LongestWait / 4 + 1;

    /// <summary>The frames the archer lives after these buttons, with the best thing that may follow (H: all of them).
    /// Standing still is run once and every other move branches off it: the frames they share are simulated once. Buttons
    /// that leave the archer where buttons already tried left it (<paramref name="tried"/>) can do no better: -1.</summary>
    static int Lives(NeuralScene s, BotHazards h, ReadOnlySpan<int> choice, int repeat, in Hands hands, Span<Run> tried, ref int count)
    {
        // The network presses only when it decides: nothing may be counted on in between.
        int apart = Math.Max(repeat, 4 / repeat * repeat), pending = s.Pending.Count, waits = 0;
        var trunk = new Run { Dies = H, Me = s.Body ?? s.Me, Met = h.Start(), Jump = s.PrevJump, Dodge = s.PrevDodge };
        Span<Run> at = stackalloc Run[MostWaits];
        for (int wait = 0; wait <= LongestWait && waits < MostWaits; wait += apart)
        {
            Play(s, h, ref trunk, pending + repeat + wait, choice, repeat, hands, repeat + wait, Next[0]);
            if (wait == 0)
            {
                for (int k = 0; k < count; k++) if (Same(tried[k], trunk)) return -1;
                if (count < tried.Length) tried[count++] = trunk;
            }
            // Standing still kills it before this wait is over: so does any longer one.
            if (trunk.Dies < H || trunk.T >= H) break;
            at[waits++] = trunk;
        }
        var still = trunk;
        Play(s, h, ref still, H, choice, repeat, hands, H, Next[0]);
        // A wait that ends on the very frame standing still kills it is no way out either.
        while (waits > 1 && still.Dies <= pending + repeat + (waits - 1) * apart) waits--;
        int best = still.Dies;
        for (int w = 0; w < waits; w++)
            for (int n = 1; n < Next.Length && best < H && steps < MaxSteps; n++)
            {
                var run = at[w];
                Play(s, h, ref run, H, choice, repeat, hands, repeat + w * apart, Next[n]);
                best = Math.Max(best, run.Dies);
            }
        return best;
    }

    /// <summary>Two runs that stopped in the same state.</summary>
    static bool Same(in Run a, in Run b) => a.T == b.T && a.Dies == b.Dies && a.Jump == b.Jump && a.Dodge == b.Dodge
        && Bytes(a.Me).SequenceEqual(Bytes(b.Me)) && Bytes(a.Met).SequenceEqual(Bytes(b.Met));
    static ReadOnlySpan<byte> Bytes<T>(in T value) where T : unmanaged => MemoryMarshal.AsBytes(new ReadOnlySpan<T>(in value));

    /// <summary>Plays <paramref name="run"/> on to frame <paramref name="until"/> (H at most): the buttons already sent, then
    /// the decision's, nothing, and <paramref name="next"/> from its own frame <paramref name="then"/> on.</summary>
    static void Play(NeuralScene s, BotHazards h, ref Run run, int until, ReadOnlySpan<int> choice, int repeat, in Hands hands, int then, (int X, int Y, bool Jump, bool Dodge) next)
    {
        var w = s.World; int pending = s.Pending.Count;
        for (; run.T < until && run.T < H && run.Dies == H; run.T++)
        {
            int t = run.T, own = t - pending;
            var i = own < 0 ? s.Pending[t] : own < repeat ? NeuralBrain.Input(choice, own) : own < then ? default
                : new SimInput { MoveX = next.X, MoveY = next.Y, Aim = new Vector2(next.X, next.Y), Jump = next.Jump, DodgeCheck = next.Dodge && own == then };
            if (own >= 0)
            {
                if (own < repeat && hands.Aim is { } aim) i.Aim = aim;
                if (own < hands.Held || (choice[4] == 1 && own < hands.Hold)) i.DodgeCheck = true;
            }
            i.JumpPressed = i.Jump && !run.Jump; i.DodgePressed = i.DodgeCheck && (!run.Dodge || own == 0 && hands.Held > 0 && choice[4] == 1); run.Jump = i.Jump; run.Dodge = i.DodgeCheck;
            w.T = t; steps++;
            if (w.HasMovers && w.RiddenBy(run.Me.Pos.X - 4f, run.Me.Pos.X + 4f, run.Me.Pos.Y + 8f, t, out var carried) >= 0) run.Me.Pos += carried;
            if (w.HasMovers) w.T = t + 1;
            BotSim.Step(w, ref run.Me, i, out _);
            if (h.Meet(ref run.Me, t, s.Seat, i.MoveX, ref run.Met) || (run.Met.BlastAt > 0 && t == run.Met.BlastAt && BotBlast.Kills(w, run.Met.Blast, run.Me.Pos, false, run.Me.Ducking))) run.Dies = t;
        }
        w.T = 0;
    }
}
