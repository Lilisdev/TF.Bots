# 0018. CPU is an allocation

Status: accepted, not built yet (2 January 2027).

## Why

"CPU is an allocation.. it cannot be more" (user, 2/1), after "A bot can never outpass its memory or cpu" (1/1). Until now the league showed an average
measured afterwards. Every bot has seconds above it: KEPLER averages 69 million instructions a second and was seen at 487, SWIRL 340 and 537. The search
bots are limited, but in simulated frames; the networks, ECHO, NOVA, JIMMY and KEPLER are not limited at all.

## Decision

- A `.tfbot` declares one CPU allocation: millions of instructions for each second of the game. It is the number BOT LEAGUE and the site show, whatever the reaction time.
- The engine keeps one account for each seat: the work of the last 60 game frames. A bot is given what is left of its allocation, and no second of the game,
  wherever it starts, holds more. Nothing is saved up for later.
- **What is counted is the work done, not the time it took**: the same on every device, so a bot plays the same everywhere. A browser has no instruction
  counter, and neither has Windows without rights; each kind of work is counted where it is done and has one fixed price in instructions.

  | Brain | Counted |
  | --- | --- |
  | search bots | simulated frames, arrows followed in them, value network passes, path cells, and what a plan always costs |
  | TRACE, PROTEAN, ECHO | network weights used in a pass, inputs built |
  | NOVA | frames simulated, arrows looked at, guide cells |
  | JIMMY, KEPLER | graph nodes opened, frames simulated, cells looked at |
  | WebAssembly | the host's own count of instructions |

- A brain asks before it spends. Refused, it stops where it is and answers with the best it has; with nothing, the bot holds its last buttons.
- The prices come from the processor's own counter (`TFBOTS_COUNT=1`) and lean high. The counter stays the judge: no second measured on our PC may
  go above the allocation. On another processor the instructions of the same work differ a little; the count does not.
- The allocations of our bots leave room for the busiest second seen, so that they play as before. One that plays otherwise gets a new number and is rated again.
- `rules.nodes_per_second` is still read, for the files made before.

## Consequences

- WebAssembly bots have to count their instructions to be held to an allocation, which was measured to cost speed: today they are stopped by the clock alone.
- The option BOT CPU is told in the same unit.

## Checks

- End to end: in the real game, a bot that asks for more than its allocation never gets a second above it, and goes on playing.
- For each of our bots: the same rounds with and without the limit, and no second above the allocation by the processor's counter.
