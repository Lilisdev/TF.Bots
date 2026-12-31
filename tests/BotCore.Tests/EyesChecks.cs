using System;
using System.Linq;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>How late a bot sees: drawn around the time chosen, which is its average.</summary>
static class EyesChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(BotEyes.Range(0) == (0, 0) && BotEyes.Range(10) == (5, 15) && BotEyes.Range(50) == (45, 55) && BotEyes.Range(100) == (95, 105) && BotEyes.Range(3) == (0, 6), "eyes: the range of a reaction time");
        check(Enumerable.Range(0, 5000).All(f => BotEyes.Draw(0, 7, 1, f) == 0), "eyes: 0 ms is always 0");
        foreach (int ms in Enumerable.Range(1, 10).Select(k => 10 * k))
        {
            var all = Enumerable.Range(0, 4000).Select(k => BotEyes.Draw(ms, 12345, 1, k * BotEyes.Lasts)).ToArray(); var (least, most) = BotEyes.Range(ms);
            // The longest one is never reached: 20 ms stops just under 25, which is still 1 frame.
            double mean = all.Average() * 1000 / 60;
            check(Math.Abs(mean - ms) < 5, FormattableString.Invariant($"eyes: {ms} ms is within a third of a frame of what is played on average ({mean:0.0})"));
            check(all.Min() == BotEyes.Frames(least) && all.Max() == BotEyes.Frames(most - 0.01), $"eyes: {ms} ms, from {all.Min()} to {all.Max()} frames");
        }
        var one = Enumerable.Range(0, 600).Select(f => BotEyes.Draw(10, 5, 0, f)).ToArray();
        check(one.SequenceEqual(Enumerable.Range(0, 600).Select(f => BotEyes.Draw(10, 5, 0, f))), "eyes: the same match draws the same");
        check(Enumerable.Range(0, 600).All(f => one[f] == one[f - f % BotEyes.Lasts]), "eyes: a delay lasts a quarter of a second");
        check(!one.SequenceEqual(Enumerable.Range(0, 600).Select(f => BotEyes.Draw(10, 5, 1, f))) && !one.SequenceEqual(Enumerable.Range(0, 600).Select(f => BotEyes.Draw(10, 6, 0, f))), "eyes: another seat or another match draws others");
        check(Enumerable.Range(0, 3000).All(f => BotEyes.DrawHalf(50, 9, 1, f) == BotEyes.Frames(BotEyes.DrawMs(50, 9, 1, f) / 2) && BotEyes.DrawHalf(50, 9, 1, f) <= BotEyes.Draw(50, 9, 1, f))
            && Enumerable.Range(0, 3000).All(f => BotEyes.DrawHalf(50, 9, 1, f) is 1 or 2) && Enumerable.Range(0, 3000).All(f => BotEyes.DrawHalf(10, 9, 1, f) == 0) && BotEyes.DrawHalf(0, 9, 1, 5) == 0,
            "eyes: everything but another player's dash and shots is seen half as late (50 ms: 1 or 2 frames; 10 ms: at once)");
        check(BotEyes.Draw(BotEyes.MaxMs, 1, 1, 1) <= BotEyes.MaxFrames, "eyes: the longest delay is still written down");
    }
}
