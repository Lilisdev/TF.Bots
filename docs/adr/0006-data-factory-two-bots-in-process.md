# 0006. Training data: two bots in one headless game, in process

- Status: Accepted (user, 2026-12-18). Not built yet.
- Date: 2026-12-18

## Context
Training reached a plateau: no training setting beats Faucon on fresh seeds, so better and more varied data is needed. The current data factory (C# Bot.Arena) simulates matches with its own rules.

## Decision
Generate data with two bots in the same headless game process, no network and no rendering, stepping as fast as the CPU allows. Both brains come from `.tfbot` files ([0002](0002-bot-logic-lives-in-tfbot.md)). The emulator can be used instead of the real game when speed matters more than exactness. Every match is saved as `.tow` ([0005](0005-saved-matches-are-tow.md)).

## Consequences
- Exact games on every tower, including those the emulator does not know.
- Games per hour per core to be measured against Bot.Arena before switching.
- Real online matches against humans join the same pipeline.
