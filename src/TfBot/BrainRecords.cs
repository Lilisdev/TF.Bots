using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace TfBot;

/// <summary>What passes between a host and a <c>tfbot/2</c> brain, byte for byte as docs/tfbot-v2.md says: the match and the
/// view going in, the plan coming out. No WebAssembly here, no game: any host can use it.</summary>
public static class BrainRecords
{
    public const int MatchVersion = 1, ViewVersion = 1, PlanVersion = 1;
    public const int Seats = 4, TilesWide = 32, TilesHigh = 24, Tiles = TilesWide * TilesHigh;
    public const int MatchBytes = 48, ViewHeader = 48, ArcherBytes = 64, ArrowBytes = 32, BoxBytes = 32, PlanHeader = 20, InputBytes = 8, Quiver = 20;
    public const int MaxArchers = 8, MaxArrows = 128, MaxBoxes = 256, MaxInputs = 120, None = 255, FacingAim = 65535;
    /// <summary>The longest view: what a host needs to ask the brain for, once.</summary>
    public const int MaxViewBytes = ViewHeader + MaxArchers * ArcherBytes + MaxArrows * ArrowBytes + MaxBoxes * BoxBytes + Tiles;

    /// <summary><paramref name="teams"/>: one for each of the four seats, -1 for an empty one.</summary>
    public static byte[] Match(int seat, int mode, int goal, int tickHz, uint seed, ReadOnlySpan<int> teams)
    {
        if (teams.Length != Seats) throw new ArgumentException("one team for each of the four seats", nameof(teams));
        var b = new byte[MatchBytes]; var w = new Out(b); int players = 0;
        foreach (int t in teams) if (t >= 0) players++;
        w.I(MatchVersion); w.I(seat); w.I(players); w.I(mode); w.I(goal); w.I(tickHz); w.I(unchecked((int)seed)); w.I(0);
        foreach (int t in teams) w.I(t);
        return b;
    }

    /// <summary>Writes a view into <paramref name="to"/> (at least <see cref="MaxViewBytes"/>) and gives its length. Entries past the
    /// limits are left out, so the caller puts what matters most first; a number that is not finite is written as 0.
    /// <paramref name="tiles"/>: empty when the brain already has them.</summary>
    public static int View(Span<byte> to, in BrainMoment now, ReadOnlySpan<BrainArcher> archers, ReadOnlySpan<BrainArrow> arrows, ReadOnlySpan<BrainBox> boxes, ReadOnlySpan<byte> tiles)
    {
        if (tiles.Length != 0 && tiles.Length != Tiles) throw new ArgumentException($"{Tiles} tiles or none", nameof(tiles));
        archers = Most(archers, MaxArchers); arrows = Most(arrows, MaxArrows); boxes = Most(boxes, MaxBoxes);
        var w = new Out(to);
        w.I(ViewVersion); w.I(now.Frame); w.I(now.Round); w.I((int)now.State);
        w.F(now.MiasmaLeft); w.F(now.MiasmaRight); w.I((now.MiasmaKills ? 1 : 0) | (now.SeesLate ? 2 : 0)); w.I(archers.Length); w.I(arrows.Length); w.I(boxes.Length); w.I(tiles.Length); w.I(now.Lead);
        foreach (ref readonly var a in archers)
        {
            w.I(a.Seat); w.I(a.Team); w.F(a.X); w.F(a.Y); w.F(a.SpeedX); w.F(a.SpeedY); w.I((int)a.State); w.I(a.Facing); w.I((int)a.Flags); w.I(a.Arrows?.Count ?? 0); w.I(a.DodgeIn);
            for (int k = 0; k < Quiver; k++) w.B(a.Arrows != null && k < a.Arrows.Count ? a.Arrows[k] : (byte)None);
        }
        foreach (ref readonly var a in arrows)
        {
            w.I(a.Kind); w.I(a.Owner); w.F(a.X); w.F(a.Y); w.F(a.SpeedX); w.F(a.SpeedY); w.I(a.Stuck ? 1 : 0); w.I(a.BlastIn);
        }
        foreach (ref readonly var x in boxes)
        {
            w.I((int)x.Family); w.I(x.Detail); w.F(x.Left); w.F(x.Top); w.F(x.Right); w.F(x.Bottom); w.F(x.SpeedX); w.F(x.SpeedY);
        }
        foreach (byte t in tiles) w.B(t);
        return w.At;
    }

