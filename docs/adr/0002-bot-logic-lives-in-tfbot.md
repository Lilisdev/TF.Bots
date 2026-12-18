# 0002. A bot's logic lives in its `.tfbot` file

- Status: Accepted (user, 2026-12-17 and 2026-12-18)
- Date: 2026-12-17

## Context
The same bot must play in Local Play (inside the player's game), online (from our server) and in training. Keeping its logic in several codebases would let them drift apart.

## Decision
A bot is one `.tfbot` file (format `tfbot/1`, specified in [`../tfbot.md`](../tfbot.md)): name, brain kind and parameters, networks (for example the value network Faucon) and learning state. The file is loaded:
- by **TF.Bots**, the FortRise mod, for Local Play (TF.Bots' C# engines);
- by the **Rust driver** (`tfbot-net`, Rust brain) for online play and the data factory.

Drivers only load the file, give the brain what it sees, and send its inputs. They hold no bot-specific logic.

## Consequences
- Shipping a stronger bot = shipping a new `.tfbot` (example: FAUCON, TF.Bots 2cd65d3).
- Both brains (C# and Rust) must decide the same way from the same state; this is checked against recorded matches.
- Learning bots write their new generations next to the file, never into it.
