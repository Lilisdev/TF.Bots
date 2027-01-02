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
/// arrives later is worn from the next start. It changes nothing in how the bot plays. What the file does not bring (statue,
/// sounds, victory music, and the corpse when it has none) is the green archer's, named in the installed game, never copied.</summary>
public static class BotLooks
{
    /// <summary>By bot, its archers: the plain one, then one for each other shade its file brings.</summary>
    static readonly Dictionary<string, int[]> archers = new(StringComparer.Ordinal);

    /// <summary>By archer made here, the colour its name is written in, when its file gives one.</summary>
    static readonly Dictionary<int, Color> names = new();

    /// <summary>DEFAULT BOT, the archer of the bots that have none of their own (user, 2/1: NOVA, KEPLER, JIMMY). PEBBLE wears its alt, in Versus as in Quest and Dark World.</summary>
    internal const string Default = "hyperfold.default", Pebble = "lili.pebble";

    /// <summary>The archers this bot wears: its own, or DEFAULT BOT's. Empty: nothing could be made.</summary>
    static int[] WornBy(string botId) => archers.TryGetValue(botId, out var own) || botId == Pebble && archers.TryGetValue(CoopBrain.Id, out own) || archers.TryGetValue(Default, out own) ? own : [];

    /// <summary>The archer (index in ArcherData.Archers) this bot wears first, its own or DEFAULT BOT, or null. For a host mod that dresses the seats itself.</summary>
    public static int? ArcherOf(string? botId) => botId != null && WornBy(botId) is [var first, ..] ? first : null;

    /// <summary>By archer, what makes two bots look alike in a level: their colour and the grey. DEFAULT BOT and its alt (user, 2/1).</summary>
    static readonly Dictionary<int, string> alike = new();

    /// <summary>The first of this bot's archers that nobody wears, or null: the same bot in several seats (PEBBLE in Quest and Dark World) takes another shade in each,
    /// and so do two bots that look alike. A bot without a look of its own wears DEFAULT BOT.</summary>
    public static int? FreeArcherOf(string? botId, Func<int, bool> taken)
    {
        if (botId == null) return null;
        int? free = null;
        foreach (int a in WornBy(botId))
        {
            if (taken(a)) continue;
            if (!alike.Any(o => o.Key != a && o.Value == alike[a] && taken(o.Key))) return a;
            free ??= a;
        }
        return free;
    }

    /// <summary>By bot, its large drawings (docs/tfbot.md, <c>large</c>): chosen, and not chosen yet.</summary>
    static readonly Dictionary<string, (Lazy<Subtexture> Card, Lazy<Subtexture>? Free)> larges = new(StringComparer.Ordinal);

    /// <summary>The bot drawn large, 100 x 200, chosen or not chosen yet, or null: its file brings none. For a mod that shows a page of the bot.</summary>
    public static Subtexture? Large(string? botId, bool chosen) => botId != null && larges.TryGetValue(botId, out var l) ? (chosen ? l.Card : l.Free)?.Value : null;

    internal static bool IsLook(int archer) => archers.Values.Any(a => a.Contains(archer));


    /// <summary>Makes the archers. Throws when the game or FortRise refuses: the caller says so, and the bot wears DEFAULT BOT.</summary>
    internal static void Make(IModRegistry r, TfBotFile bot)
    {
        if (bot.Character is not { } look || archers.ContainsKey(bot.Id)) return;
        if (look.Large is { } large)
        {
            Lazy<Subtexture> One(string file) { var t = Open(bot, file, TfBotCharacter.LargeWidth, TfBotCharacter.LargeHeight); return new(() => new Subtexture(t.Value)); }
            larges[bot.Id] = (One(large.Card), large.Free is { } free ? One(free) : null);
        }
        var made = new List<int>();
        try
        {
            for (int i = 0; i < look.Sheets.Count; i++)
            {
                int archer = MakeFromSheets(r, bot, look, i);
                made.Add(archer); alike[archer] = look.Color + "/" + i;
                if (i < look.NameColors.Count) names[archer] = Rgb(look.NameColors[i]);
            }
            if (look.Sheets.Count == 0) foreach (string shade in TfBotCharacter.Shades.Where(s => TfBotCharacter.Parts.Keys.Any(p => look.Pictures.ContainsKey(p + s))).Prepend(""))
            {
                int archer = Make(r, bot, look, shade), at = shade.Length == 0 ? 0 : 1 + TfBotCharacter.Shades.ToList().IndexOf(shade);
                made.Add(archer); alike[archer] = look.Color + "/" + at;
                if (at < look.NameColors.Count) names[archer] = Rgb(look.NameColors[at]);
            }
        }
        // What was made is kept, a shade that fails is only one less: without the plain one, the bot has no look.
        finally { if (made.Count > 0) archers[bot.Id] = made.ToArray(); }
    }

