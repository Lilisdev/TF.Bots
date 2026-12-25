using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Wasmtime;

namespace TfBot;

/// <summary>A module that is not a brain this host can run: the bot is not seated.</summary>
public sealed class WasmBrainException : Exception { public WasmBrainException(string why, Exception? inner = null) : base(why, inner) { } }

/// <summary>What a brain may use. <paramref name="InitWork"/> and <paramref name="CallWork"/>: WebAssembly instructions, about, for starting and for each
/// later call; <paramref name="Slowest"/>: a call that lasts longer is stopped whatever it counted.</summary>
public sealed record WasmLimits(int MemoryMiB = 64, long InitWork = 5_000_000_000, long CallWork = 200_000_000, int Slowest = 2000);

/// <summary>One brain of <c>tfbot-abi/1</c> in its sandbox. Nothing it does throws here once it is loaded: it plans, or it is over
/// (<see cref="Over"/>) for the match. One thread at a time.</summary>
public sealed class WasmBrain : IDisposable
{
    public const int MaxModule = 16 << 20, MaxLogs = 100, MaxLogLine = 200;
    const int Tick = 20;
    static readonly Lazy<Engine> shared = new(Start);
    static Timer? clock;

    readonly Module module; readonly Store store; readonly Linker linker; readonly WasmLimits limits; readonly Action<string>? log;
    readonly IReadOnlyDictionary<string, byte[]> files;
    readonly Memory memory; readonly Action<int, int> observe; readonly Func<int, int> think; readonly Func<int> plan; readonly int buffer;
    readonly byte[] view = new byte[BrainRecords.MaxViewBytes];
    readonly bool loaded; int lines;

    /// <summary>Why it no longer thinks; null while it does.</summary>
    public string? Over { get; private set; }

    static Engine Start()
    {
        // Threads and relaxed SIMD do not give the same answers everywhere.
        var engine = new Engine(new Config().WithFuelConsumption(true).WithEpochInterruption(true).WithWasmThreads(false).WithRelaxedSIMD(false, true).WithMemory64(false).WithMultiMemory(false)
            .WithCraneliftNaNCanonicalization(true).WithMaximumStackSize(256 << 10));
        clock = new Timer(_ => engine.IncrementEpoch(), null, Tick, Tick);
        return engine;
    }

    /// <summary>Loads and starts a brain. <paramref name="files"/>: the data files it may read; <paramref name="match"/>: <see cref="BrainRecords.Match"/>.</summary>
    public WasmBrain(byte[] wasm, IReadOnlyDictionary<string, byte[]> files, byte[] match, WasmLimits? limits = null, Action<string>? log = null)
    {
        this.files = files; this.limits = limits ?? new(); this.log = log;
        if (wasm.Length > MaxModule) throw new WasmBrainException($"module larger than {MaxModule} bytes");
        // Text is not a module: Wasmtime would read it.
        if (wasm.Length < 8 || !wasm.AsSpan(0, 4).SequenceEqual("\0asm"u8)) throw new WasmBrainException("not a WebAssembly module");
        var engine = shared.Value;
        try { module = Module.FromBytes(engine, "brain", wasm); }
        catch (WasmtimeException e) { throw new WasmBrainException("not a module this host runs: " + First(e), e); }
        store = new Store(engine); linker = new Linker(engine);
        try
        {
            store.SetLimits((long)this.limits.MemoryMiB << 20, 100_000, 1, 4, 1);
            linker.DefineFunction<int, int, int>("tfbot", "file_len", (name, n) => File(name, n)?.Length ?? -1);
            linker.DefineFunction<int, int, int, int, int>("tfbot", "file_read", (name, n, to, most) =>
            {
                if (File(name, n) is not { } data) return -1;
                int read = Math.Min(most, data.Length);
                return Inside(to, read) && Pay(read) && Put(to, data.AsSpan(0, read)) ? read : -1;
            });
            linker.DefineFunction<int, int>("tfbot", "log", Log);
            linker.DefineFunction<int>("tfbot", "live_len", () => -1);
            linker.DefineFunction<int, int, int>("tfbot", "live_read", (_, _) => -1);
            foreach (var i in module.Imports) if (i.ModuleName != "tfbot") throw new WasmBrainException($"it asks for {i.ModuleName}.{i.Name}: nothing but tfbot's functions is given");
            Fuel(this.limits.InitWork);
            var instance = linker.Instantiate(store, module);
            memory = instance.GetMemory("memory") ?? throw Missing("memory");
            var init = instance.GetFunction<int, int, int>("tfbot_init") ?? throw Missing("tfbot_init");
            var alloc = instance.GetFunction<int, int>("tfbot_alloc") ?? throw Missing("tfbot_alloc");
            observe = instance.GetAction<int, int>("tfbot_observe") ?? throw Missing("tfbot_observe");
            think = instance.GetFunction<int, int>("tfbot_think") ?? throw Missing("tfbot_think");
            plan = instance.GetFunction<int>("tfbot_plan") ?? throw Missing("tfbot_plan");
            int cfg = alloc(match.Length);
            if (!Put(cfg, match)) throw new WasmBrainException("tfbot_alloc gave a place outside the memory");
            int answer = init(cfg, match.Length);
            if (answer != 0) throw new WasmBrainException($"tfbot_init answered {answer}");
            buffer = alloc(view.Length);
            if (!Inside(buffer, view.Length)) throw new WasmBrainException("tfbot_alloc gave a place outside the memory");
            loaded = true;
        }
        catch (WasmtimeException e) { throw new WasmBrainException("it does not start: " + First(e), e); }
        finally { if (!loaded) Dispose(); }
    }