    static ReadOnlySpan<T> Most<T>(ReadOnlySpan<T> all, int n) => all.Length > n ? all[..n] : all;

    /// <summary>The plan a brain left at <paramref name="at"/> of its memory, copied out. False, with the reason, for anything the
    /// format does not allow: the brain is not trusted, its pointer neither.</summary>
    public static bool TryPlan(ReadOnlySpan<byte> memory, uint at, out BrainPlan plan, out string why)
    {
        plan = default;
        if (at > memory.Length || memory.Length - at < PlanHeader) { why = "plan outside the memory"; return false; }
        var b = memory[(int)at..];
        int version = I(b, 0), first = I(b, 4), count = I(b, 8), until = I(b, 12), urgency = I(b, 16);
        if (version != PlanVersion) { why = $"plan version {version}"; return false; }
        if (first < 0) { why = $"first frame {first}"; return false; }
        if (count is < 1 or > MaxInputs) { why = $"{count} inputs"; return false; }
        if (urgency is not (0 or 1)) { why = $"urgency {urgency}"; return false; }
        if (b.Length < PlanHeader + count * InputBytes) { why = "inputs outside the memory"; return false; }
        var inputs = new BrainInput[count];
        for (int k = 0; k < count; k++)
        {
            var i = b.Slice(PlanHeader + k * InputBytes, InputBytes);
            int x = (sbyte)i[0], y = (sbyte)i[1], aim = BinaryPrimitives.ReadUInt16LittleEndian(i[4..]); var buttons = (BrainButtons)i[2];
            bool again = buttons.HasFlag(BrainButtons.JumpAgain) && !buttons.HasFlag(BrainButtons.Jump) || buttons.HasFlag(BrainButtons.DodgeAgain) && !buttons.HasFlag(BrainButtons.Dodge);
            if (x is < -1 or > 1 || y is < -1 or > 1 || i[2] > 31 || again || aim > 255 && aim != FacingAim || i[3] != 0 || i[6] != 0 || i[7] != 0) { why = $"input {k}"; return false; }
            inputs[k] = new BrainInput((sbyte)x, (sbyte)y, buttons, (ushort)aim);
        }
        plan = new BrainPlan(first, inputs, until, urgency == 1); why = "";
        return true;
    }

