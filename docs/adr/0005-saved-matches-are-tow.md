# 0005. Saved matches are `.tow` files in the TF.Replay format

- Status: Accepted (user, 2026-12-18). Supersedes the HFM1 format used briefly by the Hyperfold page.
- Date: 2026-12-18

## Context
Online matches are kept for two reasons: training data, and measuring the bots' strength against humans and bots. TF.EX's replay mod (TF.Replay) already has a format that the game can play back, seek and take over.

## Decision
Every saved match is a `.tow` file in the TF.Replay format: MessagePack (MessagePack-CSharp 2.5, `Lz4BlockArray` compression) of `Replay { Informations: ReplayInfo, Record: List<Record> }`, version V9; inputs flat, 16 integers per seat in seat order; TF.State state bytes on keyframes; `Frame` per record; `TickRate` 240 (TF.EX) or 60 (Hyperfold). Written by the online bot (its own copy, also when the opponent is a TF.EX PC client that records nothing), by the Hyperfold page and by the headless game.

## Consequences
- Any saved match can be watched in the game.
- The training tools read `.tow` and check the replay against every recorded keyframe state.
- The HFM1 files already saved stay readable.
