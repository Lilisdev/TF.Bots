# The `.tfbot` format, version 2 (draft)

Status: **draft**, being prototyped (decision: [ADR 0008](adr/0008-tfbot-v2-portable-code.md)). Version 1 ([`tfbot.md`](tfbot.md)) stays valid and readable.

A `tfbot/2` file is one bot: its identity, its **code** (a WebAssembly module) and its **data** (neural networks, weights, anything its code reads). The same file plays on our server (`tfbot-net`), in Local Play (TF.Bots) and in the browser (Hyperfold), with the same decisions.

## Container

Same as v1: a ZIP archive, same entry-name and size rules, `bot.json` first. New entries:

| Entry | Required | Content |
|---|---|---|
| `bot.json` | yes | Manifest, `"format": "tfbot/2"`. |
| `brain.wasm` | yes, unless `brain.builtin` is used | The brain: a WebAssembly module (below). |
| data files | no | Networks, weights, books… Any name allowed by the container rules, each listed in `files` with its hash. |
| `README.md`, `LICENSE` | no | For people. |

## Manifest

```json
{
  "format": "tfbot/2",
  "id": "lili.faucon",
  "name": "SHIMMER",
  "version": "2a",
  "author": "Lilisdev",
  "license": "MIT",
  "description": "ORACLE's search with the Faucon value network.",
  "modes": ["versus", "coop"],
  "brain": {
    "abi": "tfbot-abi/1",
    "module": "brain.wasm",
    "view": ["map", "state"],
    "think_share": 1.0,
    "hold_max": 6,
    "memory_mib": 64,
    "learns": false
  },
  "data": {
    "value.hfnn": { "kind": "nn", "role": "value", "layout": "hfnn/2", "shape": [178, 256, 32, 1] },
    "params.json": { "kind": "params" }
  },
  "rules": { "tick_hz": 240, "tfex": true },
  "files": {
    "brain.wasm": "sha256:…",
    "value.hfnn": "sha256:…",
    "params.json": "sha256:…"
  }
}
```

Top-level fields `format`, `id`, `name`, `version`, `author`, `license`, `description`, `modes`, `rules`, `files` and the identity hash are as in v1 (the identity hash now also covers `brain.wasm`).

### `brain`

| Field | Meaning |
|---|---|
| `abi` | `"tfbot-abi/1"`. A host refuses an ABI it does not know. |
| `module` | The WebAssembly entry, normally `brain.wasm`. |
| `builtin` | Instead of `module`: a v1 brain kind (`hyperfold.search`, `hyperfold.neural`) with its v1 `params` / `value_net` / `policy_net` / `models` fields. Lets v1 bots move to v2 without code. |
| `view` | What the brain receives each decision: `"map"` (the map-agnostic view, always available), `"state"` (the exact TF.State bytes of the frame, when the host has them). |
| `think_share` | Share of one core the brain would like (0 to 1). The host may give less; see "Limits". |
| `hold_max` | Frames the host holds the last input when the plan runs out, before going neutral (default 6). |
| `memory_mib` | Linear memory the module may grow to (at most 64). |
| `learns` | `true` if the module exports `learn` / `save` (bots that improve themselves, as in v1: placed file never written, live copy saved). |

### `data`

