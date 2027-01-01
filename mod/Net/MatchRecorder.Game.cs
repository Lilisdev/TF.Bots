using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Monocle;
using TF.Bots.Core;
using TfMatch;
using TowerFall;

namespace TF.Bots;

/// <summary>Writes down the local Versus match being played, for the TF.Bots server (docs/tfmatch.md). It runs only when the player agreed
/// and a server exists; it reads the level after each update and changes nothing.</summary>
internal static class MatchRecorder
{
    /// <summary>For our own tools: matches are written in this folder and nothing is sent.</summary>
    static readonly string? Folder = Environment.GetEnvironmentVariable("TFBOTS_RECORD") is { Length: > 0 } f ? f : null;
    static readonly AccessTools.FieldRef<Player, InputState> used = AccessTools.FieldRefAccess<Player, InputState>("input");
    static Session? session; static Level? level; static TfMatchFile? match; static MatchRound? round;
    static int[] scores = new int[4]; static bool spoilt; static int total;

    internal static void Enter(Level now)
    {
        level = null; round = null;
        if (now.Session is not { } s || !(Online.Allowed || Folder != null) || TF.Bots.Core.BotInput.Carried || ModeOf(s.MatchSettings.Mode) is not { } mode) return;
        if (!ReferenceEquals(s, session)) { session = s; match = null; total = 0; spoilt = s.RoundIndex != 0; }
        if (spoilt) return;
        var seats = Seats(s, mode);
        if (match == null)
        {
            if (seats.Count < 2 || seats.All(x => x.Kind == SeatKind.Human)) { spoilt = true; return; }
            match = new TfMatchFile { Day = DateOnly.FromDateTime(DateTime.UtcNow), ModVersion = TfBotsMod.VersionText, Mode = mode, Seats = seats, Variants = s.MatchSettings.Variants.Variants.Any(v => v != null && v.Value) };
        }
        else if (!match.Seats.SequenceEqual(seats)) { Spoil(); return; }   // somebody else took a seat
        round = new MatchRound(); level = now; Array.Copy(s.Scores, scores, 4);
        var tiles = BotWorld.TilesOf(now);
        for (int y = 0; y < TfMatchFile.Height; y++) for (int x = 0; x < TfMatchFile.Width; x++)
        {
            int at = (y * TfMatchFile.Width + x) / 8; byte bit = (byte)(1 << (x & 7));
            if (tiles.SolidTile(x, y)) round.Solid[at] |= bit; else if (tiles.ThruTile(x, y)) round.Thru[at] |= bit;
        }
    }

    static void Spoil() { spoilt = true; match = null; round = null; level = null; }

    static MatchMode? ModeOf(Modes m) => m switch { Modes.LastManStanding => MatchMode.LastManStanding, Modes.HeadHunters => MatchMode.HeadHunters, Modes.TeamDeathmatch => MatchMode.TeamDeathmatch, _ => null };

    static List<MatchSeat> Seats(Session s, MatchMode mode)
    {
        var seats = new List<MatchSeat>();
        for (int i = 0; i < 4 && i < TFGame.PlayerInputs.Length; i++)
        {
            if (!TFGame.Players[i]) continue;
            byte team = mode == MatchMode.TeamDeathmatch ? (byte)s.GetScoreIndex(i) : (byte)255;
            if (TFGame.PlayerInputs[i] is not BotInput bot) { seats.Add(new((byte)i, team, SeatKind.Human)); continue; }
            seats.Add(TfBotsMod.Instance?.Published(bot.Kind.Id) is { } f
                ? new((byte)i, team, SeatKind.Bot, f.Id, f.Version, f.IdentityHash, (ushort)bot.ReactionMs)
                : new((byte)i, team, SeatKind.OtherBot, ReactionMs: (ushort)bot.ReactionMs));
        }
        return seats;
    }

