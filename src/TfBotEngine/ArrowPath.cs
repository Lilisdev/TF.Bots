using System;
#if !HF_ARENA
using Microsoft.Xna.Framework;
#endif

namespace TF.Bots.Core;

/// <summary>Step 1 of the bot (docs/bot.md): where a flying arrow will be over the next frames.
/// Same motion as the game's arrow at 60 steps per second: straight while its shooting counter runs
/// (4 px/frame), then gravity (+0.2 down to 5.5, horizontal drag 0.03); screen wrap; stops at the
/// first solid. Seeking, drills and special arrows are not modelled yet.</summary>
internal static partial class ArrowPath
{
    internal const int Horizon = 30;

    static Vector2 Wrap(Vector2 p)
    {
        if (p.X >= 320f) p.X -= 320f; else if (p.X < 0f) p.X += 320f;
        if (p.Y >= 240f) p.Y -= 240f; else if (p.Y < 0f) p.Y += 240f;
        return p;
    }

    /// <summary>Wrap-aware distance (the arena is a torus).</summary>
    internal static float Distance(Vector2 a, Vector2 b)
    {
        float dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
        dx = Math.Min(dx, 320f - dx); dy = Math.Min(dy, 240f - dy);
        return (float)Math.Sqrt(dx * dx + dy * dy);
    }
}
