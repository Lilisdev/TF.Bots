# 0003. The bot's "eyes" are interchangeable: Rust emulator or the real game, headless

- Status: Accepted (user, 2026-12-18). The headless game is a prototype in progress.
- Date: 2026-12-18

## Context
Online, a bot receives only the players' inputs, never the picture: to see the match it must compute it. The Rust re-implementation of TowerFall (`tfengine`) is fast and byte-exact where ported, but it stops or diverges where it is not (unknown towers and objects), and a first browser test showed the page and the bot computing different games.

## Decision
The driver sees the game through one interface, "the eyes": apply the confirmed inputs of a frame, step one frame, return the state; save and load a state (for rollback). Two implementations:
- **Rust emulator** (`tfengine`): very fast, in the bot binary; exact where validated, approximate elsewhere ([0004](0004-bots-never-leave-any-map.md)).
- **Real game, headless** (TowerFall + FortRise + TF.EX + TF.State on our server, no screen, driven through a pipe): exact on every tower, costs more CPU and memory. It is only the bot's eyes, never a network player.

The driver picks one per match (`--eyes rust|game`). Both can be run on the same inputs to compare states at keyframes.

## Consequences
- New towers and objects work at once with the real game; the emulator catches up over time.
- Server capacity must be measured per kind of eyes.
- TowerFall files never leave our server.
