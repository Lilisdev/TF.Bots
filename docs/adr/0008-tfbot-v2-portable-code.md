# 0008. `.tfbot` v2: the brain is portable, sandboxed WebAssembly code plus its data

- Status: Proposed, being prototyped (user, 2026-12-18: "you are still free on the `.tfbot` format, choose well: it can hold code, a neural network, etc.")
- Date: 2026-12-18
- Spec draft: [`../tfbot-v2.md`](../tfbot-v2.md). `tfbot/1` stays readable.

## Context
`tfbot/1` holds only data: a brain *kind* that the reader must already know (`hyperfold.search`, `hyperfold.neural`), its parameters and networks. A new kind of bot (a new search, another network shape, a learned policy) needs a new TF.Bots *and* a new `tfbot-net` release, in two languages, and the two implementations can drift ([0002](0002-bot-logic-lives-in-tfbot.md)).

The same bot must run in three hosts:
- the Rust driver on our server (`tfbot-net`, online play and the data factory);
- the FortRise mod TF.Bots (.NET, the player's PC);
- the Hyperfold page (.NET in the browser, which itself runs on WebAssembly).

Options considered:
1. **Native code** (DLL / .so): fastest, but one build per platform, no sandbox, unusable in the browser. Refused: a dropped file must never be able to harm the player's machine.
2. **A scripting language** (Lua, JS): sandboxable, but slow for search and neural networks, and a different interpreter in each host.
3. **A neural-network format** (ONNX): good for networks, but a search bot is code, and ONNX runtimes are heavy in the browser and in FortRise.
4. **WebAssembly module + data files**: one binary for every host; runs natively in the browser, with Wasmtime/wasmi in Rust and Wasmtime in .NET; sandboxed by construction (no file, network or clock access unless the host gives it); deterministic (no threads, canonical NaNs), so the same inputs give the same decision everywhere; fast enough (SIMD128 for networks); any language that compiles to WebAssembly (Rust first: our brain and emulator are Rust).

## Decision
`tfbot/2`: the brain is a **WebAssembly module** (`brain.wasm`, wasm32, SIMD128 allowed, no threads, no WASI) plus its **data files** (networks, weights, opening books, anything), inside the same ZIP container as v1. The module talks to the host through a small, versioned ABI (`tfbot-abi/1`):
- the host gives it, every decision, a **map-agnostic view** of the game (tile grid + object families + archers + arrows + pickups, [0004](0004-bots-never-leave-any-map.md)) and, if the manifest asks for it, the **exact TF.State bytes** of the frame;
- the module returns the **input** for its seat;
- optional exports: `learn` (end of match result, to update its live state) and `save` (blob kept as the live copy).

Neural networks are ordinary data files read by the module's own code; the manifest may tag them (`kind: "nn"`, shape, format) so tools can list and compare them, but the host never needs to understand them.

The host enforces limits: memory (64 MiB), time per decision (fuel or wall clock against the frame budget; over budget → the previous input is held and the event logged), no imports beyond the ABI.

The v1 brain kinds stay available as **built-in brains** (`brain.kind` as in v1), so existing files keep working; new bots should be `tfbot/2`.

## Consequences
- A new kind of bot ships as one file, without a new TF.Bots or `tfbot-net` release; the hosts only implement the ABI once.
- The same file gives the same decisions on the server, the PC and in the browser: training, online play and Local Play cannot drift apart, and a recorded match (`.tow`) can be replayed to check a bot.
- The Rust brain and the Rust emulator can be compiled into the module: a search bot carries its own simulator.
- Costs: a WebAssembly runtime in TF.Bots (Wasmtime for .NET on desktop) and in `tfbot-net`; the browser has one built in. Decision time must be measured per host before switching the shipped bots.
- Security improves over v1 networks parsed by host code: the host only copies bytes in and out of a sandbox.
