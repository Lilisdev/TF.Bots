using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using TowerFall;

namespace TfBotsDuel;

/// <summary>TFBOTS_COUNT=1: what the two bots ask of the processor, all of it (search, network, paths, strategy), in instructions counted by the processor itself
/// (Linux x64), a second of the game at a time. With TFBOTS_PREVIEW=botsync, so that nothing is done on another thread; a bot against itself: each is half.
/// User, 1/1: a CPU measure must not count simulated frames alone.</summary>
internal static class Cost
{
    internal static readonly bool On = Environment.GetEnvironmentVariable("TFBOTS_COUNT") == "1";
    /// <summary>A counter follows the thread that opened it, and no other: one for each.</summary>
    [ThreadStatic] static int file, depth; [ThreadStatic] static bool opened; [ThreadStatic] static long from, began;
    static long second; static double ms; static int updates;
    static readonly List<long> seconds = new();

    static long Read()
    {
        if (!opened)
        {
            opened = true; file = -1; var attr = new byte[64];
            BitConverter.TryWriteBytes(attr.AsSpan(4), attr.Length); BitConverter.TryWriteBytes(attr.AsSpan(8), 1L); BitConverter.TryWriteBytes(attr.AsSpan(40), 0x60L);   // instructions, not the kernel's
            file = (int)syscall(298, attr, 0, -1, -1, 0);
            if (file < 0) Duel.Say("FAIL this machine does not count instructions");
        }
        var to = new byte[8]; return file >= 0 && read(file, to, 8) == 8 ? BitConverter.ToInt64(to) : 0;
    }

    internal static void Enter() { if (depth++ == 0) { from = Read(); began = System.Diagnostics.Stopwatch.GetTimestamp(); } }
    internal static void Leave() { if (--depth == 0) { second += Read() - from; ms += System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds; } }

    /// <summary>Only once the round has started: what is made ready before is not counted.</summary>
    internal static void Update(Level level) { if (!(level.Session.RoundLogic?.RoundStarted ?? false)) { second = 0; ms = 0; return; } if (++updates % 60 == 0) { if (second == 0) Duel.Say("FAIL a second without one instruction counted"); seconds.Add(second); second = 0; } }
    internal static void Round()
    {
        if (seconds.Count > 0) Duel.Say(FormattableString.Invariant($"cost {seconds.Count} s, {ms:0} ms, instructions {string.Join(' ', seconds)}"));
        seconds.Clear(); second = 0; ms = 0; updates = 0;
    }

    // By hand: FortRise looks for a mod's DllImport in its own folders, and does not find the system's.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate long Syscall(long number, byte[] attr, int pid, int cpu, int group, ulong flags);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] delegate nint ReadFile(int file, byte[] to, nint count);
    static readonly nint libc = NativeLibrary.Load("libc.so.6");
    static readonly Syscall syscall = Marshal.GetDelegateForFunctionPointer<Syscall>(NativeLibrary.GetExport(libc, "syscall"));
    static readonly ReadFile read = Marshal.GetDelegateForFunctionPointer<ReadFile>(NativeLibrary.GetExport(libc, "read"));
}

[HarmonyPatch]
static class CostPatch
{
    static bool Prepare() => Cost.On;
    static IEnumerable<MethodBase> TargetMethods()
    {
        yield return AccessTools.Method(AccessTools.TypeByName("TF.Bots.Core.BotInput"), "DecideButtons") ?? throw new MissingMethodException("DecideButtons");
        yield return AccessTools.Method(AccessTools.TypeByName("TF.Bots.Core.BotWork"), "Start") ?? throw new MissingMethodException("BotWork.Start");
    }
    static void Prefix() => Cost.Enter();
    static void Finalizer() => Cost.Leave();
}
[HarmonyPatch(typeof(Level), nameof(Level.Update))]
static class CostUpdatePatch { static bool Prepare() => Cost.On; static void Postfix(Level __instance) => Cost.Update(__instance); }
[HarmonyPatch(typeof(Session), nameof(Session.EndRound))]
static class CostRoundPatch { static bool Prepare() => Cost.On; [HarmonyPriority(Priority.First)] static void Prefix() => Cost.Round(); }
