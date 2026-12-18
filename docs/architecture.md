# TowerFall bots: architecture

The decisions behind this page are recorded in [`adr/`](adr/README.md). In one sentence: **a bot's logic lives in its `.tfbot` file; a driver loads it, gives it eyes (the Rust emulator or the real game, headless) and sends its inputs.**

## 1. Overview

```mermaid
flowchart LR
    subgraph Bot["A bot = one .tfbot file (ADR 0002)"]
        TF[".tfbot<br/>bot.json + value network (e.g. Faucon)<br/>+ learning state"]
    end

    subgraph Local["Local Play (player's PC)"]
        MOD["TF.Bots<br/>FortRise mod"] --> CSB["C# engines<br/>(TF.Bots)"]
        CSB --> GAME1["Player's TowerFall"]
    end

    subgraph Server["Our dedicated server"]
        DRV["Rust driver<br/>tfbot-net (ADR 0001)"] --> RSB["Rust brain<br/>(brain-rs)"]
        DRV --> EYES{{"Eyes interface<br/>(ADR 0003)"}}
        EYES --> EMU["Rust emulator<br/>tfengine<br/>fast"]
        EYES --> HG["Real game, headless<br/>TowerFall + FortRise + TF.EX + TF.State<br/>exact on any tower"]
    end

    TF --> MOD
    TF --> DRV
```

## 2. Online match (ADR 0007)

```mermaid
sequenceDiagram
    participant P as Player (TF.EX PC or Hyperfold browser)
    participant MM as Our matchmaking server
    participant L as Launcher (qp-launch.sh)
    participant B as tfbot-net (bot seat)
    participant E as Eyes (emulator or headless game)

    P->>MM: Quick Play Y / joins a "… Bot" lobby
    MM->>L: QP_ROOM_ID, QP_MAP_ID, QP_BOT_RATING…
    L->>B: start with the chosen .tfbot
    B->>MM: joins the room as a player
    MM-->>P: match starts (tower, seed)
    loop every frame (240/s rollback TF.EX, 60/s lockstep Hyperfold)
        P-->>B: inputs (GGRS, WebRTC, our TURN)
        B->>E: confirmed inputs, step one frame
        E-->>B: game state
        B->>B: brain decides (about 3 ms)
        B-->>P: bot inputs
    end
    P->>MM: MatchEnded (result, checksum)
    B->>MM: MatchEnded (same result, same checksum)
    MM->>MM: ratings (Elo)
    B->>B: saves its copy as .tow (ADR 0005)
```

A bot never leaves a match (ADR 0004): if its eyes cannot follow, it stays connected with neutral input until the match ends.

## 3. The eyes interface (ADR 0003)

```mermaid
classDiagram
    class Eyes {
        <<interface>>
        +start(lobby: GameData, seed, tower, tick_rate)
        +step(confirmed_inputs[seat])
        +state() GameState
        +save() Snapshot
        +load(Snapshot)
    }
    class RustEmulator {
        tfengine
        exact where validated
        map-agnostic families elsewhere (ADR 0004)
    }
    class HeadlessGame {
        real TowerFall, no screen
        driven through a pipe
        TF.State save/load
    }
    Eyes <|.. RustEmulator
    Eyes <|.. HeadlessGame
```

## 4. Data and learning (ADR 0005, 0006)

```mermaid
flowchart LR
    ONLINE["Online matches<br/>(bot copy + page copy)"] --> TOW[(".tow files<br/>TF.Replay format")]
    FACTORY["Data factory<br/>2 bots, 1 headless game, in process<br/>brains from .tfbot"] --> TOW
    TOW --> DATA["hfm-data<br/>replay + keyframe check<br/>→ training rows"]
    DATA --> TRAIN["nnue-train"]
    TRAIN --> NET["new value network"]
    NET --> DUEL{"duels<br/>200 games × seeds 7/11<br/>confirmed on 13/17"}
    DUEL -->|stronger| SHIP["new .tfbot shipped"]
    DUEL -->|not yet| KEEP["kept, never thrown away"]
    TOW --> REPORT["hfm-report<br/>strength vs humans and bots"]
```

## 5. Where things live

| Part | Where |
|---|---|
| `.tfbot` spec, reader, TF.Bots mod, shipped bots | this repository (private) |
| Rust driver `tfbot-net`, emulator `tfengine`, data tools `hfm-data` | dedicated server, `~/hf-build/rustbot/` |
| Headless game ("real game" eyes) | dedicated server, `~/hf-build/rustbot/headless-eyes/` (prototype) |
| Matchmaking server, Quick Play launcher | TF.EX fork `mm` (`hyperfold/quickplay-elo`) |
| TF.Replay (`.tow`) | TF.EX fork, `src/replay` |