Optional descriptions of data files, for tools and people (listing, comparing, the leaderboard's "which network"). The host does not interpret them; the module reads the bytes itself. `kind`: `nn`, `params`, `book`, `other`.

## The module (`tfbot-abi/1`)

A wasm32 module, MVP + bulk memory + SIMD128 (no threads, no WASI, no other imports). Floats are deterministic (no threads; NaN payloads are not observed). The brain **plans ahead and chooses its own thinking time** ([ADR 0009](adr/0009-bots-plan-ahead.md)): the host never waits for it.

It exports `memory` and:

| Export | Signature | Called |
|---|---|---|
| `tfbot_init(cfg_ptr, cfg_len) -> i32` | once per match | Match setup (seat, players, mode, tower, tick rate, goal, seed) as a byte record; returns 0, or a negative error code (the bot is then not seated). |
| `tfbot_observe(view_ptr, view_len)` | every confirmed frame | The view of a frame whose inputs are all known. Cheap: the brain stores it. |
| `tfbot_think(steps) -> i32` | whenever the host has spare time | Do up to `steps` units of work (the brain defines a unit: a few simulated candidates, a batch of network evaluations). Returns 1 if a new plan is ready, 0 otherwise. The host calls it as often as its CPU share allows; tests and the data factory call it a fixed number of times per frame so play is reproducible. |
| `tfbot_plan() -> ptr` | after `think` returned 1 | The plan record: `first_frame`, `count`, then `count` inputs (16 × i32 each, TF.Replay `InputCodec` layout), then `think_until` (frame until which the brain intends to keep thinking before the next plan; may be far ahead) and `urgency` (0 = calm, 1 = wants more CPU now). A new plan replaces the old one from `max(first_frame, next unplayed frame)`. |
| `tfbot_alloc(len) -> ptr` | as needed | The host asks the module for a buffer to copy data into. |
| `tfbot_learn(res_ptr, res_len)` | optional, match end | Result of the match (scores, winner, frames). |
| `tfbot_save() -> ptr`, `tfbot_save_len() -> i32` | optional, after `learn` | Blob the host stores as the live copy's state. |

At each frame the host plays the current plan's input for that frame. If the plan does not cover it, it holds the last input (or neutral after `hold_max` frames, manifest field, default 6) and logs it. The plans published during a match are recorded with it (`.tow` side data) so a replay shows what the bot had decided and when.

Imports (module `tfbot`), all optional:

| Import | Meaning |
|---|---|
| `file_len(name_ptr, name_len) -> i32`, `file_read(name_ptr, name_len, dst, len) -> i32` | Read a data file of the same `.tfbot` (read-only). |
| `log(ptr, len)` | One line in the host's log (rate-limited). |
| `live_len() -> i32`, `live_read(dst, len)` | The live state saved by a previous `tfbot_save`, if any. |

No clock, no randomness, no file system, no network: given the same views and the same number of `think` steps, a brain makes the same plans, so it can be replayed exactly from a `.tow`.

### The view

Little-endian byte record, versioned (`view/1`), built by the host from its "eyes" ([ADR 0003](adr/0003-interchangeable-eyes.md)):
- frame number, tick rate, round state;
- the level as a tile grid (solid, jump-through, spikes) and its size, sent once per level then only on change;
- objects by **family** (static block, moving block with velocity, breakable block, hazard, bouncer, chest/pickup with type, passage), with boxes;
- every archer: seat, team, position, speed, state, facing, arrows held (types), shield, wings, alive, ducking, aiming;
- every arrow: owner, type, position, speed, stuck or flying;
- with `view: ["state"]` and an exact host: the TF.State bytes of the frame (so a module embedding the Rust emulator can simulate ahead exactly).

The map view is the same for every tower, known or new ([ADR 0004](adr/0004-bots-never-leave-any-map.md)).

## Limits

- **CPU share:** each bot gets a share of a core (server: set per bot; browser: idle time of a worker). Thinking longer spends the bot's own share, never the game's frame time: the game never waits.
- **Memory:** `memory_mib`.
- **Traps:** a trap ends the bot's thinking for the match (its last plan is played out, then neutral input; the bot stays in the match, logged).

## Hosts

| Host | Runtime | Status |
|---|---|---|
| `tfbot-net` (Rust, our server) | Wasmtime (or wasmi) | to prototype |
| TF.Bots (FortRise, .NET desktop) | Wasmtime for .NET | to do |
| Hyperfold page (.NET in the browser) | the browser's own WebAssembly | to do |

## Versioning

`format` changes only for a container or manifest change that old readers would misread; `abi` and `view` are versioned separately. A reader refuses what it does not know and lists the bot as "needs a newer TF.Bots".
