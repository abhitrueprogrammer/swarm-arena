# WPF Desktop Client Plan (`Arena.Wpf`)

## 1. Vision & Goals

Build a native Windows WPF desktop application (**`Arena.Wpf`**) for **HeadlessArena** (`HeadlessArena.slnx`) that serves both as a **visual command center replacing `Arena.Bot.Worker`** and as an **interactive arena viewer/manual controller**.

Specifically, the WPF client should allow a user to:
1. **Authenticate & Connect** to any `Arena.Server` instance (default `http://localhost:5030`) via `/register`, `/login`, `/refresh`, `/me`, and `/ArenaHub`.
2. **Visualize the 32×32 Arena in Real Time (20 Hz)** with smooth rendering, player color-coding, health bars, dead/respawn indicators, hit/death visual feedback, and entity inspection.
3. **Orchestrate Bot Swarms** (up to 10 entities per player) using `Arena.Bot.Core` (`EntityOrchestrator`, `HunterStrategy`, `RandomWalkerStrategy`, and future custom strategies), with **live per-entity strategy hot-swapping** and pause/resume controls.
4. **Play Manually** by selecting any owned entity and issuing `Move` / `Attack` / `Skip` commands via keyboard (WASD / Arrow keys) or mouse, seamlessly coexisting with automated bots on your remaining entities.
5. **Monitor Match & Global Telemetry** via a live Global Leaderboard (`OnLeaderboard`), derived Current Match Standings, and a filterable Event & Kill Feed (`OnTick` events + `ReceiveMessage`).

---

## 2. Current Codebase Baseline & Integration Realities

Before writing code, the implementation must account for exact details observed in the existing `net10.0` solution:

| Area | Current State in Repo | Impact on WPF Plan |
|---|---|---|
| **Target Framework** | All projects in `HeadlessArena.slnx` target `net10.0`. | `Arena.Wpf` will target `net10.0-windows` (`<UseWPF>true</UseWPF>`), allowing direct project references to `Arena.Contracts` and `Arena.Bot.Core` (`net10.0`). |
| **SignalR Hub (`ArenaHub`)** | Located at `/ArenaHub`, decorated with `[Authorize]`. Client-to-server methods: `SpawnEntity()`, `Move(int entityId, Direction)`, `Attack(int entityId, Direction)`, `Skip(int entityId)`. Server-to-client (`IArenaClient`): `OnTick(GridSnapshot grid, IReadOnlyList<Event> events)`, `ReceiveMessage(string message)`, `OnLeaderboard(LeaderboardEntry[] top5)`. | Client must attach Bearer JWT via `AccessTokenProvider`. Note that `ArenaHub` does **not** currently expose `DisconnectEntity(int entityId)` even though `DisconnectCommand` exists in `Arena.Contracts`/`Arena.Core`. |
| **Auth Endpoints (`Program.cs`)** | Uses ASP.NET Core Identity API endpoints (`/register`, `/login`, `/refresh`, etc.) plus `GET /me` (`{ username, playerId }`) and `GET /ping` (`"pong"`). Password requires length ≥ 8; lockout after 5 failed attempts; `UniqueEmail = true`. | WPF login UI needs clear validation/error surfacing for registration rules, invalid credentials, and lockout responses. `BotAuth` currently re-logs in using stored credentials; WPF should prefer `/refresh` tokens so plaintext passwords do not need long-term retention. |
| **Contracts (`Arena.Contracts`)** | `GridSnapshot` contains `Width`, `Height`, `Entities` (`EntitySnapshot`: `Id`, `PlayerId`, `X`, `Y`, `IsAlive`, `Deaths`, `Kills`, `Health`, `AttackPower`). `Event` uses `[JsonPolymorphic]` + `[JsonDerivedType]`. | **No `Tick` or `MatchId` property exists on `GridSnapshot` yet**—only events (`MatchStarted`, `MatchEnded`, `EntityJoined`, `EntityHitEvent`, etc.) carry `Tick`/`MatchId`. On mid-match connect, the UI should show tick as `"Live (awaiting event)"` until the first event arrives, and track estimated ticks locally thereafter. |
| **Namespace Quirks** | `GridSnapshot`, `EntitySnapshot`, `Command`, `BotDecision` are in `Arena.Contracts` / `Arena.Bot.Core`, while `IArenaClient`, `Event`, `LeaderboardEntry`, `Direction`, `EntityOrchestrator`, `HunterStrategy`, `RandomWalkerStrategy` are in the **global namespace**. | Use explicit namespace awareness (or thin wrapper/facade types inside `Arena.Wpf`) so XAML/ViewModels stay clean. |
| **Simulation Constants (`ArenaObject`)** | 32×32 grid, 20 Hz tick (`50 ms` `PeriodicTimer` in `ArenaWorker`), `6000` ticks per match (5 minutes), `60` ticks respawn (3 seconds), `MaxEntitiesPerPlayer = 10`, default `Health = 100`, `AttackPower = 10`. Power-ups (`PowerUpSpawned`, `PowerUpPicked`) are defined in `Events.cs` but not yet spawned in `ArenaObject.Step`. | Renderers and HUD should hardcode nothing where `GridSnapshot.Width/Height` is provided, and keep a clean extensible overlay layer ready for future power-ups. |
| **Server Dependencies** | `Arena.Server` requires Redis (`docker-compose.yml` exposes `6379:6379`) and SQLite (`app.db`). | Local dev/testing scripts and docs for `Arena.Wpf` must document starting Redis + `Arena.Server` first. |

