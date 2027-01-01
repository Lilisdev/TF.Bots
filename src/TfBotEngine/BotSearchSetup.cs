using System;
using System.IO;
using System.Reflection;

namespace TF.Bots.Core;

/// <summary>What a search kind plays with (Lili's Search, BotRegistry: ORACLE, its styles, a registered
/// <see cref="TF.Bots.SearchBotSpec"/>): the weights, the leaf value network with its blend,
/// and the models. <see cref="Apply"/> sets them on a search before it plans (BotInput, every
/// update; Bot.Arena's seats). <see cref="Mod"/> is what the mod has always played: the defaults,
/// the shipped network through BotParams.LeafNet (Value null), walls, blasts and the mod's special
/// arrows; applying it changes nothing (test --only nnue and the digests hold).</summary>
internal sealed class BotSearchSetup
{
    public BotParams P = BotParams.Default;
    /// <summary>The kind's own leaf network (null: BotParams.LeafNet decides, the shipped one).</summary>
    public BotValueNet? Value;
    public float ValueWeight = 1f, ValueScale = 1000f;
    public int ValueTopK = 6;
    public bool ValueIncremental;
    public bool Walls = true, Blasts = true;
    public uint Specials = ModSpecials;

    /// <summary>The special arrows the mod's search predicts (docs/bot.md, "Special arrows in the search").</summary>
    public static readonly uint ModSpecials = BotSearch.SpecialBit(ArrowKind.Drill) | BotSearch.SpecialBit(ArrowKind.Bramble)
        | BotSearch.SpecialBit(ArrowKind.Laser) | BotSearch.SpecialBit(ArrowKind.Bolt) | BotSearch.SpecialBit(ArrowKind.Feather)
        | BotSearch.SpecialBit(ArrowKind.Prism);

    /// <summary>Lili's Search with ORACLE's weights, as the mod plays it.</summary>
    public static readonly BotSearchSetup Mod = new();

    static readonly BotMacro[] WallMacros = BotMacro.WithAerial(BotMacro.Aerial.None, walls: true);

    /// <summary>A style: the mod's setup with other weights.</summary>
    public static BotSearchSetup Style(BotParams p) => new() { P = p };

    public void Apply(BotSearch s)
    {
        s.P = P;
        s.Value = Value; s.ValueWeight = ValueWeight; s.ValueScale = ValueScale; s.ValueTopK = ValueTopK; s.ValueIncremental = ValueIncremental;
        s.ModelsWalls = Walls;
        s.Macros = P.Skate >= 1f ? BotMacro.Skater(Walls) : P.Acrobat >= 1f ? BotMacro.Acrobat(Walls) : Walls ? WallMacros : BotMacro.All;
        s.ModelsBlasts = Blasts; s.ScoresBlastKills = Blasts;
        s.ModelsSpecials = Specials;
    }

    /// <summary>The BotParams fields a spec may set (the trained floats, each with its range).</summary>
    internal static readonly FieldInfo[] ParamFields = Array.FindAll(typeof(BotParams).GetFields(BindingFlags.Public | BindingFlags.Instance),
        f => f.FieldType == typeof(float) && f.GetCustomAttribute<BotParamRangeAttribute>() != null);

    /// <summary>A spec's setup: unknown weights, values out of range and networks that are not value
    /// networks throw ArgumentException.</summary>
    public static BotSearchSetup From(TF.Bots.SearchBotSpec spec)
    {
        var p = BotParams.Default.Clone();
        foreach (var (name, v) in spec.Params)
        {
            var f = Array.Find(ParamFields, x => x.Name == name) ?? throw new ArgumentException($"unknown search weight \"{name}\"");
            var r = f.GetCustomAttribute<BotParamRangeAttribute>()!;
            if (!float.IsFinite(v) || v < r.Min || v > r.Max) throw new ArgumentException($"search weight {name} {v} outside [{r.Min}, {r.Max}]");
            f.SetValue(p, v);
        }
        var setup = new BotSearchSetup { P = p };
        if (spec.ValueNet != null)
        {
            NeuralNet net;
            try { net = NeuralNet.Read(new MemoryStream(spec.ValueNet, false)); }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException) { throw new ArgumentException("value network: " + e.Message); }
            setup.Value = new BotValueNet(net);
            if (!float.IsFinite(spec.ValueWeight) || spec.ValueWeight < 0f || spec.ValueWeight > 1f) throw new ArgumentException("value network weight outside [0, 1]");
            if (!float.IsFinite(spec.ValueScale) || spec.ValueScale <= 0f) throw new ArgumentException("value network scale not positive");
            if (spec.ValueTopK < 0 || spec.ValueTopK > BotSearch.MaxCand) throw new ArgumentException($"value network top_k outside [0, {BotSearch.MaxCand}]");
            setup.ValueWeight = spec.ValueWeight; setup.ValueScale = spec.ValueScale; setup.ValueTopK = spec.ValueTopK; setup.ValueIncremental = spec.ValueIncremental;
        }
        else p.LeafNet = false;
        if (spec.Walls is bool w) setup.Walls = w;
        if (spec.Blasts is bool b) setup.Blasts = b;
        if (spec.Specials != null)
        {
            uint bits = 0;
            foreach (var name in spec.Specials)
                bits |= BotSearch.SpecialBit(SpecialKind(name) ?? throw new ArgumentException($"unknown special arrow \"{name}\""));
            setup.Specials = bits;
        }
        return setup;
    }

    /// <summary>A special arrow by its .tfbot name (lower case), null for any other.</summary>
    internal static ArrowKind? SpecialKind(string name) => name switch
    {
        "laser" => ArrowKind.Laser, "bramble" => ArrowKind.Bramble, "drill" => ArrowKind.Drill, "bolt" => ArrowKind.Bolt,
        "toy" => ArrowKind.Toy, "feather" => ArrowKind.Feather, "trigger" => ArrowKind.Trigger, "prism" => ArrowKind.Prism,
        _ => null,
    };
}
