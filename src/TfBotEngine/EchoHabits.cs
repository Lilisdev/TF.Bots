using System;
using System.Collections.Generic;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>What the player ECHO imitates does and its network does too seldom or too roughly, as rules above the network
/// (docs/tfbot.md). Each is set by a number of the bot's file (<c>brain.params</c>), 0: the rule is off; all off, ECHO is its network alone.
/// The numbers come from that player's games against other people only. A rule speaks in its own situation, else the
/// network's buttons stay; NeuralGuard still has the last word on the level's dangers.</summary>
internal sealed class EchoHabits
{
    /// <summary>A rule's number, as <c>brain.params</c> names it.</summary>
    internal float LastDodge, HeadDodge, TrueAim;
    internal bool Any => LastDodge > 0f || HeadDodge > 0f || TrueAim > 0f;

    /// <summary>The flying arrows that can hurt the archer.</summary>
    internal readonly List<BotEyes.Arrow> Arrows = new();
    readonly Vector2[] one = new Vector2[1];

    /// <summary>The rules a file sets (TfBotReader.EchoParams has their ranges); an unknown name is refused.</summary>
    internal static EchoHabits From(IReadOnlyDictionary<string, float>? values)
    {
        var h = new EchoHabits();
        if (values != null)
            foreach (var (name, v) in values)
                switch (name)
                {
                    case nameof(LastDodge): h.LastDodge = v; break;
                    case nameof(HeadDodge): h.HeadDodge = v; break;
                    case nameof(TrueAim): h.TrueAim = v; break;
                    default: throw new ArgumentException($"unknown habit \"{name}\"");
                }
        return h;
    }

    /// <summary>Changes the network's <paramref name="choice"/> (EchoMind's heads) where a rule speaks. <paramref name="shoots"/>: the bow is drawn and these
    /// buttons let the arrow go. <paramref name="held"/>: frames the dodge button is still held.</summary>
    internal void Apply(NeuralScene s, Span<int> choice, ReadOnlySpan<float> logits, bool shoots, int held)
    {
        if (LastDodge > 0f && Arrows.Count > 0 || HeadDodge > 0f && s.FoeCount > 0) Dodge(s, choice, logits, held);
        if (TrueAim > 0f && shoots && choice[4] == 0 && s.FoeCount > 0) Aim(s, choice, logits);
    }

    // ------------------------------------------------------------ the last moment's dodge
    /// <summary>An arrow about to hit, or an enemy about to land on the archer's head, is dodged, at the last moment as the player does; a dodge that
    /// protects is not cut short; while none is ready, the move the network likes best among those that escape.</summary>
    void Dodge(NeuralScene s, Span<int> choice, ReadOnlySpan<float> logits, int held)
    {
        int hit = HitAt(s, choice, held);
        if (hit == Never) return;
        var me = s.Body ?? s.Me;
        Span<int> c = stackalloc int[6], keep = stackalloc int[6];
        choice.CopyTo(c); choice.CopyTo(keep);
        float liked = float.NegativeInfinity;
        if (me.Dodging && choice[4] == 1) { c[4] = 0; Try(s, c, held, 0f, keep, ref hit, ref liked); }
        else if (!me.Dodging && !me.DodgeCooldown && !me.NoDodge)
        {
            // Where the network aims first, then the way it likes best.
            c[4] = 1;
            Try(s, c, held, float.MaxValue, keep, ref hit, ref liked);
            if (hit < Never)
                for (int way = 1; way <= 8; way++) { c[5] = way; Try(s, c, held, logits[12 + way], keep, ref hit, ref liked); }
            c[5] = choice[5];
        }
        c[4] = 0;
        if (hit < Never)
            for (int k = 0; k < 18; k++)
            {
                c[0] = k % 3; c[1] = k / 3 % 3; c[2] = k / 9;
                Try(s, c, held, logits[c[0]] + logits[3 + c[1]] + logits[6 + c[2]], keep, ref hit, ref liked);
            }
        keep.CopyTo(choice);
    }

    const int Never = int.MaxValue;

    /// <summary>Keeps these buttons when they live longer than the best so far, or escape as it does and the network likes them more.</summary>
    void Try(NeuralScene s, ReadOnlySpan<int> c, int held, float like, Span<int> keep, ref int hit, ref float liked)
    {
        int at = HitAt(s, c, held);
        if (at < hit || at == hit && (hit < Never || like <= liked)) return;
        hit = at; liked = like; c.CopyTo(keep);
    }

