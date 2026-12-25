using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Wacs.Core;
using Wacs.Core.Runtime;
using Wacs.Core.Runtime.Types;
using Wacs.Core.Text;
using Wacs.Core.Types;
using Wacs.Transpiler.AOT;

// The same two pieces of work as .NET code and as WebAssembly on each runtime. Every runtime must give .NET's results bit for bit,
// or nothing is timed. Rounds alternate between the runtimes, so that a busy machine weighs on all of them alike.
const int Bodies = 48, Steps = 60, Net = 65536, In = 1024, Out = 12288;
int rounds = args.Length > 0 ? int.Parse(args[0]) : 200;
var wat = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("kernels.wat")!).ReadToEnd();

// Made-up data, fixed draw: a level of 32 x 24 tiles and a network of SYNAPSE's size (343-128-128-12).
var start = new byte[8 * 65536]; var rng = new Random(1);
for (int y = 0; y < 24; y++) for (int x = 0; x < 32; x++) start[y * 32 + x] = (byte)(y == 23 || y % 5 == 4 && x % 9 < 5 || x is 0 or 31 && y < 20 ? 1 : 0);
var f = MemoryMarshal.Cast<byte, float>(start.AsSpan());
for (int i = 0; i < 343; i++) f[In / 4 + i] = rng.NextSingle() * 2 - 1;
int count = 343 * 128 + 128 + 128 * 128 + 128 + 128 * 12 + 12;
for (int i = 0; i < count; i++) f[Net / 4 + i] = (rng.NextSingle() * 2 - 1) * 0.2f;

var engines = new List<Engine>();
void Try(string name, Func<Engine> make)
{
    var sw = Stopwatch.StartNew();
    try { var e = make() with { Name = name }; e.Network(); e.Search(Bodies, Steps); e = e with { Ready = sw.Elapsed.TotalMilliseconds }; engines.Add(e); }
    catch (Exception e) { Console.WriteLine($"{name}: does not run: {(e.InnerException ?? e).GetType().Name}: {(e.InnerException ?? e).Message}"); }
}
Try(".NET", () => { var m = (byte[])start.Clone(); return new("", () => Native.Network(m), (b, s) => Native.Search(m, b, s), (at, n) => m.AsSpan(at, n).ToArray()); });
Try("Wasmtime 51.0.2", () =>
{
    var engine = new Wasmtime.Engine(); var store = new Wasmtime.Store(engine); var module = Wasmtime.Module.FromText(engine, "kernels", wat);
    var inst = new Wasmtime.Linker(engine).Instantiate(store, module); var mem = inst.GetMemory("memory")!; start.CopyTo(mem.GetSpan(0, start.Length));
    return new("", inst.GetAction("network")!, inst.GetFunction<int, int, int>("search")!, (at, n) => mem.GetSpan(at, n).ToArray());
});
Engine Wacs(bool fast)
{
    var rt = new WasmRuntime();
    if (fast) { rt.UseSwitchRuntime = true; rt.ExecContext.Attributes.UseSwitchSuperInstructions = true; }
    var inst = rt.InstantiateModule(TextModuleParser.ParseWat(wat)); rt.RegisterModule("k", inst);
    rt.TryGetExportedFunction(("k", "network"), out var net); rt.TryGetExportedFunction(("k", "search"), out var search);
    var mem = rt.RuntimeStore[inst.MemAddrs[default(MemIdx)]]; start.CopyTo(mem.Data.AsSpan());
    var a = rt.CreateInvokerAction(net); var b = rt.CreateInvokerFunc<Value, Value, Value>(search);
    return new("", () => a(), (x, y) => b(x, y).Data.Int32, (at, n) => mem.Data.AsSpan(at, n).ToArray());
}
Try("WACS 0.18.1, interpreter", () => Wacs(false));
Try("WACS 0.18.1, fast interpreter", () => Wacs(true));
Try("WACS 0.18.1, translated to .NET", () =>
{
    var rt = new WasmRuntime(); var inst = rt.InstantiateModule(TextModuleParser.ParseWat(wat));
    var made = new ModuleTranspiler("Kernels", new TranspilerOptions()).Transpile(inst, rt, "Kernels");
    var type = made.ModuleClass!; var o = Activator.CreateInstance(type)!;
    if (args.Contains("--api")) foreach (var m in type.GetMembers(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)) Console.WriteLine("  " + m);
    var ctx = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Select(x => x.GetValue(o)).First(v => v?.GetType().GetField("Memories") != null || v?.GetType().GetProperty("Memories") != null)!;
    var mem = (MemoryInstance)((System.Collections.IList)(ctx.GetType().GetField("Memories")?.GetValue(ctx) ?? ctx.GetType().GetProperty("Memories")!.GetValue(ctx))!)[0]!; start.CopyTo(mem.Data.AsSpan());
    return new("", type.GetMethod("network")!.CreateDelegate<Action>(o), type.GetMethod("search")!.CreateDelegate<Func<int, int, int>>(o), (at, n) => mem.Data.AsSpan(at, n).ToArray());
});