    static Lazy<Monocle.Texture> Open(TfBotFile bot, string file, int width, int height)
    {
        var px = TfBotCharacter.Pixels(bot.FileBytes[file], file);
        return new(() =>
        {
            var colours = new Color[width * height];   // the game draws premultiplied colours
            for (int i = 0; i < colours.Length; i++) { int a = px[4 * i + 3]; colours[i] = new Color(px[4 * i] * a / 255, px[4 * i + 1] * a / 255, px[4 * i + 2] * a / 255, a); }
            var t = new Texture2D(Engine.Instance.GraphicsDevice, width, height); t.SetData(colours);
            return new Monocle.Texture(t);
        });
    }

    /// <summary>An archer whose pictures are all on two sheets, laid out as an ArcherLoader archer's (docs/tfbot.md): team colours, statue, aimer
    /// and rolling with, without a hat and crowned are its own too. The animations are the same for every one.</summary>
    static int MakeFromSheets(IModRegistry r, TfBotFile bot, TfBotCharacter look, int which)
    {
        string shade = which == 0 ? "" : TfBotCharacter.Shades[which - 1];
        var atlas = Open(bot, look.Sheets[which].Atlas, TfBotCharacter.SheetWidth, TfBotCharacter.SheetHeight);
        var menu = Open(bot, look.Sheets[which].Menu, TfBotCharacter.MenuWidth, TfBotCharacter.MenuHeight);
        ISubtextureEntry Pic(string part)
        {
            var p = TfBotCharacter.SheetParts[part]; var sheet = p.Menu ? menu : atlas;
            return r.Subtextures.RegisterTexture($"{bot.Id}/{part}{shade}", () => new Subtexture(sheet.Value, p.X, p.Y, p.Width, p.Height), p.Menu ? SubtextureAtlasDestination.MenuAtlas : SubtextureAtlasDestination.Atlas);
        }
        ISpriteContainerEntry Part(string part, bool teams, int w, int h, int ox, int oy, int y, Animation<string>[] moves, int[]? heads = null, Dictionary<string, object>? more = null)
        {
            var pic = Pic(part);
            return r.Sprites.RegisterSprite($"{bot.Id}/{part}{shade}", new SpriteConfiguration<string>
            {
                Texture = pic, RedTexture = teams ? Pic(part + "_red") : pic, BlueTexture = teams ? Pic(part + "_blue") : pic, FrameWidth = w, FrameHeight = h, OriginX = ox, OriginY = oy, Y = y,
                Animations = moves, HeadYOrigins = heads, AdditionalData = more,
            });
        }
        ISpriteContainerEntry Head(string part, bool teams) => Part(part, teams, 10, 10, 7, 0, 6, SheetHeadMoves);
        var colour = Rgb(look.Color);
        return r.Archers.RegisterArcher(bot.Id + shade, new ArcherConfiguration
        {
            TopName = bot.Name, BottomName = "BOT", ColorA = colour, ColorB = look.LightColor is { } light ? Rgb(light) : Color.Lerp(colour, Color.White, .4f), LightbarColor = colour,
            Aimer = Pic("aimer"), SFX = 0, VictoryMusic = "Green", Gender = look.Gender switch { "male" => TFGame.Genders.Male, "other" => TFGame.Genders.Other, _ => TFGame.Genders.Female },
            Breathing = new ArcherData.BreathingInfo { Interval = 120, Offset = new Vector2(10, -6), DuckingOffset = new Vector2(10, 0) },
            CorpseSprite = r.Sprites.RegisterCorpseSprite($"{bot.Id}/corpse{shade}", new SpriteConfiguration<string>
            {
                Texture = Pic("corpse"), RedTeam = Pic("corpse_red"), BlueTeam = Pic("corpse_blue"), Flash = Pic("corpse_flash"), FrameWidth = 12, FrameHeight = 20, Animations = CorpseMoves,
            }),
            Hat = new HatInfo { Material = ArcherData.HatMaterials.Default, Normal = Pic("hat"), Blue = Pic("hat_blue"), Red = Pic("hat_red") },
            Sprites = new SpriteInfo
            {
                Body = Part("body", true, 12, 20, 8, 20, 8, SheetBodyMoves, [19, 20, 18, 19, 19, 19, 18, 18, 18, 18, 15, 15, .. new int[36]], new() { ["SlideHead"] = "False" }),
                HeadNormal = Head("head", true), HeadNoHat = Head("head_nohat", false), HeadCrown = Head("head_crown", false),
                Bow = Part("bow", true, 12, 10, look.BowOrigin, 5, -2, [Move("idle", 0f, true, 2), Move("drawn", .04f, false, 1, 0), Move("drawnEmpty", 0f, true, 4)], more: new() { ["DownY"] = 1 }),
            },
            Portraits = new PortraitInfo { NotJoined = Pic("card_free"), Joined = Pic("card"), Win = Pic("win"), Lose = Pic("lose") },
            Statue = new StatueInfo { Image = Pic("statue"), Glow = Pic("statue_glow") },
            Gems = new GemInfo
            {
                Menu = r.Sprites.RegisterMenuSprite($"{bot.Id}/gem_menu{shade}", new SpriteConfiguration<string>
                {
                    Texture = Pic("gem_menu"), FrameWidth = 20, FrameHeight = 20, OriginX = 10, OriginY = 10, Y = 60,
                    Animations = [Move("off", 0f, true, 0), Move("on", .06f, true, [1, 2, 3, 4, 5, 6, 7, 8, 9, .. Enumerable.Repeat(1, 23)])],
                }),
                Gameplay = r.Sprites.RegisterSprite($"{bot.Id}/gem{shade}", new SpriteConfiguration<int>
                {
                    Texture = Pic("gem"), FrameWidth = 10, FrameHeight = 10, OriginX = 5, OriginY = 5,
                    Animations = [new() { ID = 0, Frames = [0, 0, 0, 1, 2, 3, 4, 5, 6, .. Enumerable.Repeat(0, 9)], Delay = .1f, Loop = true }],
                }),
            },
        }).Index;
    }

