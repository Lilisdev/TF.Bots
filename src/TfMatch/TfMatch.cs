using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace TfMatch;

/// <summary>A match the reader refuses, with the reason.</summary>
public sealed class TfMatchException(string message) : Exception(message) { }

public enum MatchMode : byte { LastManStanding = 0, HeadHunters = 1, TeamDeathmatch = 2 }
public enum SeatKind : byte { Human = 0, Bot = 1, OtherBot = 2 }

/// <summary>Who plays a seat. A person is "human" and nothing else. A bot that TF.Bots does not publish is "another bot":
/// its id is its author's, it is not sent.</summary>
public sealed record MatchSeat(byte Index, byte Team, SeatKind Kind, string BotId = "", string BotVersion = "", string BotIdentity = "", ushort ReactionMs = 0);

/// <summary>One seat's buttons for one update. <see cref="Aim"/>: 256ths of a turn, read only with the Aiming flag.</summary>
public readonly record struct MatchButtons(sbyte MoveX, sbyte MoveY, bool Jump, bool Shoot, bool Dodge, bool Aiming, byte Aim);

/// <summary>An archer every <see cref="TfMatchFile.Every"/> updates: positions in 8ths of a pixel, speeds in 256ths of a pixel an update.</summary>
public readonly record struct MatchArcher(bool Alive, short X, short Y, short SpeedX, short SpeedY, byte State, byte Arrows, byte NextArrow, bool FacesRight, bool Shield, bool OnGround, bool DodgeResting = false, byte DodgeRest = 0);
public readonly record struct MatchArrow(byte Type, byte Owner, short X, short Y, short SpeedX, short SpeedY, byte Fuse = 255);
/// <summary>A closed chest or an arrow to pick up.</summary>
public readonly record struct MatchItem(bool Chest, short X, short Y);
/// <summary>The miasma's width from each side, in pixels, and whether it kills.</summary>
public readonly record struct MatchMiasma(bool Deadly, short Left, short Right);
public sealed record MatchSnapshot(MatchArcher[] Archers, MatchArrow[] Arrows, MatchItem[] Items, MatchMiasma Miasma = default);

public sealed class MatchRound
{
    /// <summary>What is solid, 32 x 24 tiles, row by row, one bit each.</summary>
    public byte[] Solid { get; init; } = new byte[TfMatchFile.TileBytes];
    /// <summary>What an archer stands on but goes through from below, as <see cref="Solid"/>.</summary>
    public byte[] Thru { get; init; } = new byte[TfMatchFile.TileBytes];
    /// <summary>The score index that won the round (a seat, or 0/1 for a team), or -1.</summary>
    public sbyte Winner { get; set; } = -1;
    /// <summary>By update, then by seat in <see cref="TfMatchFile.Seats"/>' order.</summary>
    public List<MatchButtons[]> Buttons { get; init; } = new();
    /// <summary>One at updates 0, 4, 8...</summary>
    public List<MatchSnapshot> Snapshots { get; init; } = new();
}

/// <summary>A finished local match, format <c>tfmatch/1</c> (docs/tfmatch.md): what a player who agreed sends to the TF.Bots
/// server. It has no field for a name, an account or a machine. Used by the mod (writes) and the server (reads).</summary>
public sealed class TfMatchFile
{
    public const string Format = "tfmatch/1";
    public const int MaxSent = 2 << 20, MaxOpened = 24 << 20, MaxRounds = 200, MaxUpdates = 36000, MaxTotalUpdates = 360000, MaxArrows = 64, MaxItems = 64, Every = 4,
        Width = 32, Height = 24, TileBytes = Width * Height / 8, MaxReactionMs = 500, States = 32, ArrowKinds = 32;
    static readonly byte[] Magic = "TFMATCH1"u8.ToArray();

    /// <summary>Random, of this match only: it links nothing to anything.</summary>
    public Guid Id { get; init; } = Guid.NewGuid();
    /// <summary>The day it was played, nothing finer.</summary>
    public DateOnly Day { get; init; }
    public string ModVersion { get; init; } = "";
    public MatchMode Mode { get; init; }
    /// <summary>Some variant was on: not the ordinary game.</summary>
    public bool Variants { get; init; }
    public IReadOnlyList<MatchSeat> Seats { get; init; } = [];
    public List<MatchRound> Rounds { get; init; } = new();
    /// <summary>The score index that won (a seat, or a team), and each one's score.</summary>
    public sbyte Winner { get; set; }
    public short[] Scores { get; set; } = new short[4];

