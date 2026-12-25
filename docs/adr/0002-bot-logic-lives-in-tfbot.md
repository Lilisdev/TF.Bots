# 0002. A bot's logic lives in its `.tfbot` file

- Status: Accepted (user, 2026-12-17). Reduced to local play on 2026-12-25 ([0010](0010-local-play-only.md)).
- Date: 2026-12-17

## Context
The same bot plays in the player's game and is trained elsewhere. Keeping its logic in several places would let them drift apart.

## Decision
A bot is one `.tfbot` file ([`../tfbot.md`](../tfbot.md)): name, brain kind and parameters, networks and learning state. What plays it loads the file, gives the brain what it sees and sends its buttons; it holds no logic of one bot.

## Consequences
- Shipping a stronger bot = shipping a new `.tfbot`.
- Learning bots write their new generations next to the file, never into it.
