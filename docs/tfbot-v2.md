# The `.tfbot` format, version 2 (draft)

Status: **draft**. Written: the records below (`src/TfBot/BrainRecords.cs`), and a desktop host kept out of the mod (`src/TfBotWasm`, Wasmtime; its checks pass on Linux x64 and its 20 mutants are caught, with made-up brains; NOVA written in C decides there as the mod's): no TF.Bots plays such a file yet (decision: [ADR 0008](adr/0008-tfbot-v2-portable-code.md)). Version 1 ([`tfbot.md`](tfbot.md)) stays valid and readable.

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
| `tfbot_init(cfg_ptr, cfg_len) -> i32` | once per match | The match record (below); returns 0, or a negative error code (the bot is then not seated). |
| `tfbot_observe(view_ptr, view_len)` | every frame | The view of that frame. Cheap: the brain stores it. |
| `tfbot_think(steps) -> i32` | whenever the host has spare time | Do up to `steps` units of work (the brain defines a unit: a few simulated candidates, a batch of network evaluations). Returns 1 if a new plan is ready, 0 otherwise. The host calls it as often as its CPU share allows; tests and the data factory call it a fixed number of times per frame so play is reproducible. |
| `tfbot_plan() -> ptr` | after `think` returned 1 | The plan record (below). |
| `tfbot_alloc(len) -> ptr` | as needed | The host asks the module for a buffer to copy data into. |
| `tfbot_learn(res_ptr, res_len)` | optional, match end | Result of the match (scores, winner, frames). |
| `tfbot_save() -> ptr`, `tfbot_save_len() -> i32` | optional, after `learn` | Blob the host stores as the live copy's state. |

Imports (module `tfbot`), all optional:

| Import | Meaning |
|---|---|
| `file_len(name_ptr, name_len) -> i32`, `file_read(name_ptr, name_len, dst, len) -> i32` | Read a data file of the same `.tfbot` (read-only). |
| `log(ptr, len)` | One line in the host's log (rate-limited). |
| `live_len() -> i32`, `live_read(dst, len) -> i32` | The live state saved by a previous `tfbot_save`: its length, then the bytes written. -1 without one. |

No clock, no randomness, no file system, no network: given the same views and the same number of `think` steps, a brain makes the same plans, so a match can be replayed exactly.

## The records

Little-endian; `i` is a 32-bit integer, `f` a 32-bit float, both on 4-byte boundaries. Pixels and frames are the game's (320 x 240, y down, borders
wrap). The first field of each record is its version, 1.

**Match** (`tfbot_init`, 48 bytes): `i` version, seat (0 to 3), players, mode (0 last man standing, 1 headhunters, 2 team deathmatch, 3 Quest,
4 Dark World), goal, ticks a second, seed, 0; then `i` the team of each of the four seats, -1 for an empty one. Without teams each seat is its own.

**View** (`tfbot_observe`): a header, then the archers, the arrows, the boxes and the tiles, each part right after the other.

| Part | Fields |
|---|---|
| Header, 48 bytes | `i` version, frame, round, state (0 waiting, 1 playing, 2 over); `f` the miasma's width from the left and from the right; `i` whether it kills; `i` how many archers, arrows, boxes and bytes of tiles follow; `i` lead: frames from this view's to the first one a plan can still change, 0 for this very one |
| Archer, 64 bytes, 8 at most | `i` seat, team; `f` x, y, speed x, speed y; `i` state (0 normal, 1 on a ledge, 2 ducking, 3 dodging, 4 dead, 5 other), facing (-1 or 1), flags (1 on the ground, 2 aiming, 4 shield, 8 wings, 16 sliding on a wall), arrows held, frames before the next dodge; then the kinds of the first 20 arrows held, a byte each, the next one to be shot first, 255 for none |
| Arrow, 32 bytes, 128 at most | `i` kind, owner's seat (-1: none); `f` x, y, speed x, speed y; `i` stuck, frames before it blasts (-1: never) |
| Box, 32 bytes, 256 at most | `i` family (1 block, 2 jump-through that moves, 3 jump pad, 4 hot coals, 5 ice, 6 mud, 7 danger, 8 closed chest, 9 arrow to pick up, 10 other pickup), `i` detail (below); `f` left, top, right, bottom, speed x, speed y |
| Tiles, 768 bytes or none | 32 x 24 of 10 px, a byte each, row by row: 0 empty, 1 solid, 2 jump-through. Sent with a level's first view and when they change; none: as before |

Kinds of arrows: 0 normal, 1 bomb, 2 super bomb, 3 laser, 4 bramble, 5 drill, 6 bolt, 7 toy, 8 feather, 9 trigger, 10 prism. Past a limit the host
leaves out what matters least. A number that is not finite is written as 0.

