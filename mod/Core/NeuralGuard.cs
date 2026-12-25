using System;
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
        if (s.Hazards is not { } h || !(h.Any || h.GhostTarget >= 0)) return false;
        steps = 0;
        int best = Lives(s, h, choice, repeat, own);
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
            int lives = Lives(s, h, c, repeat, other);
            if (lives <= best) continue;
            best = lives; changed = true; c.CopyTo(keep);
        }
        if (changed) keep.CopyTo(choice);
        return changed;
    }

    /// <summary>The frames the archer lives after these buttons, with the best thing that may follow (H: all of them).</summary>
    static int Lives(NeuralScene s, BotHazards h, ReadOnlySpan<int> choice, int repeat, in Hands hands)
    {
        int best, still = best = Run(s, h, choice, repeat, hands, Next[0], 0);
        // The network presses only when it decides: nothing may be counted on in between.
        for (int wait = 0; wait <= LongestWait; wait += Math.Max(repeat, 4 / repeat * repeat))
        {
            // Standing still kills it before this wait is over: so does any longer one.
            if (best >= H || (wait > 0 && still <= s.Pending.Count + repeat + wait)) break;
            for (int n = 1; n < Next.Length && best < H && steps < MaxSteps; n++) best = Math.Max(best, Run(s, h, choice, repeat, hands, Next[n], wait));
        }
        return best;
    }

    static int Run(NeuralScene s, BotHazards h, ReadOnlySpan<int> choice, int repeat, in Hands hands, (int X, int Y, bool Jump, bool Dodge) next, int wait)
    {
        int then = repeat + wait;
        var w = s.World; var a = s.Me; bool pj = s.PrevJump, pd = s.PrevDodge; var met = h.Start();
        int pending = s.Pending.Count, dies = H;
        for (int t = 0; t < H && dies == H; t++)
        {
            int own = t - pending;
            var i = own < 0 ? s.Pending[t] : own < repeat ? NeuralBrain.Input(choice, own) : own < then ? default
                : new SimInput { MoveX = next.X, MoveY = next.Y, Aim = new Vector2(next.X, next.Y), Jump = next.Jump, DodgeCheck = next.Dodge && own == then };
            if (own >= 0)
            {
                if (own < repeat && hands.Aim is { } aim) i.Aim = aim;
                if (own < hands.Held || (choice[4] == 1 && own < hands.Hold)) i.DodgeCheck = true;
            }
            i.JumpPressed = i.Jump && !pj; i.DodgePressed = i.DodgeCheck && (!pd || own == 0 && hands.Held > 0 && choice[4] == 1); pj = i.Jump; pd = i.DodgeCheck;
            w.T = t; steps++;
            if (w.HasMovers && w.RiddenBy(a.Pos.X - 4f, a.Pos.X + 4f, a.Pos.Y + 8f, t, out var carried) >= 0) a.Pos += carried;
            if (w.HasMovers) w.T = t + 1;
            BotSim.Step(w, ref a, i, out _);
            if (h.Meet(ref a, t, s.Seat, i.MoveX, ref met) || (met.BlastAt > 0 && t == met.BlastAt && BotBlast.Kills(w, met.Blast, a.Pos, false, a.Ducking))) dies = t;
        }
        w.T = 0;
        return dies;
    }
}