---

## 3. Architecture & Solution Layout

### 3.1 Projects in `HeadlessArena.slnx`

1. **`src/Arena.Wpf`** (`Microsoft.NET.Sdk`, `net10.0-windows`, `<UseWPF>true</UseWPF>`, `<OutputType>WinExe</OutputType>`)
   - References: `src/Arena.Contracts`, `src/Arena.Bot.Core`
   - Packages:
     - `Microsoft.AspNetCore.SignalR.Client` (aligned with `Arena.Bot.Worker`, `10.0.14`)
     - `CommunityToolkit.Mvvm` (source-generated `[ObservableProperty]`, `[RelayCommand]`, `ObservableObject`)
     - `Microsoft.Extensions.DependencyInjection` & `Microsoft.Extensions.Http` (typed `HttpClient` for Auth/Health APIs)
2. **`tests/Arena.Wpf.Tests`** (`net10.0-windows`, `xunit`)
   - References: `src/Arena.Wpf`, `src/Arena.Contracts`, `src/Arena.Bot.Core`
   - Tests ViewModels, tick coalescing, manual command routing, local standings calculation, and auth/token refresh handling without requiring a live window handle.
3. *(Optional Follow-up)* **`src/Arena.Client`** (`net10.0`)
   - If code duplication between `Arena.Bot.Worker` (`BotAuth`) and `Arena.Wpf` grows, extract `ArenaAuthService` and `ArenaHubClient` into `Arena.Client` so both console bots and the WPF app share one transport/auth layer. Keep auth/hub services cleanly isolated in `src/Arena.Wpf/Services/` initially so existing projects remain untouched during initial delivery.

### 3.2 Directory Structure for `src/Arena.Wpf`

