# Bots in Rust

A `.tfbot` version 2 ([docs/tfbot-v2.md](../docs/tfbot-v2.md)) holds the bot's own code: a WebAssembly module, `brain.wasm`. Here it is written in Rust.

- **`tfbot/`**: the kit. The records of `tfbot-abi/1` (the match, the view of a frame, the plan) and the `brain!` macro, which makes the module's
  exports. No standard library, no allocator, no clock, no randomness.
- **`nova/`**: NOVA (by ebe1kenobi, see [THIRD-PARTY.md](../THIRD-PARTY.md)), the first bot written with the kit, line for line from
  `tests/TfBotWasm.Tests/nova/nova.c`. The host's checks play it on 12 made-up matches: it must decide as the C one, frame for frame.

## How the game runs it

The engine is in C# (TF.Bots). Each game frame it:

1. writes the **view** of that frame into the module's memory (`tfbot_observe`). What the others do is shown late, by the bot's declared reaction time;
   its own archer is shown as it is;
2. lets the module **think** when it has time (`tfbot_think`), counting its work against its declared CPU and its memory against its declared memory;
3. plays one input of the **plan** the module gave last (`tfbot_plan`): up to 120 inputs, one a frame. The engine never waits: a module still
   thinking goes on with the plan it gave. A new plan replaces the running one from its first frame.

A bot never goes past what it declares: past its memory it is not loaded, a call that takes too long is stopped, and a module that traps stops thinking
for the match (its last plan is played out, then nothing is pressed).

## A bot of your own

```toml
# Cargo.toml
[lib]
crate-type = ["cdylib"]

[dependencies]
tfbot = { path = "../tfbot" }
```

```rust
#![no_std]
use tfbot::{Brain, Input, Match, Plan, View};

pub struct Walker { seat: i32 }

impl Brain for Walker {
    fn start(m: &Match) -> Result<Self, i32> { Ok(Walker { seat: m.seat }) }
    fn think(&mut self, v: &View, fresh: bool, _steps: i32) -> Option<Plan> {
        if !fresh { return None; }
        let mut plan = Plan::new(v.frame() + v.lead());
        for _ in 0..20 { plan.push(Input::new(1, 0, 0, tfbot::FACING)); }   // right, for the next 20 frames
        Some(plan)
    }
}

tfbot::brain!(Walker);
```

Build with `cargo build --release --target wasm32-unknown-unknown` (see `build.sh`), and put the `.wasm` in the `.tfbot` as `brain.wasm`.

## Still open

- The host is not in the mod yet: today it runs beside it, in the checks (`src/TfBotWasm`). Every shipped bot is still `tfbot/1`.
- In a browser, the engine used here (Wasmtime) does not run; another one is needed there ([ADR 0008](../docs/adr/0008-tfbot-v2-portable-code.md)).
