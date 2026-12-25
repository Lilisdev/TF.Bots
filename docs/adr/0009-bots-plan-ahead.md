# 0009. Bots plan ahead and choose their own thinking time

- Status: Accepted (user, 2026-12-18: "bots can plan their moves ahead and refine their plan; taking too long is less of a problem; they can even consciously decide to take more time to decide, compute, simulate")
- Date: 2026-12-18
- Refines [0008](0008-tfbot-v2-portable-code.md) (the brain ABI).

## Context
Until now a brain was called once per frame and had to answer within the frame (about 4 ms under TF.EX, 16 ms at 60/s); over budget, its input was late or replaced. This wastes time: most frames need no new thinking (a jump, a run, an aim already decided), while a few critical moments (an arrow incoming, a duel at close range) would deserve far more computation than one frame gives. It also makes slow hosts (the browser, a loaded server) play worse.

## Decision
The brain produces a **plan**, not a single input:
- **Plan:** a sequence of inputs for the coming frames (frame number → input), plus the frame from which the plan should be revised. The host plays the plan's input at each frame, without waiting for the brain.
- **Thinking in the background:** the brain runs beside the game (its own thread on our server and in TF.Bots; idle time or a worker in the browser). It receives each confirmed frame, refines its plan (deeper simulation, more candidates, the value network on more leaves) and publishes a new plan whenever it is better. A new plan replaces the old one from its first frame that is still in the future.
- **The brain chooses its thinking time:** with each plan it says how long it intends to think before the next one ("this plan is safe for 20 frames; I will think until frame N"), and it can ask for more time in critical moments. It is never forced to answer within one frame.
- **Safety net:** if the plan runs out before a new one arrives, the host keeps a neutral or last-held input and logs it; it never waits, so the game never slows down.
- **Limits stay host-side:** total CPU per bot (share of a core) and memory; a bot that thinks longer spends its own share, not the game's frame time.
- **Determinism is kept for checking:** the plan published at each frame is recorded with the match (`.tow`), so a replay shows exactly what the bot had decided and when.

## What exists
Written for the search bots of TF.Bots, **off by default** (`HYPERFOLD_PREVIEW=botahead`, the page's `?preview=botahead`; a digit gives the
frames promised, 2 otherwise): `mod/Core/BotBrain.Ahead.cs`.
- After each update the next frames' buttons are **promised**. A plan is asked for the frame after them, from the state they lead to.
- The game only looks whether the plan is over. If not, the running move goes on 6 frames after its script (`hold_max`), then no button.
  Late plans, frames held and neutral frames are counted and logged once a second.
- A late plan starts at its first button, not in its middle: a dodge or a shot is one press.
- A new threat is planned for once the promised frames are over: that is the price of planning ahead.
- **What depends on the time taken is never computed again.** One device has the bot; the others, a rollback and a replay play the buttons it
  sent (`BotInput.GetState`: `Feed`, `Synced`, `BotReplay`). Two devices must never each run the same bot and compare.

Not written: `tfbot_observe`, `tfbot_think` and `tfbot_plan` for code bots; a plan refined while it is played; a brain that chooses its thinking
time; the plans themselves in the `.tow` (it holds the buttons, enough to replay a match, not to explain it); the network, NOVA and co-op bots.
Without a second thread the game still waits for each plan, as before.

## Consequences
- Stronger play for the same CPU: computation goes where it matters, and slow hosts lose much less.
- The ABI of [tfbot-v2](../tfbot-v2.md) changes from `decide → input` to `observe → plan` (below), with thinking steps the host calls whenever it has spare time.
- Replays and duels must record the plans; reproducing a bot's play exactly then means reproducing its thinking budget (fixed thinking steps per frame in tests and in the data factory).
- Fairness against humans: thinking time is bounded by the host's CPU share per bot; reaction is still limited by the game's input delay.