```text
src/Arena.Wpf/
├── Arena.Wpf.csproj
├── App.xaml / App.xaml.cs              # DI container setup, unhandled exception handling, startup window
├── appsettings.json                    # Default ServerUrl, UI tick cap, recent profiles (non-sensitive)
├── Models/
│   ├── ConnectionState.cs              # Disconnected, Authenticating, Connecting, Connected, Reconnecting
│   ├── EntityControlMode.cs            # Hunter, RandomWalker, Manual, Paused
│   ├── OwnedEntityState.cs             # UI/bot state per owned entity (strategy, respawn ETA, last action)
│   ├── MatchStandingsRow.cs            # Derived per-PlayerId kills/deaths/alive count from GridSnapshot
│   ├── EventFeedItem.cs                # Formatted event entry with severity/category & timestamp
│   └── TransientVisualEffect.cs        # Short-lived hit flash, attack slash, death/spawn burst for renderer
├── Services/
│   ├── IArenaAuthService.cs            # /ping, /register, /login, /refresh, /me, token cache
│   ├── ArenaAuthService.cs
│   ├── IArenaConnectionService.cs      # SignalR HubConnection lifecycle + IArenaClient dispatch
│   ├── ArenaConnectionService.cs
│   ├── BotRunnerService.cs             # Background tick-decision loop (never on UI thread)
│   ├── TickStateCoalescer.cs           # Lock-free / single-slot latest-snapshot buffer for UI rendering
│   ├── StrategyRegistry.cs             # Factory for IEntityStrategy + Manual/Paused modes
│   └── UserSettingsService.cs          # Persist ServerUrl, last email (not password), layout/render prefs
├── Controls/
│   └── ArenaGridCanvas.cs              # Custom FrameworkElement using OnRender(DrawingContext) for 20-60 FPS
├── ViewModels/
│   ├── MainViewModel.cs                # Orchestrates sub-VMs, connection bar, match header, hotkeys
│   ├── LoginViewModel.cs               # Server URL check, login/register form, validation
│   ├── ArenaViewModel.cs               # Latest GridSnapshot, selected entity, zoom/grid options, transient FX
│   ├── EntityRosterViewModel.cs        # Owned entities (max 10), spawn actions, per-entity strategy dropdown
│   ├── LeaderboardViewModel.cs         # Global Top-5 (from server) + Live Match Standings (from snapshot)
│   └── EventFeedViewModel.cs           # Ring-buffered feed (e.g., max 300 entries) + category filters
├── Views/
│   ├── MainWindow.xaml / .cs           # 3-column tactical dashboard + keyboard input routing
│   ├── LoginDialog.xaml / .cs          # Modal or overlay login/register dialog
│   └── Controls/                       # UserControls for Roster, Leaderboard, EventFeed, EntityInspector
├── Converters/                         # ValueConverters (Health->Brush, Bool->Visibility, Strategy->Badge)
└── Resources/
    └── DarkArenaTheme.xaml             # Brushes, typography, DataGrid/Button/ScrollBar styles
```

---

## 4. Critical Technical & Performance Design

### 4.1 Threading & 20 Hz Backpressure Architecture

`ArenaWorker` ticks every **50 ms (20 Hz)** and `HubConnection` invokes `OnTick(GridSnapshot, IReadOnlyList<Event>)` on ThreadPool threads. Naive WPF patterns (e.g., `ItemsControl` bound to 1,024 cell ViewModels or `Dispatcher.Invoke` per tick) will cause severe GC churn, UI freezes, and input lag—especially if the user drags the window or many bots are active.

```text
  SignalR HubConnection (ThreadPool)
     │
     ├── OnTick(grid, events)
     │      ├──► [1] BotRunnerService (Channel<TickFrame>, Bounded=1 DropOldest)
     │      │          └─ Runs EntityOrchestrator / strategies off UI thread
     │      │          └─ Invokes Move / Attack / Skip on HubConnection
     │      │          └─ Respects Manual / Paused override (no AI command sent)
     │      │
     │      └──► [2] TickStateCoalescer (Latest snapshot + accumulated events queue)
     │                 └─ Notifies UI thread via coalesced flag (Interlocked)
     │                    at DispatcherPriority.Render (or 30/60 Hz render timer)
     │
     ├── OnLeaderboard(top5) ──► Marshal array swap to LeaderboardViewModel
     └── ReceiveMessage(msg) ──► Marshal message append to EventFeedViewModel
```

Key rules:
1. **Never run bot strategy logic on the WPF Dispatcher thread.** `BotRunnerService` consumes ticks via a `BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest }` so bots never queue stale decisions if a tick takes slightly longer.
2. **Coalesce UI frames.** Keep an `Interlocked`/locked latest `GridSnapshot` + bounded list of unconsumed events. If the UI thread is busy resizing/dragging, intermediate snapshots are safely dropped while events (hits/deaths/joins) are still drained into the Event Feed and transient visual effect queue (capped to prevent unbounded growth).
3. **Never block `OnTick`.** Return immediately from the SignalR handler after enqueueing to `BotRunnerService` and `TickStateCoalescer`.

