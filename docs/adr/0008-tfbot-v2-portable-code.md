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

## A whole bot, tried (26/12/2026)

NOVA written again in C (`tests/TfBotWasm.Tests/nova`, a 16 KB module), run by a Wasmtime host kept out of the mod (`src/TfBotWasm`).

- Over 12 made-up matches of 1,500 frames, it decides as the mod's NOVA, frame for frame.
- A frame took 2.4 ms on average against 2.0 ms for the mod's code, in turn on a heavily loaded server. One run: a hint, not a ratio to rely on.
- The host stops a runaway brain by its work, its time and its memory.
- Still unknown: a phone, a browser, and a search bot with its network. Until then no host is in the mod, and v1 stays the format of every shipped bot.
