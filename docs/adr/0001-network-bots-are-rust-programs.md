# 0001. Network bots are Rust programs on our server

- Status: Accepted (user, 2026-12-17)
- Date: 2026-12-17

## Context
A bot that plays over the network (TF.EX lobbies, Hyperfold Quick Play) needs a process that speaks the netplay protocols, keeps up with the frame rate and decides every frame. A first harness ran C# TowerFall instances as network players; it was heavy and tied a game install to each seat.

## Decision
Every bot that connects over the network is a Rust program (`tfbot-net`) on our dedicated server. It speaks the online protocols of the servers it plays on (matchmaking, signalling, rollback or lockstep input exchange); to the bot itself these are only another controller. No C# game instance is ever a network player. Bots run only on our own infrastructure (our matchmaking, our TURN); never on third-party servers, never in TF.EX Quick Match.

## Consequences
- One small binary per seat, fast decisions (about 3 ms per decision for the search bot), easy to start from the matchmaking server.
- The bot needs its own way to see the game state: see [0003](0003-interchangeable-eyes.md).
- The C# harness stays only as a reference to check states.
