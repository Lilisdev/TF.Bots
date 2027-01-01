using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Monocle;

namespace TF.HyperfoldBotLeague;

/// <summary>BOT LEAGUE's picture, drawn at the size it is shown (user, 30/12: "its resolutions is low compared to other menu icons"): the bots'
/// controller icon was 16 pixels wide, shown twice as large. Our own pixels. Since 31/12 (« i wanted you to change the actual icon, not make misc
/// changes »): a robot archer drawing its bow, no longer the robot head. Since 1/1 (« Bot league icon is has npt enough pixels compared to other icons... try to use sale dimension »):
/// drawn again on a grid 60 pixels high, as large as VERSUS's arrows, with details of one pixel, still shown at scale 1. Dithered shadows and two plain square eyes since 1/1 (« les yeux on dirait qu'ils coulent »).</summary>
static class Icon
{
    static Subtexture? icon;

    static readonly Dictionary<char, Color> colours = new()
    {
        ['.'] = Color.Transparent,
        ['A'] = new(156, 72, 12),
        ['B'] = new(196, 24, 12),
        ['C'] = new(180, 24, 12),
        ['D'] = new(156, 24, 0),
        ['E'] = new(144, 24, 0),
        ['F'] = new(96, 96, 96),
        ['G'] = new(84, 84, 84),
        ['H'] = new(72, 72, 72),
        ['I'] = new(60, 72, 72),
        ['K'] = new(12, 12, 24),
        ['L'] = new(12, 12, 12),
        ['M'] = new(72, 0, 0),
        ['N'] = new(0, 0, 0),
        ['a'] = new(252, 252, 252),
        ['b'] = new(240, 240, 240),
        ['c'] = new(240, 228, 228),
        ['d'] = new(228, 228, 228),
        ['e'] = new(228, 216, 216),
        ['f'] = new(216, 216, 216),
        ['g'] = new(204, 204, 204),
        ['h'] = new(204, 192, 192),
        ['i'] = new(192, 192, 192),
        ['j'] = new(5, 240, 252),
        ['k'] = new(252, 168, 60),
        ['l'] = new(180, 180, 180),
        ['m'] = new(226, 139, 50),
        ['n'] = new(205, 120, 48),
        ['o'] = new(168, 168, 168),
        ['p'] = new(142, 142, 142),
        ['q'] = new(120, 120, 120),
        ['r'] = new(240, 96, 24),
        ['s'] = new(240, 96, 12),
        ['t'] = new(240, 84, 60),
        ['u'] = new(240, 84, 12),
        ['v'] = new(168, 84, 24),
        ['w'] = new(108, 108, 120),
        ['x'] = new(108, 108, 108),
        ['y'] = new(240, 57, 36),
        ['z'] = new(184, 36, 12),
    };