    static Animation<string>[] CorpseMoves => [Move("ground", 0f, true, 0), Move("fall", 0f, true, 1), Move("pinned", 0f, true, 2), Move("slouched", 0f, true, 3), Move("flying", 0f, true, 4), Move("ledge", 0f, true, 5)];

    static Animation<string>[] SheetBodyMoves =>
    [
        Move("stand", 0f, true, 0), Move("run", .06f, true, 2, 1, 1, 1, 2), Move("jump", .06f, false, 4, 5, 6), Move("fall", .06f, true, 7, 8), Move("glide", .06f, true, 7, 8),
        Move("ledge", 0f, true, 3), Move("dodge", 0f, true, 9), Move("duck", 0f, true, 10), Move("slide_nohat", .05f, true, 24, 25, 26, 27, 28, 29, 30, 31),
        Move("slide_normal", .05f, true, 12, 13, 14, 15, 16, 17, 18, 19), Move("slide_crown", .05f, true, 36, 37, 38, 39, 40, 41, 42, 43),
    ];

    static Animation<string>[] SheetHeadMoves =>
    [
        .. new[] { "idle", "lookUp", "lookDown", "lookBack" }.SelectMany((name, k) => new[] { Move(name, 0f, true, k), Move(name + "Fall", .08f, true, 6 + k, 12 + k), Move(name + "Jump", 0f, true, 18 + k) }),
        Move("duck", 0f, true, 4),
    ];

    static Color Rgb(int c) => new(c >> 16 & 255, c >> 8 & 255, c & 255);

    /// <summary>The game writes a name in the archer's own two colours, which are also those of its arrows, shield and frame. They are
    /// changed only while a name is drawn, and put back by <see cref="Named"/>.</summary>
    internal static (Color A, Color B)? Naming(int archer, bool a, bool b)
    {
        if (!names.TryGetValue(archer, out var c) || archer >= ArcherData.Archers.Length) return null;
        var d = ArcherData.Archers[archer]; var kept = (d.ColorA, d.ColorB);
        if (a) d.ColorA = c;
        if (b) d.ColorB = c;
        return kept;
    }

    internal static void Named(int archer, (Color A, Color B)? kept)
    {
        if (kept is { } k) (ArcherData.Archers[archer].ColorA, ArcherData.Archers[archer].ColorB) = k;
    }