### 4.2 High-Performance Arena Grid Rendering (`ArenaGridCanvas`)

Instead of 1,024 XAML `Border`/`Rectangle` elements inside a `UniformGrid`:
- Subclass `FrameworkElement` as **`ArenaGridCanvas`** and override `OnRender(DrawingContext dc)`.
- Pre-allocate and **`Freeze()`** all static `Brush`, `Pen`, and `Typeface` instances (background grid lines, border, HP bar brushes, deterministic 16–32 color player palette).
- Render order per frame:
  1. **Board Background & 32×32 Grid Lines** (drawn once as crisp 1px lines with `UseLayoutRounding="True"` / `SnapsToDevicePixels="True"`).
  2. **Coordinate Labels** (optional toggle: `0..31` along top/left margins).
  3. **Entities** (iterate `GridSnapshot.Entities`):
     - Base tile/circle colored deterministically by `PlayerId % Palette.Count`.
     - **Ownership Marker**: Distinct bright outer ring / corner pip for `entity.PlayerId == LocalPlayerId`.
     - **Selection Reticle**: Pulsing or crisp cyan/gold border around `SelectedEntityId`.
     - **Health Bar**: Compact 3px bar at the bottom of the tile (green > 60, amber 25–60, red < 25).
     - **Entity ID / Strategy Glyph**: Minimal label (`#Id` + `H`/`R`/`M` badge) drawn via cached `FormattedText` when tile size ≥ 18 px.
     - **Dead Entities**: Note that `ArenaObject.Mark0HealthEntitiesAsDead()` removes dead entities from `Grid`, so `GridSnapshot` only contains living entities on the board! Therefore, to show dead/respawning entities:
       - Track owned entities (and recent `EntityDeathEvent` locations) client-side with a 60-tick (3.0 s) respawn countdown, and optionally render faint "skull/ghost" markers at death coordinates for ~1.5 s.
  4. **Transient Visual Effects** (driven by `EntityHitEvent`, `EntityDeathEvent`, `EntityJoined`, `EntityRespawned`):
     - Short-lived (~200–400 ms) red flash / directional slash line on hit, expanding ring on kill/spawn, faded out by `CompositionTarget.Rendering` or a 30/60 Hz animation loop.
- **Mouse Hit-Testing**: Override `OnMouseLeftButtonDown` / `OnMouseMove` to map `(mouseX, mouseY)` directly to grid `(tileX, tileY)` in $O(1)$, updating hover tooltip (Entity ID, Player ID, HP, Kills/Deaths) and selecting an entity on click.

### 4.3 Manual Control vs. Bot AI Arbitration

Because `TickCommands.Collapse` applies **"last action wins"** per entity within a 50 ms tick:
- Any entity set to `EntityControlMode.Manual` is **skipped** by `BotRunnerService` (`EntityOrchestrator` only runs for entities assigned an automated strategy).
- When the user presses a movement or attack key (`W/A/S/D` or `Arrow` keys to Move; `Shift + WASD/Arrows` or `Space` + direction or right-click adjacent tile to Attack) while a local alive entity is selected:
  - Immediately invoke `ArenaConnectionService.MoveAsync(selectedId, dir)` or `AttackAsync(selectedId, dir)` asynchronously.
  - Also support an optional **"Hold-to-repeat / Buffered Input"** toggle so holding `W` smoothly steps once per tick without flooding SignalR (rate-limited to at most 1 manual command per tick or on key-down + tick boundary).
- Keyboard shortcut **`Tab`** cycles selection through alive owned entities; **`1`–`0`** selects owned entities 1–10 directly; **`P`** toggles pause for all automated bots.

### 4.4 Authentication & Reconnect Flow

