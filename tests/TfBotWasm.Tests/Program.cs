using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using TfBot;
using Wasmtime;

// Brains written here as WebAssembly text: one that plays, and those that must not harm the game.
int checks = 0, failures = 0;
void Check(bool ok, string what) { checks++; if (!ok) failures++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }

const string Imports = """
  (import "tfbot" "file_len" (func $file_len (param i32 i32) (result i32)))
  (import "tfbot" "file_read" (func $file_read (param i32 i32 i32 i32) (result i32)))
  (import "tfbot" "log" (func $log (param i32 i32)))
""";
// The parts of a brain, each replaceable. The plan is at 256, its first frame after the view's; the view's place at 0, a file's name at 16.
byte[] Brain(string think = "(call $walk) (i32.const 1)", string init = "(i32.const 0)", string plan = "(i32.const 256)", string observe = "(i32.store (i32.const 0) (local.get 0))", string memory = "(memory (export \"memory\") 2)", string more = "", string imports = Imports, string alloc = "(global.get $top) (global.set $top (i32.add (global.get $top) (local.get 0)))")
    => Module.ConvertText($$"""
(module {{imports}} {{memory}} (global $top (mut i32) (i32.const 1024)) (data (i32.const 16) "data.bin")
  (func $walk (local $v i32) (local $gap f32)
    ;; Toward the other archer: the view's first archer is this one.
    (local.set $v (i32.load (i32.const 0)))
    (local.set $gap (f32.sub (f32.load (i32.add (local.get $v) (i32.const 120))) (f32.load (i32.add (local.get $v) (i32.const 56)))))
    (i32.store (i32.const 256) (i32.const 1))
    (i32.store (i32.const 260) (i32.add (i32.load (i32.add (local.get $v) (i32.const 4))) (i32.const 1)))
    (i32.store (i32.const 264) (i32.const 2)) (i32.store (i32.const 268) (i32.const 0)) (i32.store (i32.const 272) (i32.const 0))
    (i64.store (i32.const 276) (i64.const 0)) (i64.store (i32.const 284) (i64.const 0))
    (i32.store8 (i32.const 276) (select (i32.const 1) (i32.const -1) (f32.gt (local.get $gap) (f32.const 0))))
    (i32.store8 (i32.const 284) (i32.load8_u (i32.const 276))))
  {{more}}
  (func (export "tfbot_alloc") (param i32) (result i32) {{alloc}})
  (func (export "tfbot_init") (param i32 i32) (result i32) {{init}})
  (func (export "tfbot_observe") (param i32 i32) {{observe}})
  (func (export "tfbot_think") (param i32) (result i32) {{think}})
  (func (export "tfbot_plan") (result i32) {{plan}}))
""");

var match = BrainRecords.Match(0, 0, 3, 60, 7, [0, 1, -1, -1]);
var files = new Dictionary<string, byte[]> { ["data.bin"] = [5, 6, 7, 8], ["big.bin"] = new byte[1 << 20] };
var said = new List<string>();
WasmBrain Load(byte[] wasm, WasmLimits? limits = null) { said.Clear(); return new WasmBrain(wasm, files, match, limits, said.Add); }
void See(WasmBrain b, int frame, float me, float other) => b.Observe(to => BrainRecords.View(to, new BrainMoment(frame, 0, BrainRound.Playing),
    [new BrainArcher(0, 0, me, 100, 0, 0, BrainState.Normal, 1, 0, 0, null), new BrainArcher(1, 1, other, 100, 0, 0, BrainState.Normal, 1, 0, 0, null)], default, default, default));
void Refused(string what, Func<WasmBrain> load, string reason)
{
    var t = Stopwatch.StartNew();
    try { load().Dispose(); Check(false, $"not seated: {what} (it was)"); }
    catch (WasmBrainException e) { Check(e.Message.Contains(reason) && t.ElapsedMilliseconds < 20000, $"not seated: {what} ({e.Message}; {t.ElapsedMilliseconds} ms)"); }
    catch (Exception e) { Check(false, $"not seated: {what} (another failure: {e.GetType().Name})"); }
}
void Seated(string what, Func<WasmBrain> load, Func<bool>? more = null)
{
    try { using var b = load(); Check(b.Over == null && (more == null || more()), what); }
    catch (WasmBrainException e) { Check(false, $"{what} ({e.Message})"); }
}
void Stopped(string what, byte[] wasm, string reason, WasmLimits? limits = null)
{
    using var b = Load(wasm, limits); See(b, 1, 0, 10); var t = Stopwatch.StartNew(); bool planned = b.Think(1, out _); long ms = t.ElapsedMilliseconds;
    Check(!planned && b.Over == reason && ms < 5000, $"stopped: {what} ({b.Over}; {ms} ms)");
    // Its time is counted against it, whether or not its work is.
    Check(b.SpentMs >= (reason == "Interrupt" ? 250 : 0) && b.SpentMs <= ms + 50, $"  its time counted: {b.SpentMs:0} ms");
    See(b, 2, 0, 10); Check(!b.Think(1, out _) && b.Over == reason, $"  and left alone after");
}