    static int Make(IModRegistry r, TfBotFile bot, TfBotCharacter look, string shade)
    {
        string Shaded(string part) => shade.Length > 0 && look.Pictures.ContainsKey(part + shade) ? part + shade : part;
        // Every picture is opened before anything is registered: FortRise asks for them later, where a failure would stop the game.
        var pixels = TfBotCharacter.Parts.Keys.ToDictionary(p => p, p => TfBotCharacter.Pixels(bot.FileBytes[look.Pictures[Shaded(p)].File], p));

        bool corpse = look.Pictures.ContainsKey("corpse");
        if (corpse) pixels["corpse"] = TfBotCharacter.Pixels(bot.FileBytes[look.Pictures[Shaded("corpse")].File], "corpse");

        ISubtextureEntry Pic(string part, SubtextureAtlasDestination to = SubtextureAtlasDestination.Atlas, bool white = false)
        {
            var (px, size) = (pixels[part], look.Pictures[Shaded(part)]);
            return r.Subtextures.RegisterTexture($"{bot.Id}/{part}{(white ? "_flash" : "")}{shade}", () =>
            {
                // The game draws premultiplied colours.
                var colours = new Color[size.Width * size.Height];
                for (int i = 0; i < colours.Length; i++) { int a = px[4 * i + 3]; colours[i] = white ? new Color(a, a, a, a) : new Color(px[4 * i] * a / 255, px[4 * i + 1] * a / 255, px[4 * i + 2] * a / 255, a); }
                var t = new Texture2D(Engine.Instance.GraphicsDevice, size.Width, size.Height); t.SetData(colours);
                return new Subtexture(new Monocle.Texture(t));
            }, to);
        }
        ISubtextureEntry Card(string part) => Pic(part, SubtextureAtlasDestination.MenuAtlas);
        // The arrow shown while aiming, in the bot's two colours: the game's own ones come in nine colours only.
        ISubtextureEntry Aimer(Color dark, Color light) => r.Subtextures.RegisterTexture($"{bot.Id}/aimer{shade}", () =>
        {
            int w = AimerRows[0].Length, h = AimerRows.Length;
            var t = new Texture2D(Engine.Instance.GraphicsDevice, w, h);
            t.SetData(AimerRows.SelectMany(row => row).Select(c => c switch { '#' => dark, 'o' => light, _ => Color.Transparent }).ToArray());
            return new Subtexture(new Monocle.Texture(t));
        }, SubtextureAtlasDestination.Atlas);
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
        var colour = Rgb(look.Color); var light = look.LightColor is { } given ? Rgb(given) : Color.Lerp(colour, Color.White, .4f);
        return r.Archers.RegisterArcher(bot.Id + shade, new ArcherConfiguration
        {
            TopName = bot.Name, BottomName = "BOT", ColorA = colour, ColorB = light, LightbarColor = colour,
            Aimer = Aimer(colour, light), SFX = 0, VictoryMusic = "Green", Gender = look.Gender switch { "male" => TFGame.Genders.Male, "other" => TFGame.Genders.Other, _ => TFGame.Genders.Female },
            CorpseSprite = corpse ? r.Sprites.RegisterCorpseSprite($"{bot.Id}/corpse{shade}", new SpriteConfiguration<string>
            {
                Texture = Pic("corpse"), Flash = Pic("corpse", white: true), FrameWidth = 12, FrameHeight = 20,
                Animations = CorpseMoves,
            }) : r.Sprites.GetCorpseSpriteEntry<string>("Green") ?? throw new InvalidOperationException("the game has no corpse Green"),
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

    /// <summary>30 x 10, pointing right, as the game's aimers: # the bot's colour, o its lighter one.</summary>
    static readonly string[] AimerRows =
    [
        "..............................",
        "......................##......",
        "......................#o##....",
        ".........oo....oo...oo#ooo##..",
        "##..##..#oo####oo###oo#ooooo##",
        "##..##..#oo####oo###oo#ooooo##",
        ".........oo....oo...oo#ooo##..",
        "......................#o##....",
        "......................##......",
        "..............................",
    ];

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
    internal static int? Dress(string botId, bool on, int now, Func<int, bool> taken, Func<int, bool> shown)
    {
        if (on && FreeArcherOf(botId, taken) is { } own) return own == now ? null : own;
        return Undress(now, shown);
    }

    /// <summary>The archer on another seat's card, chosen or only shown there: an empty seat does not show it a second time.</summary>
    internal static Func<int, bool> ShownBeside(int seat) => archer => Enumerable.Range(0, TFGame.Characters.Length).Any(i => i != seat && TFGame.Characters[i] == archer);

    /// <summary>The game's archer a seat takes instead of a bot's look, one no other seat shows, or null when it has no look on.</summary>
    internal static int? Undress(int now, Func<int, bool> shown)
    {
        if (!IsLook(now)) return null;
        for (int k = 0; k < 4; k++) if (!shown(k)) return k;   // the four archers everyone has: three other seats leave one
        return null;
    }
}

/// <summary>In Quest and Dark World every bot seat is PEBBLE, whatever it was given: it wears the alt of DEFAULT BOT.</summary>
[HarmonyPatch(typeof(RollcallElement), nameof(RollcallElement.Update))]
static class BotDresses
{
    static void Prefix(int ___playerIndex, PlayerInput ___input, ArcherPortrait ___portrait, ref ArcherData.ArcherTypes ___archerType)
    {
        if (___input is not BotInput bot || BotHost.Managed || TFGame.Players[___playerIndex]) return;
        bool coop = MainMenu.RollcallMode is MainMenu.RollcallModes.Quest or MainMenu.RollcallModes.DarkWorld;
        bool on = (coop || MainMenu.RollcallMode == MainMenu.RollcallModes.Versus) && TfBotsMod.Instance?.GetSettings<BotSettings>()?.Looks != false;
        if (BotLooks.Dress(coop ? CoopBrain.Id : bot.Kind.Id, on, TFGame.Characters[___playerIndex], TFGame.CharacterTaken, BotLooks.ShownBeside(___playerIndex)) is not { } archer) return;
        TFGame.Characters[___playerIndex] = archer;
        TFGame.AltSelect[___playerIndex] = ___archerType = ArcherData.ArcherTypes.Normal;
        ___portrait.SetCharacter(archer, ___archerType, 1);
    }
}

/// <summary>The arrows of the archer selection pass over the bots' looks: a person cannot take one (user, 1/1: « non selectable archer »).</summary>
[HarmonyPatch(typeof(UnlockData), nameof(UnlockData.GetArcherUnlocked))]
static class BotsOnly
{
    static void Postfix(int archerID, ref bool __result) { if (BotLooks.IsLook(archerID)) __result = false; }
}

/// <summary>The bot's name under its portrait. Once it has joined, the name is in ColorB and the frame in ColorA; before, the name is in ColorA.</summary>
[HarmonyPatch(typeof(ArcherPortrait), nameof(ArcherPortrait.Render))]
static class BotPortraitNames
{
    static void Prefix(ArcherPortrait __instance, bool ___joined, out (Color A, Color B)? __state) => __state = BotLooks.Naming(__instance.CharacterIndex, !___joined, ___joined);
    static void Postfix(ArcherPortrait __instance, (Color A, Color B)? __state) => BotLooks.Named(__instance.CharacterIndex, __state);
}

/// <summary>P2, P3 or P4 above the bot when a round starts.</summary>
[HarmonyPatch(typeof(PlayerIndicator), nameof(PlayerIndicator.Render))]
static class BotIndicatorNames
{
    // Before a host mod that draws the name itself instead of the game.
    [HarmonyPriority(Priority.First + 100)]
    static void Prefix(int ___characterIndex, out (Color A, Color B)? __state) => __state = BotLooks.Naming(___characterIndex, true, true);
    static void Postfix(int ___characterIndex, (Color A, Color B)? __state) => BotLooks.Named(___characterIndex, __state);
}

/// <summary>BOT under the portrait, where a player's seat says its controller.</summary>
[HarmonyPatch(typeof(RollcallElement), nameof(RollcallElement.Render))]
static class BotSeatNames
{
    static void Prefix(ArcherPortrait ___portrait, StateMachine ___state, out (int Archer, (Color A, Color B)? Kept) __state)
    {
        int archer = ___portrait.CharacterIndex; bool joined = ___state.State == 1;
        __state = (archer, BotLooks.Naming(archer, !joined, joined));
    }
    static void Postfix((int Archer, (Color A, Color B)? Kept) __state) => BotLooks.Named(__state.Archer, __state.Kept);
}

/// <summary>P2, P3 or P4 beside the scores: the texts are made during the update, in ColorA, and nothing else reads it there.</summary>
[HarmonyPatch(typeof(VersusRoundResults), nameof(VersusRoundResults.Update))]
static class BotScoreNames
{
    static void Prefix(out (Color A, Color B)?[] __state)
    {
        __state = new (Color A, Color B)?[TFGame.Players.Length];
        for (int i = 0; i < __state.Length; i++) if (TFGame.Players[i]) __state[i] = BotLooks.Naming(TFGame.Characters[i], true, false);
    }
    // Backwards: an archer in two seats is put back as the first one found it.
    static void Postfix((Color A, Color B)?[] __state) { for (int i = __state.Length - 1; i >= 0; i--) BotLooks.Named(TFGame.Characters[i], __state[i]); }
}