Improve upon `Arena.Bot.Worker/BotAuth.cs` for desktop security and UX:
- **Endpoints used**:
  - `GET /ping` → verify server reachability before login.
  - `POST /register` (`{ email, password }`) → register new account (validate password ≥ 8 chars client-side before sending; display Identity `ValidationProblemDetails` errors clearly).
  - `POST /login` (`{ email, password }`) → store `accessToken`, `refreshToken`, and `expiresIn` in memory (do **not** persist passwords to disk; optionally persist only `ServerUrl` and last `Email`).
  - `POST /refresh` (`{ refreshToken }`) → renew token cleanly inside `AccessTokenProvider` before expiration (`expiresAt - 60s`).
  - `GET /me` (Bearer token) → fetch `username` and `playerId`.
- **SignalR Resilience**:
  - Configure `.WithAutomaticReconnect()` with custom retry delays (`0s, 2s, 5s, 10s`).
  - Handle `Reconnecting`, `Reconnected`, and `Closed` events to update `ConnectionState` in the UI banner and disable spawn/action buttons cleanly while disconnected.
  - On reconnect, reconcile owned entities from the next `OnTick` `GridSnapshot` (`Entities.Where(e => e.PlayerId == LocalPlayerId)`) because the server preserves entities across brief disconnects.

---

## 5. UI / UX Layout Design

A clean, dark-mode tactical dashboard (`MinWidth="1180"`, `MinHeight="760"`):

```text
┌─────────────────────────────────────────────────────────────────────────────────┐
│ [● Connected] http://localhost:5030 | Player: bot1 (ID: 3) | Match #2 ~Tick 842 │
│ [Connect/Logout]  [Pause All Bots]  [Spectator Only: Off]          [Theme/Grid] │
├──────────────────────────┬──────────────────────────────┬───────────────────────┤
│ MY SWARM (6 / 10)        │                              │ LEADERBOARD           │
│ [+ Spawn 1] [+ Fill 10]  │                              │ [Global Top 5]        │
│                          │                              │  1. Player 3   42 pts │
│ ┌──────────────────────┐ │     32×32 ARENA CANVAS       │  2. Player 1   31 pts │
│ │ #12 (14,9) HP 80/100 │ │                              │                       │
│ │ Mode: [Hunter     ▼] │ │   (Scalable square aspect,   │ [This Match (Live)]   │
│ │ K: 4  D: 1   [Ctrl]  │ │    crisp grid, HP bars,      │  P3: 6K/2D (6 alive)  │
│ ├──────────────────────┤ │    player colors, selection  │  P2: 4K/3D (5 alive)  │
│ │ #15 (20,2) DEAD 2.1s │ │    reticle, hit/kill FX)     │                       │
│ │ Mode: [Manual     ▼] │ │                              ├───────────────────────┤
│ └──────────────────────┘ │                              │ EVENT & KILL FEED     │
│                          │                              │ [All|Mine|Kills|Err]  │
│ Bulk Set: [Hunter ▼]     │                              │ 10:35:01 #12 hit #4   │
│ [Apply to All]           │                              │ 10:35:02 #12 killed #4│
├──────────────────────────┴──────────────────────────────┴───────────────────────┤
│ MANUAL CONTROL: Selected #12 (14,9) [HP 80] | WASD: Move | Shift+WASD: Attack   │
│ [↑] [↓] [←] [→]  [⚔ Attack Mode]  [Skip] | Last Server Msg: Connected as P3     │
└─────────────────────────────────────────────────────────────────────────────────┘
```

### Key UX Details
- **Owned Entity Roster (Left Panel)**:
  - Shows `X / 10` capacity (`MaxEntitiesPerPlayer = 10`).
  - Each card shows Entity ID, `(X, Y)` coordinates, HP progress bar, Kills/Deaths, Alive vs. Respawning timer (computed from `DiedAtTick` + 60 ticks @ 20 Hz = 3.0s), and a strategy selector (`Hunter`, `Random Walker`, `Manual`, `Paused`).
  - Clicking an entity card selects it on the canvas (and vice versa).
  - Bulk toolbar: `"Spawn 1"`, `"Fill to 10"`, `"Set All -> Hunter / Random / Manual / Pause"`.
