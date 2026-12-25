using System;
using System.Linq;
using System.Reflection;
using TF.Bots.Core;
using TfBot;

/// <summary>Every weight of the search may be set by a bot's file, in the same range: the strategies' seven were refused until
/// 25/12, so no bot could choose them.</summary>
internal static class WeightChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var mod = typeof(BotParams).GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Select(f => (f.Name, Range: f.GetCustomAttribute<BotParamRangeAttribute>())).Where(f => f.Range != null)
            .Select(f => (f.Name, f.Range!.Min, f.Range.Max)).OrderBy(f => f.Name, StringComparer.Ordinal).ToList();
        var file = TfBotReader.SearchParams.OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        var apart = mod.Except(file).Concat(file.Except(mod)).Select(p => p.Name).Distinct().ToList();
        check(mod.Count > 40 && apart.Count == 0, $"weights: the {mod.Count} of the search are those a .tfbot may set {string.Join(", ", apart)}");
    }
}
