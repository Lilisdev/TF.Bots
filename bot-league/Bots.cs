using BotRating;
using System;
using System.Collections.Generic;
using System.Linq;
using TowerFall;

namespace TF.HyperfoldBotLeague;

/// <summary>TF.BotLoader, by its public methods for other mods (BotHost, BotLooks).</summary>
static class Bots
{
    static Func<string?, PlayerInput> create = null!;
    static Action<PlayerInput?, int> setReaction = null!;
    static Func<string[][]> list = null!;
    static Func<string?, Func<int, bool>, int?> freeArcher = null!;
    internal static Func<PlayerInput?, bool> IsBot { get; private set; } = null!;
    internal static Func<PlayerInput?, float> LateShare { get; private set; } = null!;

    internal static void Bind()
    {
        if (create != null) return;
        var mod = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "TF.BotLoader");
        T Method<T>(string type, string name) where T : Delegate => (mod.GetType("TF.Bots." + type)?.GetMethod(name) ?? throw new MissingMethodException(type, name)).CreateDelegate<T>();
        IsBot = Method<Func<PlayerInput?, bool>>("BotHost", "IsBot");
        LateShare = Method<Func<PlayerInput?, float>>("BotHost", "LateShare");
        setReaction = Method<Action<PlayerInput?, int>>("BotHost", "SetReaction");
        list = Method<Func<string[][]>>("BotHost", "List");
        freeArcher = Method<Func<string?, Func<int, bool>, int?>>("BotLooks", "FreeArcherOf");
        create = Method<Func<string?, PlayerInput>>("BotHost", "Create");
        // TF.BotLoader 0.4.14 and later: the league plays without a CPU limit, as its ratings were measured.
        if (mod.GetType("TF.Bots.BotHost")?.GetMethod("SetCpu") is { } cpu) setCpu = cpu.CreateDelegate<Action<PlayerInput?, int>>();
        // TF.BotLoader 0.4.24 and later: a league match rates the bot as it is, it learns nothing from it.
        if (mod.GetType("TF.Bots.BotHost")?.GetMethod("SetLearns") is { } learns) setLearns = learns.CreateDelegate<Action<PlayerInput?, bool>>();
        if (mod.GetType("TF.Bots.BotLooks")?.GetMethod("Large") is { } drawn) large = drawn.CreateDelegate<Func<string?, bool, Monocle.Subtexture?>>();
        // TF.BotLoader 0.4.15 and later: a variant of a bot asks its own computing; the league's limit stays the upper one.
        if (mod.GetType("TF.Bots.BotHost")?.GetMethod("SetNodes") is { } nodes) setNodes = nodes.CreateDelegate<Action<PlayerInput?, int>>();
    }

    /// <summary>The bots of this device that play Versus. TF.Bots' own bots ("hyperfold.") only where no file brings one of the same name,
    /// as the lists of the game show them (user, 1/1: "in the roster I see bots in double").</summary>
    static IEnumerable<string[]> Versus()
    {
        var fit = list().Where(b => (int.Parse(b[4]) & 1) != 0).ToArray();
        var shown = Ladder.Shown(fit.Select(b => (b[0], b[1]))).ToHashSet();
        return fit.Where(b => shown.Contains(b[0]));
    }

    /// <summary>The names of the bots of this device that play Versus, by id.</summary>
    internal static Dictionary<string, string> About() => Versus().GroupBy(b => b[0]).ToDictionary(g => g.Key, g => g.First().Length > 7 ? g.First()[7] : "");
    internal static Dictionary<string, string> Authors() => Versus().GroupBy(b => b[0]).ToDictionary(g => g.Key, g => g.First().Length > 8 ? g.First()[8] : "");
    /// <summary>Its name as in the lists: with * or **, or its number.</summary>

    internal static Dictionary<string, string> Names() => Versus().GroupBy(b => b[0]).ToDictionary(g => g.Key, g => g.First()[1]);

    /// <summary>The middle of the head on each bot's card (TF.BotLoader 0.4.22).</summary>
    internal static Dictionary<string, (int X, int Y)> Heads() => Versus().Where(b => b.Length > 11).GroupBy(b => b[0]).ToDictionary(g => g.Key, g => { var at = g.First()[11].Split(','); return (int.Parse(at[0]), int.Parse(at[1])); });

    /// <summary>The CPU each bot asks, in search nodes a second, 0 for one that does not search (TF.BotLoader 0.4.24; nothing before).</summary>
    internal static Dictionary<string, int> Cpus() => Versus().Where(b => b.Length > 12).GroupBy(b => b[0]).ToDictionary(g => g.Key, g => int.Parse(g.First()[12]));

    internal static Dictionary<string, string> Versions() => Versus().GroupBy(b => b[0]).ToDictionary(g => g.Key, g => g.First()[2]);

    static Func<string?, bool, Monocle.Subtexture?>? large;
    /// <summary>The bot drawn large for its page, chosen or not yet; null: its file brings none, or TF.BotLoader is older than 0.4.26.</summary>
    internal static Monocle.Subtexture? Large(string id, bool chosen) => large?.Invoke(id, chosen);

    static Action<PlayerInput?, int>? setCpu, setNodes; static Action<PlayerInput?, bool>? setLearns;
    /// <summary>A bot as the league plays it: at a reaction time, and its own computing or a variant's (<paramref name="nodes"/>), under the league's upper limit (300K).</summary>
    internal static PlayerInput Create(string? id, int reactionMs, int? nodes = null) { var bot = create(id); setReaction(bot, reactionMs); setCpu?.Invoke(bot, 0); setNodes?.Invoke(bot, nodes ?? 0); setLearns?.Invoke(bot, false); return bot; }
    internal static int? Look(string id, int butNot) => freeArcher(id, a => a == butNot);

    /// <summary>An archer made for a bot: the player is not given it.</summary>
    internal static bool IsLook(int archer) => list().Any(b => { var seen = new HashSet<int>(); while (freeArcher(b[0], seen.Contains) is { } a && seen.Add(a)) if (a == archer) return true; return false; });
}