    // ---------------------------------------------------------------- write

    /// <summary>The opened bytes; what the server's duplicates are recognised by.</summary>
    public byte[] ToBytes()
    {
        Validate(this);
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.ASCII, true))
        {
            w.Write(Magic); w.Write(Id.ToByteArray()); w.Write(Day.DayNumber); Text(w, ModVersion); w.Write((byte)Mode); w.Write(Variants); w.Write((byte)Seats.Count);
            foreach (var s in Seats)
            {
                w.Write(s.Index); w.Write(s.Team); w.Write((byte)s.Kind);
                if (s.Kind == SeatKind.Bot) { Text(w, s.BotId); Text(w, s.BotVersion); w.Write(Convert.FromHexString(s.BotIdentity)); }
                if (s.Kind != SeatKind.Human) w.Write(s.ReactionMs);
            }
            w.Write((ushort)Rounds.Count);
            foreach (var r in Rounds)
            {
                w.Write(r.Solid); w.Write(r.Thru); w.Write(r.Winner); w.Write((ushort)r.Buttons.Count);
                foreach (var frame in r.Buttons)
                    foreach (var b in frame)
                    {
                        w.Write((byte)(b.MoveX + 1 | b.MoveY + 1 << 2 | (b.Jump ? 16 : 0) | (b.Shoot ? 32 : 0) | (b.Dodge ? 64 : 0) | (b.Aiming ? 128 : 0)));
                        w.Write(b.Aiming ? b.Aim : (byte)0);
                    }
                foreach (var s in r.Snapshots)
                {
                    foreach (var a in s.Archers)
                    {
                        w.Write((byte)((a.Alive ? 1 : 0) | (a.FacesRight ? 2 : 0) | (a.Shield ? 4 : 0) | (a.OnGround ? 8 : 0) | (a.DodgeResting ? 16 : 0)));
                        w.Write(a.X); w.Write(a.Y); w.Write(a.SpeedX); w.Write(a.SpeedY); w.Write(a.State); w.Write(a.Arrows); w.Write(a.NextArrow); w.Write(a.DodgeRest);
                    }
                    w.Write((byte)s.Arrows.Length);
                    foreach (var a in s.Arrows) { w.Write(a.Type); w.Write(a.Owner); w.Write(a.X); w.Write(a.Y); w.Write(a.SpeedX); w.Write(a.SpeedY); w.Write(a.Fuse); }
                    w.Write((byte)s.Items.Length);
                    foreach (var i in s.Items) { w.Write(i.Chest); w.Write(i.X); w.Write(i.Y); }
                    w.Write(s.Miasma.Deadly); w.Write(s.Miasma.Left); w.Write(s.Miasma.Right);
                }
            }
            w.Write(Winner); foreach (short s in Scores) w.Write(s);
        }
        return ms.ToArray();
    }

    static void Text(BinaryWriter w, string s) { w.Write((byte)s.Length); w.Write(Encoding.ASCII.GetBytes(s)); }

    public static byte[] Close(byte[] opened)
    {
        using var ms = new MemoryStream();
        using (var z = new GZipStream(ms, CompressionLevel.Optimal, true)) z.Write(opened);
        return ms.ToArray();
    }

    // ---------------------------------------------------------------- read (nothing in the bytes is trusted)

    /// <summary>What was sent, opened; never more than <see cref="MaxOpened"/> bytes, whatever it claims.</summary>
    public static byte[] Open(byte[] sent)
    {
        if (sent.Length > MaxSent) throw new TfMatchException($"larger than {MaxSent} bytes");
        try
        {
            using var z = new GZipStream(new MemoryStream(sent, false), CompressionMode.Decompress);
            using var to = new MemoryStream();
            var buffer = new byte[1 << 16];
            for (int n; (n = z.Read(buffer)) > 0;)
            {
                if (to.Length + n > MaxOpened) throw new TfMatchException($"larger than {MaxOpened} bytes once opened");
                to.Write(buffer, 0, n);
            }
            return to.ToArray();
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { throw new TfMatchException("not gzip"); }
    }

    public static string Hash(byte[] opened) => Convert.ToHexStringLower(SHA256.HashData(opened));

    public static TfMatchFile Read(byte[] opened)
    {
        var r = new Cursor(opened);
        if (!r.Bytes(8).SequenceEqual(Magic)) throw new TfMatchException("not " + Format);
        var id = new Guid(r.Bytes(16));
        int day = r.Int();
        if (day < 0 || day > DateOnly.MaxValue.DayNumber) throw new TfMatchException("day");
        string version = r.Text(16); var mode = (MatchMode)r.Byte(); bool variants = r.Flag(); int count = r.Byte();
        if (count is < 2 or > 4) throw new TfMatchException($"{count} seats");
        var seats = new MatchSeat[count];
        for (int i = 0; i < count; i++)
        {
            byte index = r.Byte(), team = r.Byte(); var kind = (SeatKind)r.Byte();
            string bot = "", botVersion = "", identity = "";
            if (kind == SeatKind.Bot) { bot = r.Text(48); botVersion = r.Text(6); identity = Convert.ToHexStringLower(r.Bytes(32)); }
            seats[i] = new MatchSeat(index, team, kind, bot, botVersion, identity, kind == SeatKind.Human ? (ushort)0 : (ushort)r.Short());
        }
        int rounds = (ushort)r.Short();
        if (rounds is < 1 or > MaxRounds) throw new TfMatchException($"{rounds} rounds");
        var file = new TfMatchFile { Id = id, Day = DateOnly.FromDayNumber(day), ModVersion = version, Mode = mode, Variants = variants, Seats = seats };
        for (int k = 0; k < rounds; k++)
        {
            var round = new MatchRound { Solid = r.Bytes(TileBytes).ToArray(), Thru = r.Bytes(TileBytes).ToArray(), Winner = (sbyte)r.Byte() };
            int updates = (ushort)r.Short();
            if (updates is < 1 or > MaxUpdates) throw new TfMatchException($"round {k + 1}: {updates} updates");
            r.Need((long)updates * count * 2);
            for (int t = 0; t < updates; t++)
            {
                var frame = new MatchButtons[count];
                for (int i = 0; i < count; i++)
                {
                    byte b = r.Byte(), aim = r.Byte();
                    if ((b & 3) == 3 || (b >> 2 & 3) == 3) throw new TfMatchException($"round {k + 1}: buttons");
                    if ((b & 128) == 0 && aim != 0) throw new TfMatchException($"round {k + 1}: an aim without aiming");
                    frame[i] = new MatchButtons((sbyte)((b & 3) - 1), (sbyte)((b >> 2 & 3) - 1), (b & 16) != 0, (b & 32) != 0, (b & 64) != 0, (b & 128) != 0, aim);
                }
                round.Buttons.Add(frame);
            }
            for (int t = 0; t < updates; t += Every)
            {
                var archers = new MatchArcher[count];
                for (int i = 0; i < count; i++)
                {
                    byte f = r.Byte();
                    if (f > 31) throw new TfMatchException($"round {k + 1}: archer flags");
                    archers[i] = new MatchArcher((f & 1) != 0, r.Short(), r.Short(), r.Short(), r.Short(), r.Byte(), r.Byte(), r.Byte(), (f & 2) != 0, (f & 4) != 0, (f & 8) != 0, (f & 16) != 0, r.Byte());
                }
                int n = r.Byte();
                if (n > MaxArrows) throw new TfMatchException($"round {k + 1}: {n} arrows");
                var arrows = new MatchArrow[n];
                for (int i = 0; i < n; i++) arrows[i] = new MatchArrow(r.Byte(), r.Byte(), r.Short(), r.Short(), r.Short(), r.Short(), r.Byte());
                int m = r.Byte();
                if (m > MaxItems) throw new TfMatchException($"round {k + 1}: {m} items");
                var items = new MatchItem[m];
                for (int i = 0; i < m; i++) items[i] = new MatchItem(r.Flag(), r.Short(), r.Short());
                round.Snapshots.Add(new MatchSnapshot(archers, arrows, items, new MatchMiasma(r.Flag(), r.Short(), r.Short())));
            }
            file.Rounds.Add(round);
        }
        file.Winner = (sbyte)r.Byte();
        for (int i = 0; i < 4; i++) file.Scores[i] = r.Short();
        if (!r.AtEnd) throw new TfMatchException("bytes after the end");
        Validate(file);
        return file;
    }

    /// <summary>The rules both sides keep: the mod never sends what the server would refuse.</summary>
    static void Validate(TfMatchFile m)
    {
        static void Must(bool ok, string what) { if (!ok) throw new TfMatchException(what); }
        Must(Enum.IsDefined(m.Mode), "mode");
        Must(m.ModVersion.Length is > 0 and <= 16 && m.ModVersion.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-'), "TF.Bots version");
        Must(m.Seats.Count is >= 2 and <= 4, "seats");
        bool teams = m.Mode == MatchMode.TeamDeathmatch;
        for (int i = 0; i < m.Seats.Count; i++)
        {
            var s = m.Seats[i];
            Must(s.Index < 4 && (i == 0 || s.Index > m.Seats[i - 1].Index), "seats out of order");
            Must(Enum.IsDefined(s.Kind), "a seat of an unknown kind");
            Must(teams ? s.Team < 2 : s.Team == 255, "team");
            Must(s.ReactionMs <= MaxReactionMs, "reaction time");
            if (s.Kind != SeatKind.Bot) { Must(s.BotId == "" && s.BotVersion == "" && s.BotIdentity == "", "a name on a seat that is not a published bot"); continue; }
            Must(TfBot.TfBotReader.ValidId(s.BotId), "bot id");
            Must(s.BotVersion.Length <= 6 && s.BotVersion.All(c => c is > ' ' and <= '~'), "bot version");
            Must(s.BotIdentity.Length == 64 && s.BotIdentity.All(char.IsAsciiHexDigitLower), "bot identity");
        }
        Must(m.Seats.Any(s => s.Kind != SeatKind.Human), "no bot in the match");
        Must(m.Rounds.Count is >= 1 and <= MaxRounds, "rounds");
        long total = 0;
        foreach (var r in m.Rounds)
        {
            Must(r.Solid.Length == TileBytes && r.Thru.Length == TileBytes, "tiles");
            Must(r.Buttons.Count is >= 1 and <= MaxUpdates && r.Snapshots.Count == (r.Buttons.Count + Every - 1) / Every, "updates");
            Must((total += r.Buttons.Count) <= MaxTotalUpdates, "a match too long");
            Must(r.Winner == -1 || Plays(m, r.Winner), "a round won by nobody who plays");
            foreach (var f in r.Buttons)
            {
                Must(f.Length == m.Seats.Count, "buttons");
                foreach (var b in f) Must(b.MoveX is >= -1 and <= 1 && b.MoveY is >= -1 and <= 1, "buttons");
            }
            foreach (var s in r.Snapshots)
            {
                Must(s.Archers.Length == m.Seats.Count && s.Arrows.Length <= MaxArrows && s.Items.Length <= MaxItems, "a snapshot's size");
                Must(s.Miasma.Left is >= 0 and <= 320 && s.Miasma.Right is >= 0 and <= 320, "miasma");
                foreach (var a in s.Archers) Must(a.State < States && a.NextArrow < ArrowKinds, "archer");
                foreach (var a in s.Arrows) Must(a.Type < ArrowKinds && (a.Owner < 4 || a.Owner == 255), "arrow");
            }
        }
        Must(m.Scores.Length == 4 && Plays(m, m.Winner), "a match won by nobody who plays");
        for (int i = 0; i < 4; i++) Must(Plays(m, i) ? m.Scores[i] <= m.Scores[m.Winner] : m.Scores[i] == 0, "scores against the winner");
        // Headhunters may win on points without a round to themselves.
        Must(m.Mode == MatchMode.HeadHunters || m.Rounds.Any(r => r.Winner == m.Winner), "a winner without a round won");
    }

    static bool Plays(TfMatchFile m, int score) => score >= 0 && m.Seats.Any(s => (m.Mode == MatchMode.TeamDeathmatch ? s.Team : s.Index) == score);

    sealed class Cursor(byte[] b)
    {
        int at;
        public bool AtEnd => at == b.Length;
        public void Need(long n) { if (n > b.Length - at) throw new TfMatchException("cut short"); }
        public ReadOnlySpan<byte> Bytes(int n) { Need(n); at += n; return b.AsSpan(at - n, n); }
        public byte Byte() => Bytes(1)[0];
        public bool Flag() => Byte() switch { 0 => false, 1 => true, _ => throw new TfMatchException("a flag neither 0 nor 1") };
        public short Short() => BitConverter.ToInt16(Bytes(2));
        public int Int() => BitConverter.ToInt32(Bytes(4));
        public string Text(int max)
        {
            int n = Byte(); if (n > max) throw new TfMatchException("a text too long");
            var s = Bytes(n); foreach (byte c in s) if (c is <= 32 or > 126) throw new TfMatchException("a text with other characters");
            return Encoding.ASCII.GetString(s);
        }
    }
}