- **Selected Entity Inspector & Manual Pad (Bottom Bar)**:
  - Displays selected entity details (works for *any* entity on the grid—if enemy, shows Enemy stats read-only; if owned, enables manual D-pad / Attack directional buttons + keyboard shortcuts).
- **Leaderboard & Standings (Top-Right)**:
  - **Global Top 5**: Directly bound to `OnLeaderboard(LeaderboardEntry[])` (pushed every 2s by `LeaderboardBroadcaster`).
  - **Current Match Standings**: Computed live on the client from `GridSnapshot.Entities` grouped by `PlayerId` (Kills, Deaths, Alive Entities), updating smoothly as ticks arrive (plus a match-end summary banner when `MatchEnded` fires).
- **Event & Kill Feed (Bottom-Right)**:
  - Color-coded icons/badges for `MatchStarted`, `MatchEnded`, `EntityJoined`, `EntityHitEvent`, `EntityDeathEvent`, `EntityRespawned`, `EntityRemoved`, `ActionCancelled`, and `ReceiveMessage`.
  - Filter chips (`All`, `My Entities`, `Kills & Matches`, `Warnings/Cancelled`), auto-scroll toggle, and ring buffer capped at 300 entries to keep memory flat.

---

## 6. Phased Implementation Plan

### Phase 0: Project & Solution Scaffolding
- **Tasks**:
  - Create `src/Arena.Wpf/Arena.Wpf.csproj` (`net10.0-windows`, `UseWPF=true`) and `tests/Arena.Wpf.Tests/Arena.Wpf.Tests.csproj`.
  - Add both projects to `HeadlessArena.slnx`.
  - Install NuGet packages (`Microsoft.AspNetCore.SignalR.Client`, `CommunityToolkit.Mvvm`, `Microsoft.Extensions.DependencyInjection`, `Microsoft.Extensions.Http`).
  - Configure DI container in `App.xaml.cs` and create `Resources/DarkArenaTheme.xaml`.
- **Exit Criteria**: `dotnet build HeadlessArena.slnx` succeeds cleanly with empty shell `MainWindow`.

### Phase 1: Auth, SignalR Connection & State Pipeline
- **Tasks**:
  - Implement `ArenaAuthService` (`/ping`, `/register`, `/login`, `/refresh`, `/me`) with proper `HttpRequestException` / `ProblemDetails` error parsing.
  - Implement `ArenaConnectionService` wrapping `HubConnection` (`WithUrl` + `AccessTokenProvider`, `WithAutomaticReconnect`, `OnTick`, `OnLeaderboard`, `ReceiveMessage`, `SpawnEntityAsync`, `MoveAsync`, `AttackAsync`, `SkipAsync`).
  - Implement `TickStateCoalescer` and `BotRunnerService` (consuming `EntityOrchestrator` from `Arena.Bot.Core` off the UI thread).
  - Write unit tests in `Arena.Wpf.Tests` for `TickStateCoalescer`, `ArenaAuthService` (via mocked `HttpMessageHandler`), and `BotRunnerService` strategy filtering (`Manual`/`Paused` skipped).
- **Exit Criteria**: Unit tests pass; headless integration test or spike verifies login + SignalR `OnTick` stream against running `Arena.Server`.

### Phase 2: Login Flow & Live 32×32 Grid Renderer
- **Tasks**:
  - Build `LoginViewModel` + `LoginDialog.xaml` (Server URL + Ping status indicator, Email, `PasswordBox`, Register/Login toggle, friendly error display).
  - Build `MainWindow.xaml` 3-column shell and top status bar.
  - Build `ArenaGridCanvas` (`OnRender` with frozen brushes/pens, deterministic player colors, local player ring, HP bars, selection reticle, mouse click selection, hover tooltip).
  - Wire `TickStateCoalescer` to `ArenaViewModel` + `ArenaGridCanvas.InvalidateVisual()` at up to 30–60 FPS.