    static readonly string[] Pixels =
    [
        "...........NNNN.........................................",
        "..........NttyyN........................................",
        ".........NaaayyN........................................",
        ".........NyyyyCN........................................",
        ".........NyyyCCN........................................",
        ".........NNCCCNN........................................",
        "...........NNNN.........................................",
        ".............xpN...................NNNN.................",
        ".............NpNN..................NtkmN................",
        ".............NpoNNN................NutuN................",
        "............NxqNooNNNNN...........NNNuyN................",
        "..........NNNNNNNfiiioioqN........NaNzsAN...............",
        ".........NNgdgdbfbfiiioioqq.......aNDDAsAN..............",
        "........Nfbdaaaaifiiiiioioqq......aNNDDyrAN.............",
        ".......NfifiaaaiiiiiiioipqqqN........NNEAsAN............",
        "......NfiiiaaaiiiiiiiiipipqqqN..a.....NDEtkrN...........",
        "......diiidadiiiiiiioipqoiLqqN.........NzzykNN..........",
        ".....NdiiiidiiiiiiiiiiKLLLLLqqNa.......NCzzykN..........",
        ".....NiiiiiiiiiiiiiLKKKKKKLLLpa.........NCtkrsN.........",
        "....NiiiiiiiiiiLLLKKKKKKLKKLLaN.........NCCtsyN.........",
        "....NiNNNNiiiiLLLajjKKKajjKLapN..........NCCzsNN........",
        "....NNdldiNiiLLLLjjjKKKjjjKaLLN..........NCzszuN........",
        "...NpFpdoiiNiLLLLjjjKKKjjjKaLLN..........NzzAEzN........",
        "...NqqqoioiNiLLLLLKKLLKLLKaLLpN...........NEEEDN........",
        "...NqqqqoioNoiLLLLKKLLLLLaLLqpN...........NEEENN........",
        "...NqqqqqpiNioLLLLKKLLLLafopqqN...........NzEEN.........",
        "...NqqqqFqoNoioLLLLipidaaqpqqN............NuzEN.........",
        "....NxqFHFqNqoipipipqopaqqqNN............NuzuN...NbN....",
        ".....NxHFqNNqqoqlqNxxxaNNNNN.............NuuzN...NodNN..",
        "......NNNNNxqqNNdodNNaNyyByNN....NNNNNNNNNNNNNNNNNgpioNN",
        "......NNNNNNNNfioiiiNNNNMMMnnNnnNnmmAmAAnnnnnnnvnNoqoqqN",
        "...NNoNcddddNoipioNNNnnnnnAAANNNNNNNNNNNNNNNNNNNNNqqqNN.",
        "..NopNiiiioiNioioiiiNNNBBCBNNNNoNNoioffNoNNfffN..qqNN...",
        ".NqpqNioioioNpipipNNNNBBCBNHHFqpNoioioNoiNNiiiN..NN.....",
        ".NFqFNoioipiNxpipipiNaNNNNNHFqFqNipipiNqpNNNNNN.........",
        ".NHFHNipioqoNxqoxoxNNaalGGNHHFHFNoqoqoNoiNioioN.........",
        ".NHHHNoqoqqqqNxxxNNxxxaHGGNNHHHHNqqqqqqNNNNNNNN.........",
        "..NNHNqqqqNNNNNNNNxoxpoaGGN.NNNNNqqqqqqNNNNoio..........",
        "....NNNNNNNNIHHHoxpipiiiaN......NNNNNNNNNENiiN..........",
        "..........NIHHHNipipiliopa..............NzENNN..........",
        "...........NNxFqpioioiiiN..............NNuzEEN..........",
        "............NNNNNoiiiNNNN..............NuzEEN...........",
        "............NxxxNNNNNxxGN..a..........NNzuzEN...........",
        "...........NNxxxxxxxxxxNN...a.........NzuzEN............",
        "..........NlNNNxxxxwwxxNN....a.......NNuzEEN............",
        "..........NlgpFNxxxxxxNxqq...........NuzEEN.............",
        "........NNolpxxNNNNNNNNqxqN...a.....NszEEN..............",
        "........NllplpxN...NNHHFqxqN...a...NsADEN...............",
        "......NNNlplpxN......HHHFqxNNN....NszEEN................",
        ".....NdgNNNpxN........HHHFNieN...NNAENN.................",
        "....NfflgdpNN.........NNNNiogoN.NNDEN...................",
        "....NglllpxxN.........NNxpooooN.NNDN....................",
        "....NlllpopxN.........xxpopopopN.NN.....................",
        "...NlllplpxxN.........xxxpopopxN........................",
        "..NNNNNNpxxN..........NxxxpNNNNNN.......................",
        ".NbfbflNNNxN..........NxxxNqqpbfiN......................",
        ".NobfloqGGNN..........NNNNqqqqpipiN.....................",
        "NqqiqoqqGGGN..........IIIGqxqqqoqoN.....................",
        "NqqqqqqGGGGN..........IIIIGqxqqqqqN.....................",
        "NNNNNNNNNNNN..........NNNNNNNNNNNNN.....................",
    ];

    internal static Subtexture Get()
    {
        if (icon != null) return icon;
        var picture = new Texture2D(Engine.Instance.GraphicsDevice, Pixels[0].Length, Pixels.Length);
        picture.SetData(Pixels.SelectMany(row => row).Select(c => colours[c]).ToArray());
        return icon = new Subtexture(new Monocle.Texture(picture));
    }
}
