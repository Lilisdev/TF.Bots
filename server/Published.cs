using System.Security.Cryptography;
using TfBot;
using TfMatch;

namespace TfBots.Server;

/// <summary>The published bots: <c>bots/ID/RELEASE.tfbot</c> and the signed <c>bots/index.json</c>. The private key signs at publication, on
/// the machine that trains; the server that answers never holds it.</summary>
public sealed class Published(string data)
{
    readonly string root = Path.Combine(data, "bots");
    public string IndexPath => Path.Combine(root, "index.json");
    public string? PathOf(string id, int release) { if (!TfBotReader.ValidId(id) || release <= 0) return null; var p = Path.Combine(root, id, release + ".tfbot"); return File.Exists(p) ? p : null; }

    /// <summary>Adds the next release of the bot in <paramref name="bytes"/>. The former ones stay.</summary>
    public BotOffer Publish(byte[] bytes, string minMod, ECDsa key)
    {
        var bot = TfBotReader.Read(bytes);
        if (!bot.Brain.Known) throw new TfMatchException("a brain this server does not know");
        if (bytes.Length > BotIndex.MaxBotBytes) throw new TfMatchException("larger than an update may be");
        string pub = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        // An index signed by another key is not silently signed again.
        var offers = File.Exists(IndexPath) ? BotIndex.Read(File.ReadAllBytes(IndexPath), pub).ToList() : [];
        string sha = Convert.ToHexStringLower(SHA256.HashData(bytes)); var had = offers.Find(o => o.Id == bot.Id);
        if (had?.Sha256 == sha) throw new TfMatchException("this very file is published already");
        var offer = new BotOffer(bot.Id, (had?.Release ?? 0) + 1, bot.Name, bot.Version, bytes.Length, sha, minMod);
        offers.RemoveAll(o => o.Id == bot.Id); offers.Add(offer);
        byte[] index = BotIndex.Sign(offers, key); BotIndex.Read(index, pub);
        Directory.CreateDirectory(Path.Combine(root, bot.Id));
        // The file first: the index never names a file that is not there.
        TfBotWriter.WriteAtomic(Path.Combine(root, bot.Id, offer.Release + ".tfbot"), bytes);
        TfBotWriter.WriteAtomic(IndexPath, index);
        return offer;
    }
}