- **Exit Criteria**: User can log in, see live entities moving/fighting on the 32×32 grid (e.g., alongside an `Arena.Bot.Worker` instance), click entities to inspect them, and disconnect/reconnect cleanly.

### Phase 3: Bot Swarm Management (`Arena.Bot.Core` Integration)
- **Tasks**:
  - Build `StrategyRegistry` mapping `EntityControlMode` (`Hunter`, `RandomWalker`, `Manual`, `Paused`) to `IEntityStrategy` instances.
  - Build `EntityRosterViewModel` + `EntityRosterView.xaml`:
    - Reconcile owned entities from `GridSnapshot` and `EntityJoined`/`EntityRemoved`/`EntityDeathEvent`/`EntityRespawned` events.
    - `"Spawn 1"` and `"Fill to 10"` buttons (respecting `MaxEntitiesPerPlayer = 10`).
    - Per-entity strategy ComboBox + Bulk `"Apply to All"` + global `"Pause/Resume Bots"` toggle.
    - Dead entity respawn countdown display (`60` ticks ≈ `3.0s`).
- **Exit Criteria**: `Arena.Wpf` fully replaces `Arena.Bot.Worker`—spawns 10 bots, assigns mixed strategies, hot-swaps strategies live mid-match without stutter, and shows respawn countdowns.

### Phase 4: Interactive Manual Control
- **Tasks**:
  - Implement keyboard input handling in `MainWindow` (WASD / Arrow keys for Move, `Shift + Direction` or Attack-Mode toggle for Attack, `Space` for Skip, `Tab` / `1`–`0` for entity selection).
  - Add clickable directional pad + Attack/Move mode toggle in the bottom control bar.
  - Ensure `BotRunnerService` skips any entity in `Manual` mode, and auto-selecting a `Manual` entity prevents accidental overwrite of human input.
  - Add per-tick debouncing/coalescing for held keys so manual input feels responsive at 20 Hz without spamming the hub.
- **Exit Criteria**: Player can switch any entity to `Manual`, move it around the map with WASD/Arrows, attack adjacent enemies, and watch damage/kills register in real time.

### Phase 5: Leaderboard, Standings, Event Feed & Visual Effects
- **Tasks**:
  - Build `LeaderboardViewModel` + `LeaderboardView.xaml` showing Global Top-5 (`OnLeaderboard`) and live Current Match Standings (`PlayerId`, Kills, Deaths, Alive count).
  - Build `EventFeedViewModel` + `EventFeedView.xaml` with ring buffer (300 items), category filter pills, and clear button.
  - Add `TransientVisualEffect` rendering in `ArenaGridCanvas`:
    - Hit flash / directional strike line on `EntityHitEvent`
    - Death burst / temporary skull marker on `EntityDeathEvent`
    - Spawn/respawn pulse on `EntityJoined` / `EntityRespawned`
    - Match-ended summary toast/banner on `MatchEnded`
- **Exit Criteria**: Full match lifecycle (match start → combat FX → deaths/respawns → leaderboard updates → match end → board reset) renders cleanly with stable memory and CPU usage.

### Phase 6: Polish, Settings Persistence & Optional Server Enhancements
- **Tasks**:
  - Implement `UserSettingsService` (`%LocalAppData%\HeadlessArena\settings.json`) saving `ServerUrl`, last `Email`, default strategy preset, grid options (show coordinates, show HP bars, show FX).
  - Add optional **Read-Only Spectator Mode** (connects and watches without spawning entities).
  - Add `Arena.Wpf.Tests` coverage for all ViewModels, standings computation, event feed filtering, and input-to-command mapping.
