# Architecture decision records

One file per decision: context, decision, consequences. A decision is changed by a new record that supersedes it, never by editing history. The overview with diagrams is [`../architecture.md`](../architecture.md).

| # | Decision | Status | Date |
|---|---|---|---|
| [0001](0001-network-bots-are-rust-programs.md) | Network bots are Rust programs on our server | Accepted | 2026-12-17 |
| [0002](0002-bot-logic-lives-in-tfbot.md) | A bot's logic lives in its `.tfbot` file | Accepted | 2026-12-17 |
| [0003](0003-interchangeable-eyes.md) | The bot's "eyes" are interchangeable: Rust emulator or the real game, headless | Accepted | 2026-12-18 |
| [0004](0004-bots-never-leave-any-map.md) | Bots never leave a match and play any map | Accepted | 2026-12-18 |
| [0005](0005-saved-matches-are-tow.md) | Saved matches are `.tow` files in the TF.Replay format | Accepted | 2026-12-18 |
| [0006](0006-data-factory-two-bots-in-process.md) | Training data: two bots in one headless game, in process | Accepted | 2026-12-18 |
| [0007](0007-online-play-and-crossplay.md) | Online play: the site's own netcode, full crossplay | Accepted | 2026-12-18 |
| [0008](0008-tfbot-v2-portable-code.md) | `.tfbot` v2: the brain is portable, sandboxed WebAssembly code plus its data | Proposed (prototype) | 2026-12-18 |
| [0009](0009-bots-plan-ahead.md) | Bots plan ahead and choose their own thinking time | Accepted | 2026-12-18 |
