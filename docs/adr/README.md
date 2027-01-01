# Architecture decision records

One file per decision: context, decision, consequences. A decision is changed by a new record that supersedes it. The overview is [`../architecture.md`](../architecture.md). Missing numbers were superseded by 0010 and are in the history.

| # | Decision | Status | Date |
|---|---|---|---|
| [0002](0002-bot-logic-lives-in-tfbot.md) | A bot's logic lives in its `.tfbot` file | Accepted | 2026-12-17 |
| [0004](0004-bots-never-leave-any-map.md) | Bots never leave a match and play any map | Accepted | 2026-12-18 |
| [0008](0008-tfbot-v2-portable-code.md) | `.tfbot` v2: the brain is portable, sandboxed WebAssembly code plus its data | Proposed (prototype) | 2026-12-18 |
| [0009](0009-bots-plan-ahead.md) | Bots plan ahead and choose their own thinking time | Accepted | 2026-12-18 |
| [0010](0010-local-play-only.md) | TF.Bots is for local play; its server is a separate program | Accepted | 2026-12-25 |
| [0011](0011-tfbots-server.md) | The TF.Bots server: local matches in, better bots out | Defaults proposed | 2026-12-25 |
| [0012](0012-character-in-the-file.md) | A bot's character may come in its `.tfbot` | Proposed | 2026-12-25 |
| [0013](0013-bots-in-their-own-mod.md) | The bots are in their own mod | Accepted | 2026-12-28 |
| [0014](0014-tf-bots-is-a-package.md) | TF.Bots is a package, TF.BotLoader is the code | Accepted | 2026-12-30 |
| [0015](0015-thirty-frames-of-commands.md) | Thirty frames of commands, and the game never waits | Accepted, partly done | 2026-12-30 |
| [0016](0016-protean.md) | PROTEAN, a network that evolves | Accepted | 2026-12-30 |
| [0017](0017-modules-and-end-to-end-tests.md) | Modules with a real boundary, proved by end-to-end tests | Accepted, not done yet | 2027-01-01 |
