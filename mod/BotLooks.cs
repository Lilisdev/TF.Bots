using System;
using System.Collections.Generic;
using System.Linq;
using FortRise;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Monocle;
using TF.Bots.Core;
using TfBot;
using TowerFall;

namespace TF.Bots;

/// <summary>A bot's own look (<c>character</c> of its <c>.tfbot</c>, docs/tfbot.md) as an archer of the game, made while the mod loads: a look that
/// arrives later is worn from the next start. It changes nothing in how the bot plays. What the file does not bring (corpse, aimer, statue,
/// sounds, victory music) is the green archer's, named in the installed game, never copied.</summary>
public static class BotLooks
{
    /// <summary>By bot, its archers: the plain one, then one for each other shade its file brings.</summary>
    static readonly Dictionary<string, int[]> archers = new(StringComparer.Ordinal);

    /// <summary>The archer (index in ArcherData.Archers) that is this bot's own look, or null. For a host mod that dresses the seats itself.</summary>
    public static int? ArcherOf(string? botId) => botId != null && archers.TryGetValue(botId, out var a) ? a[0] : null;

    /// <summary>The first of this bot's archers that nobody wears, or null: the same bot in several seats takes another shade in each.</summary>
    public static int? FreeArcherOf(string? botId, Func<int, bool> taken)
    {
        if (botId != null && archers.TryGetValue(botId, out var all)) foreach (int a in all) if (!taken(a)) return a;
        return null;
    }

    internal static bool IsLook(int archer) => archers.Values.Any(a => a.Contains(archer));

    /// <summary>One of the other shades: a player who scrolls through the archers does not meet them.</summary>
    internal static bool IsShade(int archer) => archers.Values.Any(a => Array.IndexOf(a, archer) > 0);

    /// <summary>Makes the archers. Throws when the game or FortRise refuses: the caller says so, and the bot takes a free archer.</summary>
    internal static void Make(IModRegistry r, TfBotFile bot)
    {
        if (bot.Character is not { } look || archers.ContainsKey(bot.Id)) return;
        var made = new List<int>();
        try { foreach (string shade in TfBotCharacter.Shades.Where(s => TfBotCharacter.Parts.Keys.Any(p => look.Pictures.ContainsKey(p + s))).Prepend("")) made.Add(Make(r, bot, look, shade)); }
        // What was made is kept, a shade that fails is only one less: without the plain one, the bot has no look.
        finally { if (made.Count > 0) archers[bot.Id] = made.ToArray(); }
    }

    static int Make(IModRegistry r, TfBotFile bot, TfBotCharacter look, string shade)
    {
        string Shaded(string part) => shade.Length > 0 && look.Pictures.ContainsKey(part + shade) ? part + shade : part;
        // Every picture is opened before anything is registered: FortRise asks for them later, where a failure would stop the game.
        var pixels = TfBotCharacter.Parts.Keys.ToDictionary(p => p, p => TfBotCharacter.Pixels(bot.FileBytes[look.Pictures[Shaded(p)].File], p));

        ISubtextureEntry Pic(string part, SubtextureAtlasDestination to = SubtextureAtlasDestination.Atlas)
        {
            var (px, size) = (pixels[part], look.Pictures[Shaded(part)]);
            return r.Subtextures.RegisterTexture($"{bot.Id}/{part}{shade}", () =>
            {
                // The game draws premultiplied colours.
                var colours = new Color[size.Width * size.Height];
                for (int i = 0; i < colours.Length; i++) { int a = px[4 * i + 3]; colours[i] = new Color(px[4 * i] * a / 255, px[4 * i + 1] * a / 255, px[4 * i + 2] * a / 255, a); }
                var t = new Texture2D(Engine.Instance.GraphicsDevice, size.Width, size.Height); t.SetData(colours);
                return new Subtexture(new Monocle.Texture(t));
            }, to);
        }
        ISubtextureEntry Card(string part) => Pic(part, SubtextureAtlasDestination.MenuAtlas);
        ISubtextureEntry Games(string id) => r.Subtextures.GetTexture(id, SubtextureAtlasDestination.Atlas) ?? throw new InvalidOperationException("the game has no " + id);
        ISpriteContainerEntry Part(string part, int w, int h, int ox, int oy, int y, Animation<string>[] moves, int[]? heads = null, Dictionary<string, object>? more = null)
        {
            var pic = Pic(part);
            return r.Sprites.RegisterSprite($"{bot.Id}/{part}{shade}", new SpriteConfiguration<string>
            {
                Texture = pic, RedTexture = pic, BlueTexture = pic, FrameWidth = w, FrameHeight = h, OriginX = ox, OriginY = oy, Y = y,
                Animations = moves, HeadYOrigins = heads, AdditionalData = more,
            });
        }
        ISpriteContainerEntry Head(string part) => Part(part, 10, 10, 6, 0, 8, HeadMoves);

        var hat = Pic("hat");
        var colour = new Color(look.Color >> 16 & 255, look.Color >> 8 & 255, look.Color & 255);
        return r.Archers.RegisterArcher(bot.Id + shade, new ArcherConfiguration
        {
            TopName = bot.Name, BottomName = "BOT", ColorA = colour, ColorB = Color.Lerp(colour, Color.White, .4f), LightbarColor = colour,
            Aimer = Games("aimers/green"), SFX = 0, VictoryMusic = "Green", Gender = TFGame.Genders.Female,
            CorpseSprite = r.Sprites.GetCorpseSpriteEntry<string>("Green") ?? throw new InvalidOperationException("the game has no corpse Green"),
            Hat = new HatInfo { Material = ArcherData.HatMaterials.Default, Normal = hat, Blue = hat, Red = hat },
            Sprites = new SpriteInfo
            {
                Body = Part("body", 20, 20, 13, 20, 8, BodyMoves, [19, 18, 19, 18, 19, 19, 19, 18, 18, 14, 13, 15], new() { ["SlideHead"] = "False" }),
                HeadNormal = Head("head"), HeadNoHat = Head("head_nohat"), HeadCrown = Head("head_crown"),
                Bow = Part("bow", 12, 10, 2, 5, -2, [Move("idle", 0f, true, 2), Move("drawn", .04f, false, 1, 0), Move("drawnEmpty", 0f, true, 3)], more: new() { ["DownY"] = 1 }),
            },
            Portraits = new PortraitInfo { NotJoined = Card("card_free"), Joined = Card("card"), Win = Card("win"), Lose = Card("lose") },
            Statue = new StatueInfo { Image = Games("player/statues/green"), Glow = Games("player/statues/greenGlow") },
            Gems = new GemInfo
            {
                Menu = r.Sprites.RegisterMenuSprite($"{bot.Id}/gem_menu{shade}", new SpriteConfiguration<string>
                {
                    Texture = Card("gem_menu"), FrameWidth = 20, FrameHeight = 20, OriginX = 10, OriginY = 10, Y = 60,
                    Animations = [Move("off", 0f, true, 0), Move("on", .06f, true, [1, 2, 3, 4, 5, 6, 7, 8, .. Enumerable.Repeat(1, 23)])],
                }),
                Gameplay = r.Sprites.RegisterSprite($"{bot.Id}/gem{shade}", new SpriteConfiguration<int>
                {
                    Texture = Pic("gem"), FrameWidth = 10, FrameHeight = 10, OriginX = 5, OriginY = 5,
                    Animations = [new() { ID = 0, Frames = [0, 0, 0, 1, 2, 3, 4, 5, 6, .. Enumerable.Repeat(0, 9)], Delay = .1f, Loop = true }],
                }),
            },
        }).Index;
    }