    static int I(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadInt32LittleEndian(b[at..]);

    ref struct Out
    {
        readonly Span<byte> to;
        internal int At;
        internal Out(Span<byte> to) { this.to = to; At = 0; }
        internal void I(int v) { BinaryPrimitives.WriteInt32LittleEndian(to[At..], v); At += 4; }
        internal void F(float v) { BinaryPrimitives.WriteSingleLittleEndian(to[At..], float.IsFinite(v) ? v : 0f); At += 4; }
        internal void B(byte v) => to[At++] = v;
    }
}

public enum BrainRound { Waiting = 0, Playing = 1, Over = 2 }
public enum BrainState { Normal = 0, Ledge = 1, Ducking = 2, Dodging = 3, Dead = 4, Other = 5 }
[Flags] public enum BrainFlags { None = 0, OnGround = 1, Aiming = 2, Shield = 4, Wings = 8, WallSliding = 16 }
public enum BrainFamily { Block = 1, Platform = 2, JumpPad = 3, Coals = 4, Ice = 5, Mud = 6, Danger = 7, Chest = 8, Arrow = 9, Pickup = 10 }
/// <summary>The detail of a <see cref="BrainFamily.Pickup"/> box.</summary>
public enum BrainPickup { Unknown = 0, Shield = 1, Wings = 2, Boots = 3, Mirror = 4, TimeOrb = 5, DarkOrb = 6, LavaOrb = 7, SpaceOrb = 8, ChaosOrb = 9, Gem = 10 }
[Flags] public enum BrainButtons : byte { None = 0, Jump = 1, Shoot = 2, Dodge = 4, JumpAgain = 8, DodgeAgain = 16 }

/// <summary><paramref name="Lead"/>: frames from this view's to the first one a plan can still change (button delay); 0: this very one.
/// <paramref name="SeesLate"/>: the bot has a reaction time; it is not told how long.</summary>
public readonly record struct BrainMoment(int Frame, int Round, BrainRound State, float MiasmaLeft = 0f, float MiasmaRight = 0f, bool MiasmaKills = false, int Lead = 0, bool SeesLate = false);
/// <summary><paramref name="Arrows"/>: the kinds held, the next one to be shot first.</summary>
public readonly record struct BrainArcher(int Seat, int Team, float X, float Y, float SpeedX, float SpeedY, BrainState State, int Facing, BrainFlags Flags, int DodgeIn, IReadOnlyList<byte>? Arrows);
public readonly record struct BrainArrow(int Kind, int Owner, float X, float Y, float SpeedX, float SpeedY, bool Stuck, int BlastIn);
public readonly record struct BrainBox(BrainFamily Family, int Detail, float Left, float Top, float Right, float Bottom, float SpeedX, float SpeedY);

/// <summary>One frame of a plan. <paramref name="Aim"/>: 256ths of a turn, 0 to the right, 64 down; <see cref="BrainRecords.FacingAim"/>: ahead.</summary>
public readonly record struct BrainInput(sbyte MoveX, sbyte MoveY, BrainButtons Buttons, ushort Aim)
{
    public static readonly BrainInput Neutral = new(0, 0, BrainButtons.None, BrainRecords.FacingAim);
}

public readonly record struct BrainPlan(int First, BrainInput[] Inputs, int ThinkUntil, bool Urgent);

/// <summary>What a seat plays from the plans its brain gives (docs/tfbot-v2.md, "Playing the plans"): the game asks once a frame and
/// always has an answer.</summary>
public sealed class BrainPlayer
{
    readonly int holdMax;
    BrainPlan? now, next;
    BrainInput last = BrainInput.Neutral;
    int played = -1, held;

    public BrainPlayer(int holdMax) => this.holdMax = holdMax >= 0 ? holdMax : throw new ArgumentOutOfRangeException(nameof(holdMax));

    /// <summary>Frames answered without a plan so far: the last input held, then nothing pressed.</summary>
    public int Held { get; private set; }
    public int Neutral { get; private set; }

    /// <summary>A new plan: it replaces the running one from its first frame, or from the next frame if that one is past.</summary>
    public void Take(in BrainPlan plan) => next = plan;

    /// <summary>A new round or a new life: nothing of the former plans is left.</summary>
    public void Reset() { now = next = null; last = BrainInput.Neutral; played = -1; held = 0; }

    public BrainInput At(int frame)
    {
        if (frame <= played) throw new ArgumentException($"frame {frame} after {played}", nameof(frame));
        played = frame;
        if (next is { } n && frame >= n.First) { now = n; next = null; }
        if (now is { } p && frame - p.First < p.Inputs.Length) { held = 0; return last = p.Inputs[frame - p.First]; }
        // A press is one press: held on, never pressed anew.
        if (held++ < holdMax) { Held++; return last = last with { Buttons = last.Buttons & ~(BrainButtons.JumpAgain | BrainButtons.DodgeAgain) }; }
        Neutral++;
        return last = BrainInput.Neutral;
    }
}
