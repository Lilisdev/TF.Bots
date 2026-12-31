using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Monocle;

namespace TF.HyperfoldBotLeague;

/// <summary>BOT LEAGUE's picture, drawn at the size it is shown (user, 30/12: "its resolutions is low compared to other menu icons"): the bots'
/// controller icon was 16 pixels wide, shown twice as large. Our own pixels. Since 31/12 (« i wanted you to change the actual icon, not make misc
/// changes »): a robot archer drawing its bow, no longer the robot head.</summary>
static class Icon
{
    static Subtexture? icon;

    static readonly Dictionary<char, Color> colours = new()
    {
        ['.'] = Color.Transparent,
        ['a'] = new(12, 12, 12),
        ['b'] = new(36, 12, 36),
        ['c'] = new(204, 204, 228),
        ['d'] = new(204, 204, 204),
        ['e'] = new(156, 156, 180),
        ['f'] = new(36, 12, 12),
        ['g'] = new(132, 156, 180),
        ['h'] = new(180, 84, 12),
        ['i'] = new(204, 108, 36),
        ['j'] = new(204, 84, 12),
        ['k'] = new(228, 132, 36),
        ['l'] = new(60, 12, 36),
        ['m'] = new(204, 84, 36),
        ['n'] = new(204, 228, 228),
        ['o'] = new(132, 132, 156),
        ['p'] = new(132, 156, 156),
        ['q'] = new(180, 180, 204),
        ['r'] = new(180, 204, 204),
        ['s'] = new(228, 108, 36),
        ['t'] = new(108, 108, 156),
        ['u'] = new(108, 132, 156),
        ['v'] = new(12, 228, 252),
        ['w'] = new(252, 252, 228),
        ['x'] = new(156, 180, 204),
        ['y'] = new(156, 180, 180),
        ['z'] = new(252, 228, 204),
        ['A'] = new(204, 180, 180),
        ['B'] = new(204, 204, 180),
        ['C'] = new(204, 180, 156),
        ['D'] = new(204, 156, 156),
        ['E'] = new(60, 60, 84),
        ['F'] = new(36, 36, 60),
        ['G'] = new(108, 108, 132),
        ['H'] = new(84, 84, 108),
        ['I'] = new(60, 60, 60),
        ['J'] = new(156, 12, 12),
        ['K'] = new(132, 12, 12),
        ['L'] = new(204, 108, 12),
        ['M'] = new(204, 36, 36),
        ['N'] = new(252, 228, 132),
        ['O'] = new(228, 36, 36),
        ['P'] = new(12, 12, 36),
        ['Q'] = new(252, 228, 36),
        ['R'] = new(252, 228, 12),
        ['S'] = new(228, 60, 36),
        ['T'] = new(108, 60, 36),
        ['U'] = new(108, 36, 36),
        ['V'] = new(84, 36, 36),
        ['W'] = new(252, 60, 60),
        ['X'] = new(12, 36, 60),
        ['Y'] = new(252, 204, 36),
        ['Z'] = new(252, 204, 12),
    };

    static readonly string[] Pixels =
    [
        "..............................................",
        "..............................................",
        "..............................................",
        "...............aaa............................",
        "..............aaaaa.........bbb...............",
        "..............accda.........aaa...............",
        "..............aaeea.........aaafa.............",
        "..............aagaa.........ahiiaa............",
        "...............aaaaaaaaa....aaajkaa...........",
        ".............aaaaaaaaaaaaa.laaaamiaa..........",
        "...........aaaaacccnnddddaab..aaajkaa.........",
        "...........aaopqqqqqrrddraa.....ajsaaa........",
        "...........aopooqqaaaaaaaaa.....aaiika........",
        "...........aatuoqaaaaaavvaa......aaiiaa.......",
        "...........aauuuqaavvaavvaa......aaiiaa.......",
        "...........aatuuqqaavaaaaaa.......aaika.......",
        "...........aaattqqaaaaaaraa.......ahjkaafa....",
        "............aatuqqrrrdrqqaa.......ahhiaaaaa...",
        ".........aaaaaaaaaaaqqqqqaaaaaaaaaaaaaaawwaa..",
        "........aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaawwwaa.",
        "........aaqdddoxcyeaazzwwwwwwwwwwwwwwwaABAAaa.",
        "........aeeeyyoxxyeaaCDCCaEEEEEEFFaaaaaaCAaa..",
        "........aaGGGGHHGGGaaaaaaaaaaaaaaaaamaaaaaa...",
        "........aaaaaaaaaaaaatIgGaaaaaaa..aamiaaaa....",
        ".........aaaaaaaaaaaeeeqqaa.......aamia.......",
        "..........aaJKKaaGGeeeeqqaa.......aaiLa.......",
        "........aaaMMKKaaGeeNNNNqaa......aaaLaa.......",
        ".......aaOOOKKKaabbPPQfRaaa......ajLLa........",
        ".....aaaaSSOKKKaaTTURRfQVaa.....aajjaa........",
        "..aaaaaWSSSKKKKaaFFXRQYZFaaa...fajjjaa........",
        ".aaaaaSSSJKKKKKaaFFFFFFFFaaa..aahjjaa.........",
        ".aaOOOOOOJJKKKaaacxFFFFFuqraaaaahhaa..........",
        ".aaOOSOMKKKKJJaaqcxaaaaaueddaahhhaa...........",
        ".aaOOSJJJJKKKaaqqrgaaaaaaeeeahhaaa............",
        ".aaOaaaaJJJJKaaeyyaaa..aaGGeaaaaa.............",
        ".aaaaaaaaJKKaaaFFFaa....aaaFaaa...............",
        ".aaaa..aaaaaaqqqaaa.....aaaoqqa...............",
        ".........aaaaqqqqaa......aaoqaaaa.............",
        "..........aaaeeoaa.......aaGgoaaa.............",
        ".........aaedddoaa.......aaGeeddaa............",
        ".........aaeeeeGaa.......aaGogggaa............",
        ".........aaaaaaaaa.......aaaaaaaaa............",
        ".........aaaaaaaaa.......aaaaaaaaa............",
        "..............................................",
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