    static Animation<string> Move(string name, float delay, bool loop, params int[] frames) => new() { ID = name, Frames = frames, Delay = delay, Loop = loop };

    // The frames are those of docs/tfbot.md, the same for every bot.
    static Animation<string>[] BodyMoves =>
    [
        Move("stand", 0f, true, 0), Move("run", .06f, true, 2, 1, 2, 3), Move("ledge", 0f, true, 4), Move("jump", .06f, false, 5, 6),
        Move("fall", .06f, true, 7, 8), Move("glide", .06f, true, 7, 8), Move("dodge", .1f, true, 9, 10), Move("duck", 0f, true, 11),
        Move("slide_nohat", 0f, true, 11), Move("slide_normal", 0f, true, 11), Move("slide_crown", 0f, true, 11),
    ];

    static Animation<string>[] HeadMoves =>
    [
        .. new[] { "idle", "lookUp", "lookDown", "lookBack" }.SelectMany((name, k) => new[] { "", "Fall", "Jump" }.Select(when => Move(name + when, 0f, true, k))),
        Move("duck", 0f, true, 4),
    ];

    /// <summary>The archer a bot's seat takes before it joins, or null to leave the one it has: its own look when the option is on, in a
    /// shade nobody wears; without that, never another bot's look, left there by the bot before it.</summary>
    internal static int? Dress(string botId, bool on, int now, Func<int, bool> taken)
    {
        if (on && FreeArcherOf(botId, taken) is { } own) return own == now ? null : own;
        return Undress(now, taken);
    }

    /// <summary>The free archer a seat takes instead of a bot's look, or null when it has none on.</summary>
    internal static int? Undress(int now, Func<int, bool> taken)
    {
        if (!IsLook(now)) return null;
        for (int k = 0; k < 4; k++) if (!taken(k)) return k;   // the four archers everyone has
        return null;
    }
}

/// <summary>Versus only: Quest and Dark World are played by another bot, whatever the seat was given.</summary>
[HarmonyPatch(typeof(RollcallElement), nameof(RollcallElement.Update))]
static class BotDresses
{
    static void Prefix(int ___playerIndex, PlayerInput ___input, ArcherPortrait ___portrait, ref ArcherData.ArcherTypes ___archerType)
    {
        if (___input is not BotInput bot || BotHost.Managed || TFGame.Players[___playerIndex]) return;
        bool on = MainMenu.RollcallMode == MainMenu.RollcallModes.Versus && TfBotsMod.Instance?.GetSettings<BotSettings>()?.Looks != false;
        if (BotLooks.Dress(bot.Kind.Id, on, TFGame.Characters[___playerIndex], TFGame.CharacterTaken) is not { } archer) return;
        TFGame.Characters[___playerIndex] = archer;
        TFGame.AltSelect[___playerIndex] = ___archerType = ArcherData.ArcherTypes.Normal;
        ___portrait.SetCharacter(archer, ___archerType, 1);
    }
}

/// <summary>The arrows of the archer selection pass over the other shades: they are there for the same bot in several seats.</summary>
[HarmonyPatch(typeof(UnlockData), nameof(UnlockData.GetArcherUnlocked))]
static class BotShades
{
    static void Postfix(int archerID, ref bool __result) { if (BotLooks.IsShade(archerID)) __result = false; }
}