- **Optional Non-Breaking Server Enhancements** (separate PR/follow-up to `Arena.Server` / `Arena.Contracts`):
  1. Add `DisconnectEntity(int entityId)` to `ArenaHub` (wires directly to existing `DisconnectCommand`) so users can despawn individual bots from the WPF roster.
  2. Include `Tick` and `MatchId` on `GridSnapshot` (or a `MatchState` header) so mid-match WPF joiners immediately know exact match progress.
  3. Add `GET /api/state/json` returning `ArenaStateResponse` for lightweight unauthenticated JSON spectating without requiring SignalR login.
  4. Support Power-Ups in `ArenaObject.Step` and `GridSnapshot`, then add power-up tile rendering in `ArenaGridCanvas`.
  5. If Phase 5 MessagePack is enabled on `Arena.Server`, add `Microsoft.AspNetCore.SignalR.Protocols.MessagePack` and `.AddMessagePackProtocol()` to `ArenaConnectionService`.

---

## 7. Verification & Testing Strategy

### 7.1 Automated Tests (`tests/Arena.Wpf.Tests`)
- **ViewModel Unit Tests**:
  - `EntityRosterViewModel`: enforces 10-entity cap, reconciles alive/dead/respawn countdowns from snapshots + `EntityDeathEvent`/`EntityRespawned`, updates per-entity control modes.
  - `LeaderboardViewModel`: accurately aggregates `MatchStandingsRow` from `GridSnapshot.Entities` and updates Global Top-5 on `OnLeaderboard`.
  - `EventFeedViewModel`: enforces ring-buffer cap and filter predicates (`All`, `Mine`, `Kills`, `Errors`).
  - `MainViewModel` / Manual Input: maps keys/buttons to expected `Move`/`Attack`/`Skip` hub calls only when selected entity is owned, alive, and in `Manual` mode.
- **Concurrency & Infrastructure Tests**:
  - `TickStateCoalescer`: verifies rapid producer writes coalesce to the latest snapshot while preserving events.
  - `ArenaAuthService`: mocked `HttpMessageHandler` verifying `/register`, `/login`, `/refresh` fallback, `/me` `PlayerId` parsing, and error formatting.

### 7.2 End-to-End Local Verification Checklist
1. Start Redis (`docker compose up -d` in repo root).
2. Start server (`dotnet run --project src/Arena.Server`).
3. Start one or more console opponents (`dotnet run --project src/Arena.Bot.Worker -- --Auth:Email=bot2@arena.local --Auth:Password=Passw0rd!`).
4. Launch `Arena.Wpf` (`dotnet run --project src/Arena.Wpf`):
   - Test `/ping`, register a new user (e.g., `wpf1@arena.local`), verify `PlayerId` displayed.
   - Spawn 10 entities, mix `Hunter`, `RandomWalker`, and `Manual`.
   - Control the `Manual` entity via WASD + `Shift+WASD` attack; verify `Arena.Bot.Worker` bots engage and HP/kills/deaths update in real time.
   - Drag/resize window continuously for 10 seconds to confirm no UI freeze or tick-backlog stutter.
   - Temporarily stop/restart `Arena.Server` to verify `Reconnecting` / `Disconnected` UI states behave gracefully without crashing.

---

## 8. Key Risks & Mitigations

| Risk | Mitigation |
|---|---|
| **UI thread lag from 20 Hz `Dispatcher` flooding** | Coalesce snapshots via `TickStateCoalescer` and drive rendering from a single pending render flag / `CompositionTarget.Rendering`; never use `Dispatcher.Invoke`. |
| **GC pressure in `OnRender`** | Pre-create and `Freeze()` all brushes/pens; avoid LINQ allocations inside `OnRender`; reuse geometry/effect collections. |
| **Manual vs. Bot command collision ("last action wins")** | Separate `Manual` mode cleanly in `StrategyRegistry` so `BotRunnerService` never emits decisions for manually controlled entities. |
| **Silent SignalR JSON deserialization failure on polymorphic `Event`** | Ensure `Arena.Wpf` references `Arena.Contracts` directly and uses default `System.Text.Json` Hub protocol matching `Arena.Server`; add integration smoke test receiving real `OnTick` events. |
| **Server unavailable / Redis down on startup** | Provide explicit `/ping` pre-check and actionable error banners in `LoginDialog` instead of crashing on unhandled `HttpRequestException`. |
