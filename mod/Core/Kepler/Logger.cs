// KEPLER, by ebe1kenobi. Ported from https://github.com/ebe1kenobi/tf-mod-fortrise-ai-kepler @ 2b7a304 (VSCode/Core/Logger.cs).
// Its author published it without a licence: this file is not covered by this repository's MIT licence.
using System.Diagnostics;

namespace TF.Bots.Core.Kepler;

/// <summary>His log: the calls stay where he wrote them and are left out of the build, arguments included (define KEPLER_LOG to read them).</summary>
internal static class Logger
{
    public static bool Verbose => false;
    [Conditional("KEPLER_LOG")] public static void Info(string message) => System.Console.WriteLine("[TF.Bots] " + message);
    [Conditional("KEPLER_LOG")] public static void Detail(string message) => System.Console.WriteLine("[TF.Bots] " + message);
}

/// <summary>The port's: how long the frame KEPLER decides for lasts, in 60ths of a second. Upstream reads Engine.TimeMult, one decision an
/// update; here several updates may make one frame (240 a second). Written and read on the game's thread only.</summary>
internal static class KeplerStep
{
    public static float Mult = 1f;
}
