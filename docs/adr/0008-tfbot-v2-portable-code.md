# 0008. `.tfbot` v2: the brain is portable, sandboxed WebAssembly code plus its data

- Status: Proposed (user, 2026-12-18: "you are still free on the `.tfbot` format, choose well: it can hold code, a neural network, etc.")
- Date: 2026-12-18
- Spec draft: [`../tfbot-v2.md`](../tfbot-v2.md). `tfbot/1` stays readable.

## Context
`tfbot/1` holds only data: a brain *kind* the reader must already know. A new kind of bot needs a new TF.Bots. The same bot also has to run outside the game, where it is trained and measured.

Options considered:
1. **Native code** (DLL / .so): fastest, but one build per platform and no sandbox. Refused: a dropped file must never be able to harm the player's machine.
2. **A scripting language** (Lua, JS): sandboxable, but slow for search and networks.
3. **A neural-network format** (ONNX): good for networks, but a search bot is code.
4. **WebAssembly module + data files**: one binary for every host, sandboxed by construction (no file, network or clock unless the host gives it), deterministic, fast enough (SIMD128), any language that compiles to it.

## Decision
`tfbot/2`: a **WebAssembly module** (`brain.wasm`, wasm32, SIMD128 allowed, no threads, no WASI) plus its **data files**, in the same ZIP container. It talks to the host through a small, versioned ABI (`tfbot-abi/1`): the host gives a **map-agnostic view** of the game ([0004](0004-bots-never-leave-any-map.md)), the module returns plans ([0009](0009-bots-plan-ahead.md)); `learn` and `save` are optional.

The host enforces memory (64 MiB) and time, and allows no import beyond the ABI. The v1 brain kinds stay available as **built-in brains**.

## Consequences
- A new kind of bot ships as one file, without a new TF.Bots.
- The same file gives the same decisions in training and in the game.
- Cost: a WebAssembly runtime in TF.Bots. Decision time must be measured before any shipped bot moves to it.

## Runtimes looked at (25/12/2026)

| Runtime | Runs on | Size | Speed |
|---|---|---|---|
| Wasmtime for .NET 51.0.2 | Windows, Linux, macOS (x64, arm64); **its package holds nothing for Android or a browser** | a native library a platform, 17 to 30 MB (7 to 10 MB zipped) | compiled to native code; measured below |
| WACS 0.18.1 (C# alone, Apache 2.0) | wherever .NET runs | small, no native library | an interpreter; its author gives about 64 times more for its translation to .NET code, which needs run-time code generation; both measured below |

### Timed (`tools/wasm-bench`, .NET 10, the development server, 200 alternating rounds, medians)

Two made-up pieces of work, not a real bot: a pass of a network of TRACE's size, and 48 bodies moved 60 steps on tiles. Scalar code, no SIMD.
All five gave the same results bit for bit.

| | Network | Moves on tiles | Ready the first time |
|---|---|---|---|
| .NET code, as today | 0.045 ms | 0.038 ms | 3 ms |
| Wasmtime 51.0.2 | 0.051 ms (1.1 times) | 0.043 ms (1.1) | 33 ms |
| WACS 0.18.1, translated to .NET code | 0.065 ms (1.4) | 0.046 ms (1.2) | 104 ms |
| WACS, fast interpreter | 7.1 ms (157) | 3.9 ms (101) | 69 ms |
| WACS, interpreter | 14.8 ms (328) | 4.5 ms (117) | 202 ms |

- **An interpreter is out** for a search: about 100 times slower.
- **The translation to .NET code is the one to try on a phone**: close to .NET here, and no native library to ship for each platform. It needs a
  .NET that can generate code while running; that was not checked on Android nor in a browser.
- Still unknown: a phone, and how a runaway brain is stopped with the translated code.

## A whole bot, tried (26/12/2026)

NOVA, a bot TF.Bots had until 0.3.2, written again in C (a 16 KB module, taken out with it), run by a Wasmtime host kept out of the mod (`src/TfBotWasm`).

- Over 12 made-up matches of 1,500 frames, it decides as the mod's NOVA, frame for frame.
- A frame took 2.4 ms on average against 2.0 ms for the mod's code, in turn on a heavily loaded server. One run: a hint, not a ratio to rely on.
- The host stops a runaway brain by its work, its time and its memory.
- On 27/12/2026, over views taken from the real game instead of made-up ones, it decided as the mod's NOVA on all 99,586 frames compared ([what that leaves unchecked](../tfbot-v2.md#checks)).
- Still unknown: a phone, a browser, and a search bot with its network. Until then no host is in the mod, and v1 stays the format of every shipped bot.

## A bot written in Rust (1/1/2027)

User, 1/1: « .tfbot should be Rust code inside, no ? the botengine should be in C# and execute .tfbot ».
- `rust/tfbot`: a kit to write a brain in Rust (the records, and the module's exports from one `brain!`), no standard library.
- `rust/nova`: NOVA written again with it, line for line from the C one. Over the 12 made-up matches it decides as NOVA in C, frame for frame,
  and the C one still as the leaderboard's Nova. In the host on the development server: 0.56 ms a frame in Rust, 0.63 in C (one run).
- The module is 205 KB against 18 for C (the kit's buffers are in it); it asks for a 1 MiB stack (NOVA is built on it before it is kept).
- Rust 1.95 has no stable `f32.sqrt` on wasm32: the kit calls C's `sqrtf`, which the target turns into that instruction (correctly rounded, the same bits).
- Still as above: no host in the mod, no phone, no browser.
