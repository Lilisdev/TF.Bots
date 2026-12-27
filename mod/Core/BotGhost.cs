using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>The buttons of a dead archer come back as a ghost (Return As Ghosts, a variant): to the nearest enemy, round the walls,
/// a dash when it is close with nothing in between. The same for every bot: no brain knows how to fly.</summary>
internal static class BotGhost
{
    const int W = BotWorld.W, H = BotWorld.H;
    /// <summary>A dash goes about 45 px.</summary>
    const float Dash = 45f;
    [ThreadStatic] static int[]? far, line;

    public static Vector2 Toward(BotWorld w, Vector2 from, Vector2 to, out bool dash)
    {
        var straight = new Vector2(BotWorld.Delta(to.X - from.X, BotWorld.Width), BotWorld.Delta(to.Y - from.Y, BotWorld.Height));
        float d = straight.Length(); dash = false;
        if (d < 0.01f) return Vector2.Zero;
        if (Clear(w, from, straight, d)) { dash = d < Dash; return straight / d; }
        // Tiles from the enemy: the first step of the shortest way (no corner is cut).
        far ??= new int[W * H]; line ??= new int[W * H]; Array.Fill(far, int.MaxValue);
        int goal = Cell(to), here = Cell(from), first = 0, last = 0;
        far[goal] = 0; line[last++] = goal;
        while (first < last && far[here] == int.MaxValue)
        {
            int c = line[first++];
            for (int k = 0; k < 4; k++)
            {
                int n = Next(c, k);
                if (far[n] != int.MaxValue || w.SolidTile(n % W, n / W) && n != here) continue;
                far[n] = far[c] + 1; line[last++] = n;
            }
        }
        if (far[here] == int.MaxValue) return straight / d;   // shut in: against the wall, on the right side
        int to2 = here;
        for (int k = 0; k < 4; k++) if (far[Next(here, k)] < far[to2]) to2 = Next(here, k);
        var step = new Vector2(BotWorld.Delta(to2 % W * 10f + 5f - from.X, BotWorld.Width), BotWorld.Delta(to2 / W * 10f + 5f - from.Y, BotWorld.Height));
        float l = step.Length();
        return l > 0f ? step / l : Vector2.Zero;
    }

    static int Cell(Vector2 p) => Math.Clamp((int)(p.Y / 10f), 0, H - 1) * W + Math.Clamp((int)(p.X / 10f), 0, W - 1);
    static int Next(int c, int way)
    {
        int x = c % W, y = c / W;
        return way switch { 0 => y * W + (x + 1) % W, 1 => y * W + (x + W - 1) % W, 2 => (y + 1) % H * W + x, _ => (y + H - 1) % H * W + x };
    }
    static bool Clear(BotWorld w, Vector2 from, Vector2 way, float d)
    {
        for (float at = 5f; at < d; at += 5f)
        {
            var p = from + way * (at / d);
            if (w.SolidBox(p.X - 4f, p.Y - 4f, p.X + 4f, p.Y + 4f)) return false;
        }
        return true;
    }
}
