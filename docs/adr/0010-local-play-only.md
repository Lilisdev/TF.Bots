# 0010. TF.Bots is for local play; its server is a separate program

- Status: Accepted (user, 2026-12-25)
- Date: 2026-12-25
- Supersedes 0001, 0003, 0005, 0006 and 0007 (network bots, their eyes, their recordings, online play), removed from this repository; they are in its history.

## Decision
- The mod plays bots in local matches (Versus and Co-op) and needs only FortRise. It names no other mod and holds nothing for one.
- Other mods may build on its public surface: `BotRegistry`, `BotHost`, the `.tfbot` format. An incompatible change there takes a new version and a note in `CHANGELOG.md`.
- The TF.Bots server receives the data of local matches, trains the bots and offers updates. It never plays.

## Consequences
- The brain kinds lost their former project's name; files that use it are still read.
