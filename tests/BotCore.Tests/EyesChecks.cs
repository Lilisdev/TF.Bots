using System;
using System.Linq;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>How late a bot sees, in game frames: another player's dash and shots that many frames, the rest half of it.</summary>
static class EyesChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(Enumerable.Range(0, 7).Select(BotEyes.Ms).SequenceEqual(new[] { 0, 17, 33, 50, 67, 83, 100 }) && Enumerable.Range(0, 33).All(f => BotEyes.Frames(BotEyes.Ms(f)) == f), "eyes: frames written as milliseconds and back");
        check(BotEyes.Draw(0) == 0 && BotEyes.Draw(10) == 1 && BotEyes.Draw(50) == 3 && BotEyes.Draw(100) == 6 && BotEyes.Draw(-5) == 0, "eyes: the frames of a reaction time, nothing drawn");
        check(Enumerable.Range(0, 600).All(f => BotEyes.DrawHalf(BotEyes.Ms(4), f) == 2 && BotEyes.DrawHalf(BotEyes.Ms(1), f) == (f & 1) && BotEyes.DrawHalf(0, f) == 0)
            && Enumerable.Range(0, 600).Select(f => BotEyes.DrawHalf(50, f)).Average() == 1.5 && Enumerable.Range(0, 600).All(f => BotEyes.DrawHalf(50, f) is 1 or 2),
            "eyes: everything but another player's dash and shots half as late; an odd half, one frame shorter and one longer in turn");
        check(BotEyes.Draw(BotEyes.MaxMs) <= BotEyes.MaxFrames, "eyes: the longest delay is still written down");
    }
}
