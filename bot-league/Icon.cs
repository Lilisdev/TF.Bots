using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Monocle;

namespace TF.HyperfoldBotLeague;

/// <summary>BOT LEAGUE's picture, drawn at the size it is shown (user, 30/12: "its resolutions is low compared to other menu icons"): the bots'
/// controller icon was 16 pixels wide, shown twice as large. Our own pixels.</summary>
static class Icon
{
    static Subtexture? icon;

    static readonly Dictionary<char, Color> colours = new()
    {
        ['.'] = Color.Transparent,
        ['r'] = new(255, 74, 74),
        ['q'] = new(168, 32, 52),
        ['p'] = new(255, 160, 150),
        ['w'] = new(240, 246, 252),
        ['L'] = new(196, 206, 220),
        ['g'] = new(136, 148, 168),
        ['d'] = new(82, 92, 114),
        ['k'] = new(20, 25, 40),
        ['n'] = new(48, 58, 82),
        ['m'] = new(70, 84, 114),
        ['c'] = new(20, 128, 190),
        ['e'] = new(72, 226, 255),
    };

    static readonly string[] Pixels =
    [
        ".....................rrrq.....................",
        "....................rwprrq....................",
        "....................rprrrq....................",
        "....................rrrrrq....................",
        "....................qrrrqq....................",
        ".....................qqqq.....................",
        "......................Ld......................",
        "......................Ld......................",
        "......................Ld......................",
        "...................LLLLLLLL...................",
        "..................gggggggggg..................",
        "...........gggggggggggggggggggggggd...........",
        ".........ggLLwwwwwgwwwwwwwwgwwwwLLggd.........",
        "........gLLLwLLLLLgLLLLLLLLgLLLLLLLLgd........",
        ".......gLLLwLLLLLLgLLLLLLLLgLLLLLgggLgd.......",
        "......gLLLwLLLLLLLgLLLLLLLLgLLLLLLLLLLgd......",
        "......gLLwLLLLLLLLggggggggggLLLLLLLLLLgd......",
        ".....gLLwLLLLLLLLLLLLLLLLLLLLLLLLLLLLLLgd.....",
        "..dddgLwLLLLLnnnnnnnnnnnnnnnnnnnnLLLLLLgdddd..",
        ".dggggLwLLLnnnkkkkkkkkkkkkkkkkkkknnLLLLgdgggd.",
        "dgggggLwLLnnkkkkkkkkkkkkkkkkkmmmmkknLLLgdggggd",
        "dgLgggLwLLnkkkkkkkkkkkkkkkkkkkkkkmkkLLLgdggggd",
        "dgLgggLwLnnkkkkkccckkkkkkkkccckkkkkknLLgdggggd",
        "dgLgcgLwLnkkkkkcwweckkkkkkcwweckkkkkkLLgdcgggd",
        "dgLecgLLLnkkkkceweeeckkkkceweeeckkkkkLLgdccggd",
        "dgLccgLLLnkkkkceeeeeckkkkceeeeeckkkkkLLgdccggd",
        "dgLccgLLLnkkkkceeeeeckkkkceeeeeckkkkkLLgdccggd",
        "dgLgcgLLLnkkkkkceeeckkkkkkceeeckkkkkkLLgdcgggd",
        "dgLgggLLLLnkkkkkccckkkkkkkkccckkkkkkLLLgdggggd",
        "dgLgggLLLLnkkkkkkkkkkkkkkkkkkkkkkkkkLLLgdggggd",
        "dgggggLLLLLnkkkkkkkkkkkkkkkkkkkkkkkLLLLgdggggd",
        ".dggggLLLLLLLnLLLLLLLLLLLLLLLLLLLLLLLLLgdgggd.",
        "..dddgLLLLLLLLLLLLLLLLLLLLLLLLLLLLLLLLLgdddd..",
        ".....ggLLLLLLLLLLLLLLLLLLLLLLLLLLLLLLLggd.....",
        ".....dgLLLdgLLLLddddddddddddddLLLLLdgLgdd.....",
        ".....dggLLgLLLLddgkkgkkgkkgkkgdLLLLgLggdd.....",
        "......dggLLLLLLdkgkkgkkgkkgkkgdLLLLLggdd......",
        "......ddgggLLLLddgkkgkkgkkgkkgdLLLgggddd......",
        ".......ddgggggggddddddddddddddggggggddd.......",
        "........dddgggggggggggggggggggggggdddd........",
        ".........dddddddddddddddddddddddddddd.........",
        "...........dddddddddddddddddddddddd...........",
        "..............................................",
        "..............................................",
    ];

    internal static Subtexture Get()
    {
        if (icon != null) return icon;
        var picture = new Texture2D(Engine.Instance.GraphicsDevice, Pixels[0].Length, Pixels.Length);
        picture.SetData(Pixels.SelectMany(row => row).Select(c => colours[c]).ToArray());
        return icon = new Subtexture(new Monocle.Texture(picture));
    }
}
