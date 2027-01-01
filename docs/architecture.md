# TF.Bots: architecture

A bot is its `.tfbot` file ([ADR 0002](adr/0002-bot-logic-lives-in-tfbot.md)). The mod plays it in local matches. A separate server (`server/`) improves it. The modules we are moving to: [ADR 0017](adr/0017-modules-and-end-to-end-tests.md).

```mermaid
flowchart LR
    subgraph PC["The player's PC"]
        FILES["Bots/*.tfbot and the bots of other mods, TF.HyperfoldBots first"] --> MOD["TF.Bots, FortRise mod"]
        MOD --> SEAT["a seat's controller"] --> GAME["TowerFall, local match"]
        GAME --> LIVE["live copy of a learning bot"] --> MOD
    end
    subgraph SRV["TF.Bots server"]
        IN["matches received"] --> TRAIN["training"] --> DUEL{"beats the bot before?"}
        DUEL -->|yes| PUB["published .tfbot"]
    end
    GAME -.->|"if the player agrees"| IN
    PUB -.->|"if the player accepts"| FILES
```

| Part | Where |
|---|---|
| Format, reader, learning | `docs/tfbot.md`, `src/TfBot/` |
| Files found and chosen, registration, match results | `mod/BotFiles.cs`, `mod/TfBotsMod.cs` |
| Public surface for other mods | `mod/Core/BotApi.cs`, `src/TfBotEngine/BotSpec.cs`, `mod/BotHost.cs` |
| What the bots think with, without the game | `src/TfBotEngine/` ([ADR 0017](adr/0017-modules-and-end-to-end-tests.md)): the search, the networks, ECHO, NOVA |
| The level read for it | `mod/Core/*.Game.cs` |
| A seat's controller | `mod/Core/BotInput.cs` |
| Search | `BotSearch*.cs`, `BotSim.cs`, `BotWorld*.cs`, `BotHazards*.cs`, `BotEval.cs`, `BotValue.cs` |
| When and where plans are made | `BotBrain*.cs`, `BotWork.cs` ([ADR 0009](adr/0009-bots-plan-ahead.md)) |
| Other brains | `NeuralBot`, `EchoBot`, `CoopBrain` |
