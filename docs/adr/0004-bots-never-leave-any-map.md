# 0004. Bots never leave a match and play any map

- Status: Accepted (user, 2026-12-18)
- Date: 2026-12-18

## Decision
- A bot never leaves a match. If its brain fails, its seat stays with neutral buttons and the case is logged.
- A bot plays on any map, even unknown. A level is read by what is in it (tiles, blocks, dangers, chests, pickups), never by its name ([what is seen](../decor.md)). What is not known exactly is approximated.

## Consequences
- Matches always end for the player.
- A mod's or the editor's level needs nothing from its author.