using (var b = Load(Brain()))
{
    See(b, 40, 100, 200); bool ready = b.Think(1, out var p);
    Check(ready && p.First == 41 && p.Inputs.Length == 2 && p.Inputs[0].MoveX == 1, $"a brain sees the view and plans ({b.Over})");
    See(b, 41, 250, 200); Check(b.Think(1, out p) && p.First == 42 && p.Inputs[1].MoveX == -1, "and changes its mind with the next view");
}
using (var b = Load(Brain(think: "(i32.const 0)"))) { See(b, 1, 0, 1); Check(!b.Think(1, out _) && b.Over == null && said.Count == 0, "nothing ready: no plan asked for, it goes on"); }
using (var b = Load(Brain(think: "(call $walk) (i32.store (i32.const 264) (i32.const 999)) (i32.const 1)")))
{ See(b, 1, 0, 1); Check(!b.Think(1, out _) && b.Over == null && said.Contains("plan refused: 999 inputs"), "a plan that is not one is left out and said"); }
using (var b = Load(Brain(plan: "(i32.const -4)"))) { See(b, 1, 0, 1); Check(!b.Think(1, out _) && b.Over == null && said.Count == 1, "a plan's place outside the memory too"); }

// Its data: init answers 0 only when all of it is right.
Seated("it reads its own data files, no more than asked", () => Load(Brain(init: "(i32.or (i32.ne (call $file_len (i32.const 16) (i32.const 8)) (i32.const 4)) (i32.or (i32.ne (call $file_read (i32.const 16) (i32.const 8) (i32.const 512) (i32.const 3)) (i32.const 3)) (i32.ne (i32.load (i32.const 512)) (i32.const 0x070605))))")));
Seated("another file, or a place outside its memory: -1", () => Load(Brain(init: "(i32.or (i32.ne (call $file_len (i32.const 16) (i32.const 7)) (i32.const -1)) (i32.or (i32.ne (call $file_read (i32.const 16) (i32.const 8) (i32.const 131070) (i32.const 4)) (i32.const -1)) (i32.or (i32.ne (call $file_read (i32.const 16) (i32.const 8) (i32.const -2) (i32.const 4)) (i32.const -1)) (i32.ne (call $file_read (i32.const 16) (i32.const 8) (i32.const 512) (i32.const -1)) (i32.const -1)))))")));
Seated("its log is bounded and printable", () => Load(Brain(more: "(func $many (local i32) (loop (call $log (i32.const 14) (i32.const 10)) (local.set 0 (i32.add (local.get 0) (i32.const 1))) (br_if 0 (i32.lt_u (local.get 0) (i32.const 1000)))))", init: "(call $many) (call $log (i32.const -5) (i32.const 10)) (i32.const 0)")), () => said.Count == WasmBrain.MaxLogs && said[0] == "??data.bin");

Refused("text instead of a module", () => Load("(module)"u8.ToArray()), "not a WebAssembly module");
Refused("three bytes", () => Load([0, 97, 115]), "not a WebAssembly module");
Refused("a broken module", () => { var w = Brain(); w[^5] ^= 0x55; return Load(w[..^3]); }, "not a module");
Refused("one that wants the disk", () => Load(Brain(imports: Imports + "(import \"wasi_snapshot_preview1\" \"fd_write\" (func (param i32 i32 i32 i32) (result i32)))")), "wasi_snapshot_preview1.fd_write");
Refused("one that wants another tfbot function", () => Load(Brain(imports: Imports + "(import \"tfbot\" \"clock\" (func (result i32)))")), "does not start");
Refused("no brain in it", () => Load(Module.ConvertText("(module (memory (export \"memory\") 1))")), "tfbot_init");
Refused("a shared memory", () => Load(Brain(memory: "(memory (export \"memory\") 2 2 shared)")), "not a module");
Refused("more memory than allowed", () => Load(Brain(memory: "(memory (export \"memory\") 1025)")), "does not start");
Refused("tfbot_init says no", () => Load(Brain(init: "(i32.const -3)")), "answered -3");
// Two places are asked for, the match's then the view's: one bad, the other good, each in turn.
Refused("the match's place outside its memory", () => Load(Brain(alloc: "(global.set $top (i32.add (global.get $top) (i32.const 1))) (select (i32.const -16) (i32.const 2048) (i32.eq (global.get $top) (i32.const 1025)))")), "outside the memory");
Refused("the view's place outside its memory", () => Load(Brain(alloc: "(global.set $top (i32.add (global.get $top) (i32.const 1))) (select (i32.const 2048) (i32.const -16) (i32.eq (global.get $top) (i32.const 1025)))")), "outside the memory");
Refused("it never ends starting", () => Load(Brain(more: "(func $s (loop (br 0))) (start $s)"), new WasmLimits(InitWork: 5_000_000, CountsWork: true)), "OutOfFuel");
// The game's default counts no work: the clock stops it.
Refused("it never ends starting, by time only", () => Load(Brain(more: "(func $s (loop (br 0))) (start $s)"), new WasmLimits(Slowest: 300)), "Interrupt");