    /// <summary>The frame (1: the next) the archer that keeps these buttons dies of an arrow (within <see cref="LastDodge"/> frames) or under an
    /// enemy's feet (within <see cref="HeadDodge"/>, which no dodge protects from), else <see cref="Never"/>.</summary>
    int HitAt(NeuralScene s, ReadOnlySpan<int> c, int held)
    {
        var w = s.World; var me = s.Body ?? s.Me; bool jump = s.PrevJump, dodge = s.PrevDodge; int hit = Never, arrows = (int)LastDodge, head = s.FoeCount > 0 ? (int)HeadDodge : 0;
        var foe = head > 0 ? s.Foes[0] : default;
        Span<BotEyes.Arrow> fly = stackalloc BotEyes.Arrow[arrows > 0 ? Math.Min(Arrows.Count, MostArrows) : 0];
        for (int k = 0; k < fly.Length; k++) fly[k] = Arrows[k];
        for (int t = 0; t < Math.Max(fly.Length > 0 ? arrows : 0, head) && hit == Never; t++)
        {
            w.T = t;
            var i = Buttons(c, t == 0); i.DodgeCheck |= t < held;
            i.JumpPressed = i.Jump && !jump; i.DodgePressed = i.DodgeCheck && (!dodge || t == 0 && held > 0 && c[4] == 1); jump = i.Jump; dodge = i.DodgeCheck;
            BotSim.Step(w, ref me, i, out _);
            one[0] = me.Pos;
            for (int k = 0; k < fly.Length && t < arrows; k++)
            {
                ref var a = ref fly[k];
                if (!a.Flying) continue;
                BotEyes.Carry(w, ref a, one, out _);
                if (!a.Flying) continue;
                if (me.Dodging) { if (BotSim.ArrowCaught(me.Pos, a.Pos)) a.Flying = false; }
                else if (BotSim.ArrowHits(me.Pos, a.Pos, me.Ducking)) { hit = t + 1; break; }
            }
            if (t >= head) continue;
            BotEyes.Carry(w, ref foe);
            if (BotSim.Stomps(foe.Pos, foe.Speed.Y, me.Pos, me.Speed.Y)) hit = t + 1;
        }
        w.T = 0;
        return hit;
    }

    /// <summary>More arrows than this in the air: the others are not looked at.</summary>
    const int MostArrows = 8;

    static SimInput Buttons(ReadOnlySpan<int> c, bool first) => new()
    {
        MoveX = c[0] - 1, MoveY = c[1] - 1, Jump = c[2] == 1, Shoot = c[3] == 1, DodgeCheck = first && c[4] == 1, Aim = Way(c[5]),
    };

    /// <summary>The aim head's way: none, then every 45 degrees from the right, clockwise.</summary>
    internal static Vector2 Way(int aim)
    {
        if (aim <= 0) return Vector2.Zero;
        double turn = (aim - 1) * Math.PI / 4; return new Vector2((float)Math.Cos(turn), (float)Math.Sin(turn));
    }

    // ------------------------------------------------------------ the shot's way
    /// <summary>The arrow about to leave goes where the network aims, unless that misses and another of the eight ways hits: then the one it likes best
    /// among those.</summary>
    void Aim(NeuralScene s, Span<int> choice, ReadOnlySpan<float> logits)
    {
        int last = (int)TrueAim;
        if (Strikes(s, choice[5], last) <= last) return;
        int best = -1;
        for (int k = 1; k <= 8; k++)
            if (k != choice[5] && (best < 0 || logits[12 + k] > logits[12 + best]) && Strikes(s, k, last) <= last) best = k;
        if (best > 0) choice[5] = best;
    }

    /// <summary>The frame an arrow shot now that way hits the nearest enemy going on with what it does, beyond <paramref name="last"/> when it does not.</summary>
    internal int Strikes(NeuralScene s, int way, int last)
    {
        var w = s.World; var from = s.Me.Pos + new Vector2(0f, -1f); var foe = s.Foes[0];
        var dir = BotSearch.LockOn(w, way > 0 ? Way(way) : new Vector2(s.Me.Facing, 0f), from, foe.Pos);
        var a = new BotEyes.Arrow { Pos = from, Speed = dir * 4f, Counter = 25f, Flying = true, Fuse = -1 };
        int hit = last + 1;
        for (int t = 0; t < last; t++)
        {
            w.T = t;
            BotEyes.Carry(w, ref foe);
            one[0] = foe.Pos; BotEyes.Carry(w, ref a, one, out _);
            if (!a.Flying) break;
            if (foe.Dodging) { if (BotSim.ArrowCaught(foe.Pos, a.Pos)) break; }
            else if (BotSim.ArrowHits(foe.Pos, a.Pos, foe.Ducking)) { hit = t + 1; break; }
        }
        w.T = 0;
        return hit;
    }
}
