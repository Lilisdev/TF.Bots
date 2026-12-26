using System;
using System.Runtime.InteropServices;

namespace BotCore.Tests;

/// <summary>What this thread asked of the processor, counted by it (Linux's perf events): on a shared machine the instructions of a plan
/// hardly change with what the neighbours do, its milliseconds double. Not a time: an instruction that waits for memory counts as one.</summary>
internal sealed class Counter
{
    readonly int file;
    internal Counter(bool cycles)
    {
        file = -1;
        if (!OperatingSystem.IsLinux() || RuntimeInformation.ProcessArchitecture != Architecture.X64) return;
        var attr = new byte[64];
        BitConverter.TryWriteBytes(attr.AsSpan(4), attr.Length);        // type 0: the processor's own counters
        BitConverter.TryWriteBytes(attr.AsSpan(8), cycles ? 0L : 1L);
        BitConverter.TryWriteBytes(attr.AsSpan(40), 0x60L);             // not the kernel's
        file = (int)syscall(298, attr, 0, -1, -1, 0);
    }
    internal bool Works => file >= 0;
    /// <summary>Since it was made; 0 where the machine does not count.</summary>
    internal long Read() { var to = new byte[8]; return file >= 0 && read(file, to, 8) == 8 ? BitConverter.ToInt64(to) : 0; }

    [DllImport("libc", SetLastError = true)] static extern long syscall(long number, byte[] attr, int pid, int cpu, int group, ulong flags);
    [DllImport("libc")] static extern nint read(int file, byte[] to, nint count);
}
