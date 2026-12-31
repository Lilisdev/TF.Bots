using System;
using System.Linq;
using TF.Bots.Core;

namespace BotCore.Tests;

/// <summary>When a bot is said slow on a device, on made-up times; and that every shipped search bot can be tried.</summary>
static class CostChecks
{
    /// <summary>The decisions it takes to know, 60 a second at most.</summary>
    static (bool? Slow, int After) Judge(Func<int, double> ms, int most = 2000)
    {
        var c = new BotCost(); double now = 1e6;
        for (int k = 0; k < most; k++) { double t = ms(k); now += Math.Max(t, 16.7); c.Add(t, now); if (c.Slow != null) return (c.Slow, k + 1); }
        return (c.Slow, most);
    }

    /// <summary>cost PLANS: what the trial says of each shipped search bot here, and the plans' time once the code is warm.</summary>
    internal static int Time(int plans)
    {
        foreach (var bot in AnyMap.Shipped().Where(b => b.Brain.Kind == TfBot.TfBotReader.SearchKind))
        {
            var trial = new BotTrial(AnyMap.Setup(bot)); var cost = new BotCost(); var ms = new double[plans]; int said = 0; var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int k = 0; k < plans; k++)
            {
                double from = clock.Elapsed.TotalMilliseconds; trial.Plan(); double to = clock.Elapsed.TotalMilliseconds;
                ms[k] = to - from; cost.Add(ms[k], to); if (cost.Slow != null && said == 0) said = k + 1;
            }
            var warm = ms.Skip(plans / 2).Order().ToArray();
            Console.WriteLine(FormattableString.Invariant($"cost {bot.Name}: slow {cost.Slow?.ToString() ?? "not known"} after {said} plans ({cost.Usual:0.00} ms); second half: median {warm[warm.Length / 2]:0.00} ms, 90 % {warm[warm.Length * 9 / 10]:0.00}, worst {warm[^1]:0.00}"));
        }
        return 0;
    }

    internal static void Run(Action<bool, string> check)
    {
        check(Judge(_ => 0.4) == (false, BotCost.Few), "cost: a PC is known at once");
        var here = new BotCost(); double t0 = 1e6; for (int k = 0; k < 200 && here.Slow == null; k++) { t0 += 20; here.Add(4 + k % 10, t0, 2000); }
        check(here.NodesHere > 150_000 && here.NodesHere < 250_000, $"cost: the nodes a second a device gives a bot, from the trial's plans, with room left ({here.NodesHere:0}: 2000 nodes in 8 or 9 ms, three quarters)");
        var phone = Judge(k => 4 + k % 10); check(phone.Slow == true && phone.After >= BotCost.Enough, $"cost: a phone's 4 to 13 ms are slow (after {phone.After})");
        check(Judge(k => k < 70 ? 30 - k * 0.3 : 0.4).Slow == false, "cost: a PC whose code starts slowly is not");
        check(Judge(k => k % 10 == 3 ? 60 : 0.5) == (false, BotCost.Few), "cost: nor one long decision in ten");
        check(Judge(_ => 200, 30).Slow == null, "cost: too few decisions, nothing said");
        var c = new BotCost(); for (int k = 0; k < 30; k++) c.Add(0.4, k); for (int k = 0; k < 500; k++) c.Add(50, 1000 + k * 60);
        check(c.Slow == false && c.Usual < 1, "cost: said once");
        foreach (var bot in AnyMap.Shipped().Where(b => b.Brain.Kind == TfBot.TfBotReader.SearchKind))
        {
            var trial = new BotTrial(AnyMap.Setup(bot)); var same = new BotTrial(AnyMap.Setup(bot)); int least = int.MaxValue; bool again = true;
            for (int k = 0; k < 40; k++) { int n = trial.Plan(); least = Math.Min(least, n); again &= n == same.Plan(); }
            check(least > 1000 && again, $"cost: {bot.Name} can be tried, the same plans each time ({least} scores at least)");
        }
    }
}
