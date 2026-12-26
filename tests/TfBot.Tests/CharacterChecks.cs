using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using TfBot;

namespace TfBot.Tests;

/// <summary><c>character</c> (docs/tfbot.md): read when right, and never a reason to refuse the bot. The pictures are made here, header only.</summary>
static class CharacterChecks
{
    static byte[] Png(uint width, uint height, int length = 64)
    {
        var b = new byte[length];
        new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' }.CopyTo(b, 0);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(16), width); BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(20), height);
        return b;
    }

    static byte[] Pack(JsonNode? character, params (string Name, byte[] Data)[] pictures)
    {
        var m = Program.SearchManifest(); m["character"] = character;
        var files = Program.SearchFiles(); foreach (var (name, data) in pictures) files[name] = data;
        return TfBotWriter.Pack(m, files);
    }

    static JsonObject Body(string file = "body.png") => new() { ["pictures"] = new JsonObject { ["body"] = file } };

    internal static void Run(Action<bool, string> check)
    {
        var plain = TfBotReader.Read(TfBotWriter.Pack(Program.SearchManifest(), Program.SearchFiles()));
        check(plain.Character == null && plain.CharacterWhy == null, "character: a bot without one has none, and nothing to say");

        var two = new JsonObject { ["pictures"] = new JsonObject { ["body"] = "body.png", ["hat_2"] = "hat.png" }, ["later"] = 3 };
        var f = TfBotReader.Read(Pack(two, ("body.png", Png(320, 48)), ("hat.png", Png(1024, 1))));
        check(f.CharacterWhy == null && f.Character is { } c && c.Pictures.Count == 2 && c.Pictures["body"] == new TfBotCharacter.Picture("body.png", 320, 48)
            && c.Pictures["hat_2"] == new TfBotCharacter.Picture("hat.png", 1024, 1), "character: its pictures and their sizes, a part and a field not known here kept or ignored");
        check(f.Brain.Known && f.Brain.Params.Count == plain.Brain.Params.Count && f.Id == plain.Id, "character: the same bot plays");

        // Wrong in any way: the bot is read, without its look, and the reason is given.
        void Loses(string what, string reason, JsonNode? character, params (string, byte[])[] pictures)
        {
            TfBotFile? g = null; string? refused = null;
            try { g = TfBotReader.Read(Pack(character, pictures)); } catch (TfBotException e) { refused = e.Message; }
            check(g is { Character: null, Brain.Known: true } && g.CharacterWhy?.Contains(reason, StringComparison.Ordinal) == true, $"character: {what} costs the look, not the seat ({refused ?? g?.CharacterWhy ?? "nothing said"})");
        }
        var body = ("body.png", Png(16, 16));
        Loses("null", "an object expected", null, body);
        Loses("a string", "an object expected", "body.png", body);
        Loses("no pictures", "required", new JsonObject(), body);
        Loses("empty pictures", "empty", new JsonObject { ["pictures"] = new JsonObject() }, body);
        Loses("a part's name in capitals", "a part's name", new JsonObject { ["pictures"] = new JsonObject { ["Body"] = "body.png" } }, body);
        Loses("a part's name too long", "a part's name", new JsonObject { ["pictures"] = new JsonObject { [new string('a', 33)] = "body.png" } }, body);
        Loses("a picture that is not text", ".png entry expected", new JsonObject { ["pictures"] = new JsonObject { ["body"] = 3 } }, body);
        Loses("a network for a picture", ".png entry expected", Body("value.hfnn"));
        Loses("a picture not in the file", "not listed", Body("other.png"), body);
        Loses("bytes that are not a PNG", "not a PNG", Body(), ("body.png", new byte[64]));
        Loses("a PNG cut in its header", "not a PNG", Body(), ("body.png", Png(16, 16)[..32]));
        Loses("a picture 0 px wide", "0 x 16", Body(), ("body.png", Png(0, 16)));
        Loses("a picture 1,025 px wide", "1025 x 16", Body(), ("body.png", Png(1025, 16)));
        Loses("a picture 4 billion px high", "16 x 4294967295", Body(), ("body.png", Png(16, uint.MaxValue)));
        Loses("a picture one byte over 1 MiB", "larger than", Body(), ("body.png", Png(16, 16, TfBotCharacter.MaxPictureBytes + 1)));
        check(TfBotReader.Read(Pack(Body(), ("body.png", Png(1024, 1024, TfBotCharacter.MaxPictureBytes)))).Character != null, "character: a picture at both limits is read");

        // A learning bot keeps its look from one generation to the next.
        string dir = Path.Combine(Path.GetTempPath(), "tfbot-character-" + Guid.NewGuid().ToString("N"));
        try
        {
            // Listed all the same by the mod, with the reason in the log.
            string bots = Directory.CreateDirectory(Path.Combine(dir, "bots")).FullName, odd = Path.Combine(bots, "odd.tfbot"); File.WriteAllBytes(odd, Pack(Body()));
            var said = new List<string>(); var listed = TF.Bots.BotFiles.Choose(new[] { odd }, null, (text, args) => said.Add(text + " " + string.Join(' ', args)));
            check(listed.Count == 1 && said.Count == 1 && said[0].Contains("without its own look") && said[0].Contains("not listed"), "character: a wrong one is told in the log, and the bot is listed");
            var m = Program.SearchManifest(); m["character"] = Body(); m["learning"] = new JsonObject { ["mode"] = "online" };
            var files = Program.SearchFiles(); files["body.png"] = body.Item2;
            var live = TfBotLive.Open(TfBotReader.Read(TfBotWriter.Pack(m, files)), Path.Combine(dir, "live"));
            var next = live.Save(new Dictionary<string, byte[]>(), 1);
            check(next.Lineage?.Generation == 1 && next.Character?.Pictures["body"].File == "body.png", "character: a learning bot keeps its look when it is saved");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
