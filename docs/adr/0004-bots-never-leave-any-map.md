# 0004. Bots never leave a match and play any map

- Status: Accepted (user, 2026-12-18). Supersedes the earlier "stop on anything not ported" rule for bots in service.
- Date: 2026-12-18

## Context
The emulator stopped with `not ported: X` on anything it did not know exactly, and the bot then left the match: the player got no result, and an unknown tower could not be played at all. The user's rule: a bot plays on any map, even unknown, with the same vision, and never leaves.

## Decision
- In service, a bot never leaves a match. If its eyes cannot follow, it stays connected (neutral input) until the match ends, and the case is logged.
- The emulator gets a map-agnostic mode: a level is a tile grid plus a few families of objects that matter to an archer (static block, moving block that carries and pushes, breakable block, deadly hazard, bouncer, chest or pickup, passage); everything else is decoration. Every object of every tower, even a new one, is put in a family from what the level file says. Cases not ported exactly are done as closely as possible and logged.
- The exact mode (stop on anything not ported) stays for tests and validation.
- The real game as eyes ([0003](0003-interchangeable-eyes.md)) gives exact vision on any map.

## Consequences
- Matches always end for the player.
- Fidelity of the approximate mode is measured per tower (frames until the first difference against recordings).