Detail of a box: for 9, the arrow's kind; for 7, the frames before it hurts, 0 when it hurts now; for 10, 1 shield, 2 wings, 3 speed boots, 4 mirror, 5 time
orb, 6 dark orb, 7 lava orb, 8 space orb, 9 chaos orb, 10 gem, 0 for anything else; 0 for the other families.

What the host shows, so that every host shows the same:

- **Frames are sixtieths of a second of the game's own time**, whatever the screen's rate, and speeds are pixels a frame. One view and one input a frame; between
  two frames the buttons are held. `frame` grows through the whole match: a new round does not start it again.
- **Lead** is the reaction time and the button delay together. The state is that of the view's `frame`; the first input that still counts is the one for `frame` + lead.
- **Round over**: when the round is given to somebody, or to nobody, not at the last death.
- **Archers**: every seat of the match, always. Dead (4) as soon as the game counts it dead; its place then means nothing. Frozen, or anything else: 5.
- **Arrows on the ground or in a wall**: a box 9 when it can be picked up, of the game's 2 x 2 px, and no arrow; an arrow, stuck, when it is going to blast or cannot be
  picked up. Arrows out of a chest: one box 9 of its own size, with their kind.
- **Dangers to come** are boxes 7 with their frames: a bomb out of a chest (the square around its blast), brambles that grow, an icicle that shakes. What the host
  cannot foresee is shown once it hurts.
- **Closed chests** only, the one that falls with its speed; not one that is still appearing.
- **Speeds of boxes** keep their fraction of a pixel.
- **Borders**: a box across one is given whole, its edges past 0, 320 or 240, and wraps. Lava does not wrap: its box stops at the screen's edge.
- No input for the game's button that changes arrows, nor for its second shooting button: a plan has none, and the host never presses them.

**Plan** (`tfbot_plan`): `i` version, the first frame, how many inputs (1 to 120), `think_until` (the frame until which the brain means to think before
its next plan), urgency (0 calm, 1 wants more time now); then 8 bytes an input, one a frame:

| Byte | Content |
|---|---|
| 0, 1 | move x, move y: -1, 0 or 1, signed |
| 2 | buttons held: 1 JUMP, 2 SHOOT, 4 DODGE; 8 JUMP and 16 DODGE pressed anew though already held (only with 1 and 4) |
| 3 | 0 |
| 4, 5 | aim, 16 bits: 256ths of a turn, 0 to the right, 64 down; 65535 where the archer faces |
| 6, 7 | 0 |

Example, from frame 300: right with JUMP, then SHOOT held, aimed up and right; thinking until 320, calm:
`01000000 2c010000 02000000 40010000 00000000 01000100ffff0000 00000200e0000000`.

The host copies a plan out and trusts none of it: a pointer outside the memory, an unknown version or button, a count out of its limits, and the whole
plan is refused; the running one goes on.

### Playing the plans

A new plan replaces the running one from its first frame, or from the next frame if that one is past: a late plan is taken at the frame it is for, not from
its beginning. Until then the running plan goes on. When no plan covers a frame, the last input is held for `hold_max` frames, without pressing
anything anew, then nothing is pressed; both are counted. A new round or a new life forgets the plans, and the one a `tfbot_think` begun before it gives; the
brain leaves what it was working on when `round` changes or its archer comes back. The plans published during a match can be
recorded with it.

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

## Checks

`dotnet run --project tests/TfBot.Tests` compares the records with bytes written by hand and gives the plan reader 20,000 spoilt plans; `mutate.py`
beside it breaks them one line at a time.

`mod/Core/BrainView.Game.cs` fills the view from the running game. Tests only: no shipped bot reads it, and nothing is written unless `TFBOTS_VIEWS` names a folder.
`duel.py --views DIR` then keeps, for each frame of NOVA, the view and the buttons the mod's NOVA pressed, and
`dotnet run --project tests/TfBotWasm.Tests -- replay DIR` plays NOVA in C over them: it must press the same.

Played on 27/12/2026 (FortRise 5.5.0-beta.4, desktop, 70 pairs of rounds): 156 seats played by NOVA, 99,586 frames compared, none apart. Four faults put in NOVA in C on purpose
(blocks, arrows out of chests, the rest after a dodge, the miasma) were each seen.

What that does not check: a seat is no longer compared once NOVA has seen a danger of the level (3,906 frames left out), since the mod's NOVA knows where it goes. The fields
NOVA does not read (the round's state, flags other than "on the ground", platforms, floors, other pickups, the time before a danger) are written, not checked. Two archers, Last Man Standing only.

## Versioning

`format` changes only for a container or manifest change that old readers would misread; `abi` and `view` are versioned separately. A reader refuses what it does not know and says that the file needs a newer TF.Bots; today's TF.Bots says so of a `tfbot/2` file.