var native = engines[0]; var logits = native.Read(Out, 48); int walked = native.Search(Bodies, Steps);
Console.WriteLine($"search gives {walked}; network's first output {MemoryMarshal.Read<float>(logits)}");
foreach (var e in engines.ToArray())
{
    e.Network();
    if (e.Search(Bodies, Steps) != walked || !e.Read(Out, 48).AsSpan().SequenceEqual(logits)) { Console.WriteLine($"{e.Name}: OTHER RESULTS than .NET, not timed"); engines.Remove(e); }
}
var times = engines.Select(_ => (net: new List<double>(), search: new List<double>())).ToArray();
for (int r = -60; r < rounds; r++)   // the first rounds let .NET compile fully
    for (int k = 0; k < engines.Count; k++)
    {
        long a = Stopwatch.GetTimestamp(); engines[k].Network(); long b = Stopwatch.GetTimestamp(); engines[k].Search(Bodies, Steps); long c = Stopwatch.GetTimestamp();
        if (r == -30) Thread.Sleep(20);
        if (r >= 0) { times[k].net.Add((b - a) * 1000.0 / Stopwatch.Frequency); times[k].search.Add((c - b) * 1000.0 / Stopwatch.Frequency); }
    }
static double Median(List<double> l) { l.Sort(); return l[l.Count / 2]; }
double n0 = Median(times[0].net), s0 = Median(times[0].search);
Console.WriteLine($"{rounds} rounds; medians in ms, times .NET's; 'ready' is loading, compiling and the first call of each, once");
for (int k = 0; k < engines.Count; k++)
    Console.WriteLine($"{engines[k].Name,-34} network {Median(times[k].net),8:0.0000} ({Median(times[k].net) / n0,6:0.0}x)   search {Median(times[k].search),8:0.0000} ({Median(times[k].search) / s0,6:0.0}x)   ready {engines[k].Ready,7:0}");
return engines.Count == 5 ? 0 : 1;

record Engine(string Name, Action Network, Func<int, int, int> Search, Func<int, int, byte[]> Read, double Ready = 0);

static class Native
{
    public static void Network(byte[] m)
    {
        var f = MemoryMarshal.Cast<byte, float>(m.AsSpan());
        Layer(f, 1024, 343, 4096, 128, 65536, false); Layer(f, 4096, 128, 8192, 128, 241664, false); Layer(f, 8192, 128, 12288, 12, 307712, true);
    }

    static void Layer(Span<float> f, int input, int nin, int output, int nout, int weights, bool last)
    {
        int w = weights / 4; var x = f.Slice(input / 4, nin); var bias = f.Slice(w + nin * nout, nout);
        for (int j = 0; j < nout; j++, w += nin)
        {
            float z = 0f; var row = f.Slice(w, nin);
            for (int i = 0; i < row.Length; i++) z += row[i] * x[i];
            z += bias[j];
            if (!last) { z = MathF.Max(-3f, MathF.Min(3f, z)); float q = z * z; z = z * (27f + q) / (27f + 9f * q); }
            f[output / 4 + j] = z;
        }
    }

    static bool Solid(byte[] m, int x, int y) => m[(y + 24000) % 240 / 10 * 32 + (x + 32000) % 320 / 10] != 0;

    public static int Search(byte[] m, int bodies, int steps)
    {
        uint r = 12345; int sum = 0;
        for (int n = 0; n < bodies; n++)
        {
            r = r * 1103515245 + 12345; int x = (int)((r >> 8) % 320), y = (int)((r >> 16) % 240), dir = (int)(r >> 28 & 2) - 1, vy = 0;
            for (int t = 0; t < steps; t++)
            {
                if (Solid(m, x + dir * 5, y)) dir = -dir; else x += dir;
                if (Solid(m, x, y + 8))
                {
                    vy = 0; r = r * 1103515245 + 12345;
                    if ((r >> 16 & 15) < 2) { vy = -4; y -= 2; }
                }
                else
                {
                    if ((t & 1) != 0 && vy < 3) vy++;
                    for (int k = 0; k < (vy > 0 ? vy : -vy) && !Solid(m, x, y + (vy > 0 ? 8 : -8)); k++) y += vy > 0 ? 1 : -1;
                }
            }
            sum = sum * 31 ^ x * 1000 + y;
        }
        return sum;
    }
}