// Little work allowed: on a loaded machine the default 200 million steps once lasted longer than the 2 s limit, which stopped it first.
Stopped("an endless loop", Brain("(loop (br 0)) (i32.const 1)"), "OutOfFuel", new WasmLimits(CallWork: 10_000_000, CountsWork: true));
Stopped("an endless loop, by time only (the game's default)", Brain("(loop (br 0)) (i32.const 1)"), "Interrupt", new WasmLimits(Slowest: 300));
Stopped("an endless recursion", Brain("(call $r) (i32.const 1)", more: "(func $r (call $r) (call $r))"), "StackOverflow");
Stopped("a read outside its memory", Brain("(i32.load (i32.const 9000000))"), "MemoryOutOfBounds");
Stopped("giving up", Brain("unreachable"), "Unreachable");
// It fails once and would play the next time: it is not asked again.
Stopped("failing once", Brain("(if (i32.eqz (global.get $failed)) (then (global.set $failed (i32.const 1)) unreachable)) (call $walk) (i32.const 1)", more: "(global $failed (mut i32) (i32.const 0))"), "Unreachable");
// Little counted work, much time: the clock stops it.
Stopped("filling its memory over and over", Brain("(drop (memory.grow (i32.const 1000))) (loop (memory.fill (i32.const 65536) (i32.const 0) (i32.const 60000000)) (br 0)) (i32.const 1)"), "Interrupt", new WasmLimits(CallWork: long.MaxValue / 2, Slowest: 300, CountsWork: true));
Stopped("reading its files over and over", Brain("(loop (drop (call $file_read (i32.const 600) (i32.const 7) (i32.const 65536) (i32.const 1048576))) (br 0)) (i32.const 1)", more: "(data (i32.const 600) \"big.bin\")", memory: "(memory (export \"memory\") 20)"), "OutOfFuel", new WasmLimits(CallWork: 10_000_000, CountsWork: true));
using (var b = Load(Brain("(if (i32.eq (memory.grow (i32.const 2000)) (i32.const -1)) (then (call $walk))) (i32.const 1)"), new WasmLimits(MemoryMiB: 64)))
{ See(b, 1, 0, 1); Check(b.Think(1, out _) && b.Over == null, "more memory is refused to it, and it can go on"); }

// The same views and steps give the same plans, and one brain knows nothing of another.
string Match()
{
    using var b = Load(Brain(more: "(global $n (mut i32) (i32.const 0))", think: "(global.set $n (i32.add (global.get $n) (i32.const 1))) (call $walk) (if (i32.rem_u (global.get $n) (i32.const 3)) (then (i32.store8 (i32.const 278) (i32.const 1)))) (i32.const 1)"));
    var s = new System.Text.StringBuilder(); var rng = new Random(3);
    for (int f = 0; f < 300; f++) { See(b, f, rng.Next(320), rng.Next(320)); s.Append(b.Think(1, out var p) ? $"{p.First}:{p.Inputs[0].MoveX}{p.Inputs[0].Buttons} " : "- "); }
    return s.ToString();
}
string once = Match(); Check(once == Match() && once.Contains("Jump") && once.Contains("None"), "the same match twice: the same plans");

using (var b = Load(Brain()))
{
    for (int f = 0; f < 3000; f++) { See(b, f, 1, 2); b.Think(1, out _); }
    var t = Stopwatch.StartNew(); for (int f = 3000; f < 13000; f++) { See(b, f, 1, 2); b.Think(1, out _); }
    Console.WriteLine($"a view in and a plan out: {t.Elapsed.TotalMicroseconds / 10000:0.0} microseconds on this machine (not a phone)");
}
NovaInWasm.Run(Check);
Console.WriteLine($"{checks - failures}/{checks} checks passed");
return failures == 0 ? 0 : 1;
