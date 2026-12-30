using System;
using System.Linq;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>How late a bot sees: drawn around the time chosen, which is its average.</summary>
static class EyesChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(BotEyes.Range(0) == (0, 0) && BotEyes.Range(25) == (0, 50) && BotEyes.Range(50) == (25, 75) && BotEyes.Range(200) == (175, 225) && BotEyes.Range(10) == (0, 20), "eyes: the range of a reaction time");
        check(Enumerable.Range(0, 5000).All(f => BotEyes.Draw(0, 7, 1, f) == 0), "eyes: 0 ms is always 0");
        foreach (int ms in new[] { 25, 50, 75, 100, 200 })
        {
            var all = Enumerable.Range(0, 4000).Select(k => BotEyes.Draw(ms, 12345, 1, k * BotEyes.Lasts)).ToArray(); var (least, most) = BotEyes.Range(ms);
            double mean = all.Average() * 1000 / 60;
            check(Math.Abs(mean - ms) < 1.5, FormattableString.Invariant($"eyes: {ms} ms is the average of what is drawn ({mean:0.0})"));
            check(all.Min() == BotEyes.Frames(least) && all.Max() <= BotEyes.Frames(most) && all.Distinct().Count() >= 3, $"eyes: {ms} ms, from {all.Min()} to {all.Max()} frames");
        }
        var one = Enumerable.Range(0, 600).Select(f => BotEyes.Draw(100, 5, 0, f)).ToArray();
        check(one.SequenceEqual(Enumerable.Range(0, 600).Select(f => BotEyes.Draw(100, 5, 0, f))), "eyes: the same match draws the same");
        check(Enumerable.Range(0, 600).All(f => one[f] == one[f - f % BotEyes.Lasts]), "eyes: a delay lasts a quarter of a second");
        check(!one.SequenceEqual(Enumerable.Range(0, 600).Select(f => BotEyes.Draw(100, 5, 1, f))) && !one.SequenceEqual(Enumerable.Range(0, 600).Select(f => BotEyes.Draw(100, 6, 0, f))), "eyes: another seat or another match draws others");
        check(BotEyes.Draw(BotEyes.MaxMs, 1, 1, 1) <= BotEyes.MaxFrames, "eyes: the longest delay is still written down");
    }
}