    internal static void Update(Level now)
    {
        if (round == null || match == null || !ReferenceEquals(now, level) || now.Paused || now.Frozen || !(now.Session.RoundLogic?.RoundStarted ?? false)) return;
        // The round is decided: what follows is not play.
        if (now.Ending) return;
        if (round.Buttons.Count >= TfMatchFile.MaxUpdates || ++total > TfMatchFile.MaxTotalUpdates) { Spoil(); return; }
        int n = match.Seats.Count; var buttons = new MatchButtons[n]; bool shot = round.Buttons.Count % TfMatchFile.Every == 0; var archers = shot ? new MatchArcher[n] : null;
        for (int i = 0; i < n; i++)
        {
            var p = now.GetPlayer(match.Seats[i].Index);
            if (p == null || p.Dead) continue;
            var b = used(p);
            buttons[i] = new((sbyte)Math.Sign(b.MoveX), (sbyte)Math.Sign(b.MoveY), b.JumpCheck, b.ShootCheck || b.AltShootCheck, b.DodgeCheck, p.Aiming, p.Aiming ? Turn(p.AimDirection) : (byte)0);
            if (archers != null) archers[i] = new(true, Eighths(p.X), Eighths(p.Y), Speed(p.Speed.X), Speed(p.Speed.Y), (byte)Math.Clamp((int)p.State, 0, TfMatchFile.States - 1), (byte)Math.Min(p.Arrows.Count, 255),
                Kind(p.Arrows.HasArrows ? (int)p.Arrows.Arrows[0] : 0), p.Facing == Facing.Right, p.HasShield, p.OnGround, BotSearch.dodgeCooldownRef(p), (byte)Math.Clamp(p.State == Player.PlayerStates.Dodging ? 0 : BotSearch.CooldownLeft(p), 0, 255));
        }
        round.Buttons.Add(buttons);
        if (archers == null) return;
        var arrows = new List<MatchArrow>();
        foreach (var e in now[GameTags.Arrow])
            if (e is Arrow a && ArrowPath.Flying(a) && arrows.Count < TfMatchFile.MaxArrows)
                arrows.Add(new(Kind((int)a.ArrowType), a.PlayerIndex is >= 0 and < 4 ? (byte)a.PlayerIndex : (byte)255, Eighths(a.X), Eighths(a.Y), Speed(a.Speed.X), Speed(a.Speed.Y), BotSearch.FuseLeft(a) is >= 0 and int fuse ? (byte)Math.Min(fuse, 254) : (byte)255));
        var items = new List<MatchItem>();
        foreach (var e in now[GameTags.TreasureChest]) if (e is TreasureChest { State: TreasureChest.States.Closed } && items.Count < TfMatchFile.MaxItems) items.Add(new(true, Eighths(e.X), Eighths(e.Y)));
        foreach (var e in now[GameTags.Arrow]) if (e is Arrow { State: Arrow.ArrowStates.Stuck or Arrow.ArrowStates.LayingOnGround } && items.Count < TfMatchFile.MaxItems) items.Add(new(false, Eighths(e.X), Eighths(e.Y)));
        var m = now.Layers[0].GetFirst<Miasma>();
        static short Wide(float percent) => (short)Math.Clamp(BotMiasma.Width(percent), 0f, 320f);
        round.Snapshots.Add(new(archers, arrows.ToArray(), items.ToArray(), m == null ? default : new(m.Collidable, Wide(m.Percent + m.SideWeight), Wide(m.Percent - m.SideWeight))));
    }

    internal static void Exit(Level now)
    {
        if (round == null || match == null || !ReferenceEquals(now, level)) return;
        var s = now.Session; var r = round; round = null; level = null;
        if (r.Buttons.Count == 0) { Spoil(); return; }
        // The round is its who gained the most, if alone.
        var gained = Enumerable.Range(0, 4).Select(i => (i, by: i < s.Scores.Length ? s.Scores[i] - scores[i] : 0)).OrderByDescending(g => g.by).ToArray();
        r.Winner = gained[0].by > 0 && gained[0].by > gained[1].by ? (sbyte)gained[0].i : (sbyte)-1;
        match.Rounds.Add(r);
        int winner = s.GetWinner();
        if (winner < 0) { if (match.Rounds.Count >= TfMatchFile.MaxRounds) Spoil(); return; }
        match.Winner = (sbyte)winner; for (int i = 0; i < 4 && i < s.Scores.Length; i++) match.Scores[i] = (short)s.Scores[i];
        var done = match; Spoil();
        if (Folder == null) { Online.Finished(done); return; }
        System.IO.Directory.CreateDirectory(Folder);
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(Folder, done.Id.ToString("N") + ".tfmatch"), TfMatchFile.Close(done.ToBytes()));
    }

    static short Eighths(float v) => (short)Math.Clamp(Math.Round(v * 8f), short.MinValue, short.MaxValue);
    static short Speed(float v) => (short)Math.Clamp(Math.Round(v * 256f), short.MinValue, short.MaxValue);
    static byte Turn(float angle) => (byte)((int)Math.Round(angle / MathHelper.TwoPi * 256f) & 255);
    static byte Kind(int k) => (byte)(k is >= 0 and < TfMatchFile.ArrowKinds ? k : TfMatchFile.ArrowKinds - 1);
}

[HarmonyPatch(typeof(Level), nameof(Level.Update))]
[HarmonyPriority(Priority.Last)]
internal static class RecordUpdate
{
    static bool said;
    static void Postfix(Level __instance)
    {
        try { MatchRecorder.Update(__instance); }
        catch (Exception e) { if (!said) Console.WriteLine("[TF.Bots] recorder: " + e); said = true; }
    }
}
