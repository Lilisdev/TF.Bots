using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Monocle;

namespace TF.Bots.Core;

/// <summary>The bot's own controller icon (user, 08/12: "the bot controller icon should be a
/// dedicated icon"): a little robot head, the size of TowerFall's controller icons. Our own pixels.</summary>
internal static class BotIcon
{
    static Subtexture? icon;
    static bool failed;

    // '#' ink, 'g' grey, 'L' light, 'w' white, 'e' eye, 'r' antenna light; '.' clear.
    static readonly string[] Pixels = {
        ".......##.......",
        "......#rr#......",
        ".......##.......",
        ".......#........",
        "..############..",
        ".#LLLLLLLLLLLL#.",
        "##LwwwLLLLwwwL##",
        "#g#LweeLLLeewL#g",
        "#g#LweeLLLeewL#g",
        "##LLwwLLLLwwLL##",
        ".#LLLL####LLLL#.",
        ".#gggggggggggg#.",
        "..############..",
    };

    public static Subtexture? Get()
    {
        if (icon != null || failed) return icon;
        try { icon = Make(); }
        catch (Exception e) { failed = true; Console.WriteLine("[Hyperfold] bot icon: " + e.Message); }
        return icon;
    }

    static Subtexture Make()
    {
        int w = Pixels[0].Length, h = Pixels.Length;
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                px[y * w + x] = Pixels[y][x] switch
                {
                    '#' => new Color(24, 30, 46),
                    'g' => new Color(120, 132, 150),
                    'L' => new Color(196, 206, 220),
                    'w' => new Color(236, 242, 250),
                    'e' => new Color(60, 220, 255),
                    'r' => new Color(255, 74, 74),
                    _ => Color.Transparent,
                };
        var tex = new Texture2D(Engine.Instance.GraphicsDevice, w, h);
        tex.SetData(px);
        return new Subtexture(new Monocle.Texture(tex));
    }
}
