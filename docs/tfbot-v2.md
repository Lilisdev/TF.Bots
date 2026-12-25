# The `.tfbot` format, version 2 (draft)

Status: **draft**, being prototyped (decision: [ADR 0008](adr/0008-tfbot-v2-portable-code.md)). Version 1 ([`tfbot.md`](tfbot.md)) stays valid and readable.

A `tfbot/2` file is one bot: its identity, its **code** (a WebAssembly module) and its **data** (neural networks, weights, anything its code reads). The same file plays in the game (TF.Bots) and where it is trained, with the same decisions.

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
  "id": "lili.example",
  "name": "EXAMPLE",
  "version": "2a",
  "author": "Lilisdev",
  "license": "MIT",
  "description": "A search with its own value network.",
  "modes": ["versus", "coop"],
  "brain": {
    "abi": "tfbot-abi/1",
    "module": "brain.wasm",
    "view": ["map"],
    "think_share": 1.0,
    "hold_max": 6,
    "memory_mib": 64,
    "learns": false
  },
  "data": {
    "value.hfnn": { "kind": "nn", "role": "value", "layout": "hfnn/2", "shape": [178, 256, 32, 1] },
    "params.json": { "kind": "params" }
  },
  "rules": { "tick_hz": 60 },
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
| `builtin` | Instead of `module`: a v1 brain kind (`tfbots.search`, `tfbots.neural`) with its v1 `params` / `value_net` / `policy_net` / `models` fields. Lets v1 bots move to v2 without code. |
| `view` | What the brain receives each decision: `"map"`, the map-agnostic view. |
| `think_share` | Share of one core the brain would like (0 to 1). The host may give less; see "Limits". |
| `hold_max` | Frames the host holds the last input when the plan runs out, before going neutral (default 6). |
| `memory_mib` | Linear memory the module may grow to (at most 64). |
| `learns` | `true` if the module exports `learn` / `save` (bots that improve themselves, as in v1: placed file never written, live copy saved). |

### `data`

Optional descriptions of data files, for tools and people (listing, comparing). The host does not interpret them; the module reads the bytes itself. `kind`: `nn`, `params`, `book`, `other`.

## The module (`tfbot-abi/1`)

A wasm32 module, MVP + bulk memory + SIMD128 (no threads, no WASI, no other imports). Floats are deterministic (no threads; NaN payloads are not observed). The brain **plans ahead and chooses its own thinking time** ([ADR 0009](adr/0009-bots-plan-ahead.md)): the host never waits for it.

It exports `memory` and:

| Export | Signature | Called |
|---|---|---|
| `tfbot_init(cfg_ptr, cfg_len) -> i32` | once per match | Match setup (seat, players, mode, tower, tick rate, goal, seed) as a byte record; returns 0, or a negative error code (the bot is then not seated). |
| `tfbot_observe(view_ptr, view_len)` | every frame | The view of that frame. Cheap: the brain stores it. |
| `tfbot_think(steps) -> i32` | whenever the host has spare time | Do up to `steps` units of work (the brain defines a unit: a few simulated candidates, a batch of network evaluations). Returns 1 if a new plan is ready, 0 otherwise. The host calls it as often as its CPU share allows; tests and the data factory call it a fixed number of times per frame so play is reproducible. |
| `tfbot_plan() -> ptr` | after `think` returned 1 | The plan record: `first_frame`, `count`, then `count` inputs (16 × i32 each, in the order of the game's `InputState`), then `think_until` (frame until which the brain intends to keep thinking before the next plan; may be far ahead) and `urgency` (0 = calm, 1 = wants more CPU now). A new plan replaces the old one from `max(first_frame, next unplayed frame)`. |
| `tfbot_alloc(len) -> ptr` | as needed | The host asks the module for a buffer to copy data into. |
| `tfbot_learn(res_ptr, res_len)` | optional, match end | Result of the match (scores, winner, frames). |
| `tfbot_save() -> ptr`, `tfbot_save_len() -> i32` | optional, after `learn` | Blob the host stores as the live copy's state. |

At each frame the host plays the current plan's input for that frame. If the plan does not cover it, it holds the last input (or neutral after `hold_max` frames, manifest field, default 6) and logs it. The plans published during a match can be recorded with it.

Imports (module `tfbot`), all optional:

| Import | Meaning |
|---|---|
| `file_len(name_ptr, name_len) -> i32`, `file_read(name_ptr, name_len, dst, len) -> i32` | Read a data file of the same `.tfbot` (read-only). |
| `log(ptr, len)` | One line in the host's log (rate-limited). |
| `live_len() -> i32`, `live_read(dst, len)` | The live state saved by a previous `tfbot_save`, if any. |

No clock, no randomness, no file system, no network: given the same views and the same number of `think` steps, a brain makes the same plans, so a match can be replayed exactly.

### The view

Little-endian byte record, versioned (`view/1`), built by the host:
- frame number, tick rate, round state;
- the level as a tile grid (solid, jump-through, spikes) and its size, sent once per level then only on change;
- objects by **family** (static block, moving block with velocity, breakable block, hazard, bouncer, chest/pickup with type, passage), with boxes;
- every archer: seat, team, position, speed, state, facing, arrows held (types), shield, wings, alive, ducking, aiming;
- every arrow: owner, type, position, speed, stuck or flying;

The map view is the same for every tower, known or new ([ADR 0004](adr/0004-bots-never-leave-any-map.md)).

## Limits

- **CPU share:** each bot gets a share of a core (set by the host). Thinking longer spends the bot's own share, never the game's frame time: the game never waits.
- **Memory:** `memory_mib`.
- **Traps:** a trap ends the bot's thinking for the match (its last plan is played out, then neutral input; the bot stays in the match, logged).

## Hosts

| Host | Runtime | Status |
|---|---|---|
| TF.Bots (FortRise, .NET desktop) | Wasmtime for .NET, or WACS (ADR 0008) | to do, after timing both |
| TF.Bots on a phone | none that is known to be fast enough | open |

## Versioning

`format` changes only for a container or manifest change that old readers would misread; `abi` and `view` are versioned separately. A reader refuses what it does not know and says that the file needs a newer TF.Bots; today's TF.Bots says so of a `tfbot/2` file.