    static WasmBrainException Missing(string name) => new($"no export {name}, or not with the signature of tfbot-abi/1");
    static string First(Exception e) => e is TrapException t ? t.Type.ToString() : e.Message.Split('\n')[0];

    /// <summary>The view of one frame: what <paramref name="write"/> puts in the buffer it is given, and its length.</summary>
    public void Observe(Func<byte[], int> write)
    {
        if (Over != null) return;
        int n = write(view);
        Call(() => { if (Put(buffer, view.AsSpan(0, n))) observe(buffer, n); else Over = "its buffer is gone"; });
    }

    /// <summary>Lets it work; true with a new plan. A plan the format does not allow is said and left out, and the brain goes on.</summary>
    public bool Think(int steps, out BrainPlan made)
    {
        made = default; int ready = 0, at = 0;
        if (Over != null) return false;
        Call(() => { ready = think(steps); if (ready == 1) at = plan(); });
        if (Over != null || ready != 1) return false;
        if (BrainRecords.TryPlan(memory.GetSpan(0, Bytes), (uint)at, out made, out string why)) return true;
        Say("plan refused: " + why); return false;
    }

    void Call(Action what)
    {
        try { Fuel(limits.CallWork); what(); }
        catch (WasmtimeException e) { Over = First(e); }
    }

    void Fuel(long work) { store.Fuel = (ulong)work; store.SetEpochDeadline((ulong)(limits.Slowest / Tick + 1)); }

    /// <summary>What the host does for it counts as its own work.</summary>
    bool Pay(int bytes)
    {
        ulong cost = (ulong)bytes / 8 + 100, left = store.Fuel;
        store.Fuel = left > cost ? left - cost : 0;
        return left > cost;
    }

    int Bytes => (int)Math.Min(memory.GetLength(), int.MaxValue);

    /// <summary>All of it is in its memory (nothing is before the module is started).</summary>
    bool Inside(int at, int n) => memory != null && n >= 0 && (uint)at + (long)n <= Bytes;

    bool Put(int at, ReadOnlySpan<byte> bytes)
    {
        if (!Inside(at, bytes.Length)) return false;
        bytes.CopyTo(memory.GetSpan((uint)at, bytes.Length)); return true;
    }

    string? Text(int at, int n, int most)
    {
        n = Math.Min(n, most); if (!Inside(at, n)) return null;
        return string.Concat(Encoding.ASCII.GetString(memory.GetSpan((uint)at, n)).Select(c => c is >= ' ' and <= '~' ? c : '?'));
    }

    byte[]? File(int name, int n) => n <= TfBotReader.MaxEntryName && Text(name, n, TfBotReader.MaxEntryName) is { } f ? files.GetValueOrDefault(f) : null;
    void Log(int at, int n) { if (Pay(MaxLogLine) && Text(at, n, MaxLogLine) is { } line) Say(line); }
    void Say(string line) { if (lines++ < MaxLogs) log?.Invoke(line); }

    public void Dispose() { linker?.Dispose(); store?.Dispose(); module?.Dispose(); }
}
