using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using TfBot;

namespace TfBot.Tests;

/// <summary><c>character</c> (docs/tfbot.md): read when right, and never a reason to refuse the bot. The pictures are made here, none comes from the game.</summary>
static class CharacterChecks
{
    static byte Colour(int x, int y, int c) => (byte)(x * 37 + y * 91 + c * 53 + x * y);

    /// <summary>A real PNG, its rows written the way <paramref name="how"/> says (0 to 4), its data in two chunks.</summary>
    static byte[] Real(int width, int height, int how = 0, int extra = 0, bool cut = false)
    {
        int row = 4 * width; var raw = new MemoryStream();
        int At(int x, int y) => x < 0 || y < 0 ? 0 : Colour(x / 4, y, x % 4);
        for (int y = 0; y < height; y++)
        {
            raw.WriteByte((byte)how);
            for (int x = 0; x < row; x++)
            {
                int left = At(x - 4, y), up = At(x, y - 1), corner = x < 4 ? 0 : At(x - 4, y - 1), p = left + up - corner;
                int paeth = new[] { left, up, corner }.OrderBy(v => Math.Abs(p - v)).First();
                raw.WriteByte((byte)(At(x, y) - how switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) / 2, 4 => paeth, _ => 0 }));
            }
        }
        raw.Write(new byte[extra]);
        var packed = new MemoryStream(); using (var z = new ZLibStream(packed, CompressionLevel.Optimal, true)) z.Write(raw.ToArray());
        var data = packed.ToArray(); if (cut) data = data[..(data.Length / 2)];
        var png = new MemoryStream(); png.Write(Png((uint)width, (uint)height, 33));
        void Chunk(string name, byte[] b) { var n = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(n, b.Length); png.Write(n); png.Write(System.Text.Encoding.ASCII.GetBytes(name)); png.Write(b); png.Write(new byte[4]); }
        Chunk("IDAT", data[..(data.Length / 2)]); Chunk("tEXt", new byte[3]); Chunk("IDAT", data[(data.Length / 2)..]); Chunk("IEND", []);
        return png.ToArray();
    }

    /// <summary>The start of a PNG: enough for its size to be read.</summary>
    static byte[] Png(uint width, uint height, int length = 64)
    {
        var b = new byte[length];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(16), width); BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(20), height); b[24] = 8; b[25] = 6;
        return b;
    }

    static byte[] Pack(JsonNode? character, params (string Name, byte[] Data)[] pictures)
    {
        var m = Program.SearchManifest(); m["character"] = character;
        var files = Program.SearchFiles(); foreach (var (name, data) in pictures) files[name] = data;
        return TfBotWriter.Pack(m, files);
    }

    static readonly (string Name, byte[] Data)[] Twelve = TfBotCharacter.Parts.Select(p => (p.Key + ".png", p.Key == "hat" ? Real(7, 5) : Real(p.Value.Width, p.Value.Height))).ToArray();

    /// <summary>A whole character, one part's entry named otherwise, and its colour.</summary>
    static JsonObject Whole(string part = "body", JsonNode? entry = null, JsonNode? color = null)
    {
        var pictures = new JsonObject(); foreach (string p in TfBotCharacter.Parts.Keys) pictures[p] = p + ".png";
        if (entry != null) pictures[part] = entry;
        return new() { ["color"] = color ?? "b9A3f0", ["pictures"] = pictures };
    }

    static (string, byte[])[] But(string name, byte[] data) => Twelve.Select(p => p.Name == name ? (name, data) : p).ToArray();

    internal static void Run(Action<bool, string> check)
    {
        var plain = TfBotReader.Read(TfBotWriter.Pack(Program.SearchManifest(), Program.SearchFiles()));
        check(plain.Character == null && plain.CharacterWhy == null, "character: a bot without one has none, and nothing to say");

        var more = Whole("cape", "body.png"); more["later"] = 3;
        var f = TfBotReader.Read(Pack(more, Twelve));
        check(f.CharacterWhy == null && f.Character is { Color: 0xB9A3F0 } c && c.Pictures.Count == 13 && c.Pictures["body"] == new TfBotCharacter.Picture("body.png", 80, 60)
            && c.Pictures["hat"] == new TfBotCharacter.Picture("hat.png", 7, 5), "character: its colour, its pictures and their sizes, a part and a field not known here ignored");
        check(f.Brain.Known && f.Brain.Params.Count == plain.Brain.Params.Count && f.Id == plain.Id, "character: the same bot plays");

        var shaded = Whole("body_dark", "dark.png"); shaded["pictures"]!["card_light"] = "card.png";
        var two = TfBotReader.Read(Pack(shaded, [.. Twelve, ("dark.png", Real(80, 60, 2))]));
        check(two.Character is { } t && t.Pictures.Count == 14 && t.Pictures["body_dark"].File == "dark.png" && t.Pictures["card_light"].File == "card.png", "character: other shades of some parts, one of them another part's own picture");

        var called = Whole(); called["name_colors"] = new JsonArray("E2DEE3", "817d82");
        check(TfBotReader.Read(Pack(called, Twelve)).Character is { } named && named.NameColors.SequenceEqual([0xE2DEE3, 0x817D82]) && f.Character!.NameColors.Count == 0, "character: the colours of its name, none when the file gives none");

        // Wrong in any way: the bot is read, without its look, and the reason is given.
        void Loses(string what, string reason, JsonNode? character, params (string, byte[])[] pictures)
        {
            TfBotFile? g = null; string? refused = null;
            try { g = TfBotReader.Read(Pack(character, pictures)); } catch (Exception e) { refused = e.GetType().Name + ": " + e.Message; }   // of any kind: this check fails, the others still run
            check(g is { Character: null, Brain.Known: true } && g.CharacterWhy?.Contains(reason, StringComparison.Ordinal) == true, $"character: {what} costs the look, not the seat ({refused ?? g?.CharacterWhy ?? "nothing said"})");
        }
        Loses("null", "an object expected", null, Twelve);
        Loses("a string", "an object expected", "body.png", Twelve);
        var bare = Whole(); bare.Remove("pictures"); Loses("no pictures", "required", bare, Twelve);
        var grey = Whole(); grey.Remove("color"); Loses("no colour", "required", grey, Twelve);
        foreach (JsonNode bad in new JsonNode[] { "B9A3F", "B9A3F00", "#B9A3F", "B9A3G0", 3 }) Loses($"the colour {bad.ToJsonString()}", "RRGGBB", Whole(color: bad), Twelve);
        foreach (JsonNode bad in new JsonNode[] { "E2DEE3", new JsonArray("E2DEE"), new JsonArray(3), new JsonArray("E2DEE3", "E2DEE3", "E2DEE3", "E2DEE3") }) { var wrong = Whole(); wrong["name_colors"] = bad; Loses($"the name colours {bad.ToJsonString()}", "name_colors", wrong, Twelve); }
        foreach (string part in TfBotCharacter.Parts.Keys) { var less = Whole(); ((JsonObject)less["pictures"]!).Remove(part); Loses($"no {part}", $"{part}: missing", less, Twelve); }
        foreach (string part in TfBotCharacter.Parts.Keys) Loses($"{part} of another size", "expected", Whole(), But(part + ".png", Png(21, 20)));
        Loses("a hat too high", "expected", Whole(), But("hat.png", Png(20, 21)));
        Loses("a part's name in capitals", "a part's name", Whole("Body", "body.png"), Twelve);
        Loses("a part's name too long", "a part's name", Whole(new string('a', 33), "body.png"), Twelve);
        Loses("a picture that is not text", ".png entry expected", Whole(entry: 3), Twelve);
        Loses("a network for a picture", ".png entry expected", Whole(entry: "value.hfnn"), Twelve);
        Loses("a picture not in the file", "not listed", Whole(entry: "other.png"), Twelve);
        Loses("bytes that are not a PNG", "not a PNG", Whole(), But("body.png", new byte[64]));
        Loses("a PNG cut in its header", "not a PNG", Whole(), But("body.png", Png(80, 60)[..32]));
        // The header is right, what follows is not: the game must never be the one to find out.
        Loses("a picture without its pixels", "cannot be opened", Whole(), But("body.png", Png(80, 60, 33)));
        Loses("pixels cut short", "cannot be opened", Whole(), But("body.png", Real(80, 60, cut: true)));
        Loses("a file cut in its pixels", "is cut", Whole(), But("body.png", Real(80, 60)[..^40]));
        Loses("a row more than its size", "more than its size", Whole(), But("body.png", Real(80, 60, extra: 1)));
        Loses("a row written in an unknown way", "cannot be opened", Whole(), But("body.png", Real(80, 60, 5)));
        foreach (int at in new[] { 24, 25, 28 }) { var odd = Real(80, 60); odd[at] ^= 1; Loses($"another kind of PNG (byte {at})", "8 bits a channel", Whole(), But("body.png", odd)); }
        for (int how = 0; how <= 4; how++)
        {
            var px = TfBotCharacter.Pixels(Real(13, 9, how), "x.png"); bool same = px.Length == 4 * 13 * 9;
            for (int k = 0; same && k < px.Length; k++) same = px[k] == Colour(k / 4 % 13, k / 52, k % 4);
            check(same, $"character: rows written way {how} give their pixels back");
        }
        // A part not known here is held to the same limits.
        (string, byte[])[] With(byte[] cape) => [.. Twelve, ("cape.png", cape)];
        Loses("a picture 0 px wide", "0 x 16", Whole("cape", "cape.png"), With(Png(0, 16)));
        Loses("a picture 1,025 px wide", "1025 x 16", Whole("cape", "cape.png"), With(Png(1025, 16)));
        Loses("a picture 4 billion px high", "16 x 4294967295", Whole("cape", "cape.png"), With(Png(16, uint.MaxValue)));
        Loses("a picture one byte over 1 MiB", "larger than", Whole("cape", "cape.png"), With(Png(16, 16, TfBotCharacter.MaxPictureBytes + 1)));
        check(TfBotReader.Read(Pack(Whole("cape", "cape.png"), With(Png(1024, 1024, TfBotCharacter.MaxPictureBytes)))).Character != null, "character: a picture at both limits is read");
        check(TfBotReader.Read(Pack(Whole(), But("hat.png", Real(20, 20)))).Character != null, "character: a hat of 20 x 20 is read");

        // A shade is held to its part's size, and opened too.
        Loses("a shade of another size", "80 x 60 expected", Whole("body_dark", "cape.png"), With(Real(80, 40)));
        Loses("a hat's shade too high", "at most", Whole("hat_light", "cape.png"), With(Real(20, 21)));
        Loses("a shade that cannot be opened", "cannot be opened", Whole("card_light", "cape.png"), With(Png(60, 120, 33)));
        check(TfBotReader.Read(Pack(Whole("cape_dark", "cape.png"), With(Png(16, 16)))).Character != null, "character: the shade of a part not known here is only a part not known here");

        // The corpse: a look may do without it, but a wrong one is wrong.
        var dead = TfBotReader.Read(Pack(Whole("corpse", "cape.png"), With(Real(72, 20))));
        check(dead.Character?.Pictures["corpse"] == new TfBotCharacter.Picture("cape.png", 72, 20) && !f.Character!.Pictures.ContainsKey("corpse"), "character: its corpse, when it brings one");
        Loses("a corpse of another size", "72 x 20 expected", Whole("corpse", "cape.png"), With(Real(72, 21)));
        Loses("a corpse's shade of another size", "72 x 20 expected", Whole("corpse_dark", "cape.png"), With(Real(60, 20)));

        // Whole sheets instead of pictures.
        (string, byte[])[] pair = [("a.png", Real(320, 248)), ("m.png", Real(256, 162))];
        JsonObject Sheets(JsonNode? sheets) => new() { ["color"] = "AC82FF", ["light_color"] = "C8ADFF", ["gender"] = "male", ["sheets"] = sheets };
        JsonObject Two(string atlas = "a.png", string menu = "m.png") => new() { ["atlas"] = atlas, ["menu"] = menu };
        var sheeted = TfBotReader.Read(Pack(Sheets(new JsonArray(Two(), Two())), pair));
        check(sheeted.Character is { Color: 0xAC82FF, LightColor: 0xC8ADFF, Gender: "male", Pictures.Count: 0, Sheets.Count: 2 } sc && sc.Sheets[1] == new TfBotCharacter.Sheet("a.png", "m.png"), $"character: two shades of sheets, a lighter colour and a gender ({sheeted.CharacterWhy})");
        check(f.Character is { LightColor: null, Gender: "female", Sheets.Count: 0 }, "character: no sheet, no lighter colour given, female when nothing is said");
        Loses("no sheet", "1 to 3", Sheets(new JsonArray()), pair);
        Loses("four shades of sheets", "1 to 3", Sheets(new JsonArray(Two(), Two(), Two(), Two())), pair);
        Loses("a sheet without its menu", "required", Sheets(new JsonArray(new JsonObject { ["atlas"] = "a.png" })), pair);
        Loses("the two sheets swapped", "320 x 248 expected", Sheets(new JsonArray(Two("m.png", "a.png"))), pair);
        Loses("a menu's sheet of another size", "256 x 162 expected", Sheets(new JsonArray(Two(menu: "a.png"))), pair);
        Loses("a sheet not in the file", "not listed", Sheets(new JsonArray(Two("other.png"))), pair);
        Loses("a sheet that cannot be opened", "cannot be opened", Sheets(new JsonArray(Two())), ("a.png", Png(320, 248, 33)), pair[1]);
        var odder = Sheets(new JsonArray(Two())); odder["gender"] = "none"; Loses("an unknown gender", "male, female or other", odder, pair);
        // Drawn large, for the page of a bot.
        JsonObject Drawn(JsonNode? large) { var c = Sheets(new JsonArray(Two())); c["large"] = large; return c; }
        (string, byte[])[] drawn = [.. pair, ("l.png", Real(100, 200)), ("f.png", Real(100, 200))];
        check(TfBotReader.Read(Pack(Drawn(new JsonObject { ["card"] = "l.png", ["card_free"] = "f.png" }), drawn)).Character?.Large == ("l.png", "f.png"), "character: drawn large, chosen and not chosen yet");
        check(TfBotReader.Read(Pack(Drawn(new JsonObject { ["card"] = "l.png" }), drawn)).Character?.Large == ("l.png", null) && sheeted.Character!.Large == null, "character: drawn large once, or not at all");
        Loses("a large drawing of another size", "100 x 200 expected", Drawn(new JsonObject { ["card"] = "m.png" }), drawn);
        Loses("a large drawing not chosen alone", "required", Drawn(new JsonObject { ["card_free"] = "f.png" }), drawn);
        Loses("a large drawing not in the file", "not listed", Drawn(new JsonObject { ["card"] = "other.png" }), drawn);
        check(sheeted.Character!.BowOrigin == 2, "character: a bow is held at 2 when nothing is said");
        check(sheeted.Character!.Head == (30, 27), "character: a head is at 30, 27 when nothing is said");
        odder = Sheets(new JsonArray(Two())); odder["head"] = new JsonArray(24); Loses("a head with one number", "[x, y]", odder, pair);
        odder = Sheets(new JsonArray(Two())); odder["head"] = new JsonArray(24, 120); Loses("a head off the card", "[x, y]", odder, pair);
        odder = Sheets(new JsonArray(Two())); odder["bow_origin"] = 13; Loses("a bow held outside its frame", "0 to 12", odder, pair);
        odder = Sheets(new JsonArray(Two())); odder["bow_origin"] = "6"; Loses("a bow's place in letters", "0 to 12", odder, pair);
        odder = Sheets(new JsonArray(Two())); odder["light_color"] = "C8ADF"; Loses("a wrong lighter colour", "RRGGBB", odder, pair);
        check(TfBotCharacter.SheetParts.Count == 27 && TfBotCharacter.SheetParts.Values.All(p => p.X >= 0 && p.Y >= 0 && p.X + p.Width <= (p.Menu ? 256 : 320) && p.Y + p.Height <= (p.Menu ? 162 : 248))
            && !TfBotCharacter.SheetParts.Values.Any(p => TfBotCharacter.SheetParts.Values.Count(q => q.Menu == p.Menu && q.X < p.X + p.Width && p.X < q.X + q.Width && q.Y < p.Y + p.Height && p.Y < q.Y + q.Height) != 1), "character: the 27 pictures of the sheets are inside them, none over another");

        // DEFAULT BOT and its alt, which PEBBLE wears, compiled in the mod: whole, in three shades, no brain of their own to play.
        string at0 = AppContext.BaseDirectory; while (at0.Length > 3 && !File.Exists(Path.Combine(at0, "mod", "Core", "Pebble.tfbot"))) at0 = Path.GetDirectoryName(at0)!;
        foreach (var (file, id) in new[] { ("Default", "hyperfold.default"), ("Pebble", "hyperfold.coop") })
        {
        var pebble = TfBotReader.Read(File.ReadAllBytes(Path.Combine(at0, "mod", "Core", file + ".tfbot")));
        check(pebble is { Name: "DEFAULT", Brain.Known: false, CharacterWhy: null, Character: { } d } && d.Sheets.Count == 3 && d.NameColors.Count == 3 && pebble.Id == id, $"the look {file} is read ({pebble.CharacterWhy ?? "whole"})");
        }

        // A learning bot keeps its look from one generation to the next.
        string dir = Path.Combine(Path.GetTempPath(), "tfbot-character-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Listed all the same by the mod, with the reason in the log.
            string bots = Directory.CreateDirectory(Path.Combine(dir, "bots")).FullName, odd = Path.Combine(bots, "odd.tfbot");
            // The writer reads what it wrote: refused there, this check fails and the ones after it still run.
            try { File.WriteAllBytes(odd, Pack(Whole())); } catch (Exception) { }
            var said = new List<string>(); var listed = TF.Bots.BotFiles.Choose(new[] { odd }, null, (text, args) => said.Add(text + " " + string.Join(' ', args)));
            check(listed.Count == 1 && said.Count == 1 && said[0].Contains("without its own look") && said[0].Contains("not listed"), "character: a wrong one is told in the log, and the bot is listed");
            var m = Program.SearchManifest(); m["character"] = Whole(); m["learning"] = new JsonObject { ["mode"] = "online" };
            var files = Program.SearchFiles(); foreach (var (name, data) in Twelve) files[name] = data;
            var live = TfBotLive.Open(TfBotReader.Read(TfBotWriter.Pack(m, files)), Path.Combine(dir, "live"));
            var next = live.Save(new Dictionary<string, byte[]>(), 1);
            check(next.Lineage?.Generation == 1 && next.Character?.Pictures["body"].File == "body.png", "character: a learning bot keeps its look when it is saved");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
