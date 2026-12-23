# Phase 3 Implementation Plan & TODO (`Arena.Desktop` — Bot Swarm Management)

Builds the **left sidebar** (`MY SWARM`) so `Arena.Desktop` can spawn, monitor, pause, and hot-swap strategies for up to 10 owned bots off the UI thread. Ordered so each stage can be built and verified before wiring the next.

---

## Already Built (Reuse — Do Not Recreate)
- **`Arena.Bot.Core`**
  - `src/Arena.Bot.Core/EntityOrchestrator.cs` (`AssignStrategy`, `RemoveStrategy`, `NextDecisions`) — global namespace, constructor `EntityOrchestrator(int playerId, Action<int, Exception>? onStrategyError = null)`
  - `src/Arena.Bot.Core/EntityDecision.cs` (`MoveDecision`, `AttackDecision`, `SkipDecision` in `Arena.Bot.Core`)
  - `src/Arena.Bot.Core/Strats/` (`IEntityStrategy`, `HunterStrategy`, `RandomWalkerStrategy`)
- **`Arena.Client`**
  - `src/Arena.Client/Services/IArenaConnectionService.cs` (`State`, `StateChanged`, `TickReceived`, `SpawnAsync`, `MoveAsync`, `AttackAsync`, `SkipAsync`)
- **`Arena.Contracts`**
  - `GridSnapshot`, `EntitySnapshot` (note: server removes dead entities from `_grid`, so `GridSnapshot.Entities` only contains **living** entities)
  - `Events.cs`: `EntityJoined`, `EntityDeathEvent`, `EntityRespawned`, `EntityRemoved`, `MatchEnded`
- **Server Constants (`src/Arena.Core/Arena.cs`)**
  - `MaxEntitiesPerPlayer = 10`
  - `RespawnTicks = 60` (`3.0s` at 20 Hz / 50 ms ticks)

---

## Stage 0: Finish Remaining Phase 2 Items *(Quick Cleanup)*
- [ ] Optional: dim `_gridPen` (`#666666` → ~`#333333`) and add `GuidelineSet` half-pixel snapping if lines look blurry.

---

## Stage 1: Models & `StrategyRegistry` *(No Threading / No UI)*

### Files to Create in `src/Arena.Desktop/`
1. **`Models/EntityControlMode.cs`**
   - `enum EntityControlMode { Bot, Paused }` *(add `Manual` in Phase 6 when input handling exists so there is no dead option in the UI)*
2. **`Models/StrategyDescriptor.cs`**
   - `sealed record StrategyDescriptor(string Id, string DisplayName, string Source, Func<IEntityStrategy> Create)`
3. **`Models/OwnedEntityState.cs`** *(inherits `ObservableObject`)*
   - `[ObservableProperty]` fields: `EntityId`, `X`, `Y`, `Health`, `AttackPower`, `Kills`, `Deaths`, `IsAlive`, `DiedAtTick` (`int?`), `RespawnSecondsRemaining` (`double`), `ControlMode` (`EntityControlMode`), `StrategyId` (`string`), `LastFaultMessage` (`string?`).
   - Countdown formula: `DiedAtTick is int diedAt ? Math.Max(0, (diedAt + 60 - snapshot.Tick) / 20.0) : 0` (using `GridSnapshot.Tick`). Add a code comment noting `Math.Clamp(..., 0, 3.0)` for later in case a `Tick = 0` rollover/placeholder snapshot is ever evaluated while `DiedAtTick` is still set.
4. **`Services/StrategyRegistry.cs`**
   - Constructor takes `IEnumerable<StrategyDescriptor>` (built-ins now; future startup-loaded JSON presets/scripts plug in without changing `BotRunnerService`, `EntityRosterViewModel`, or XAML):
     - `("hunter", "Hunter", "BuiltIn", () => new HunterStrategy())`
     - `("random-walker", "Random Walker", "BuiltIn", () => new RandomWalkerStrategy())`
   - Read-only after startup (no public `Register`, `Unregister`, or `StrategiesChanged` in Phase 3).
   - Expose `IReadOnlyList<StrategyDescriptor> Strategies`, `TryGet(string id, out StrategyDescriptor? descriptor)`, and `CreateInstance(string strategyId)`.
   - Always invoke `Create()` for a **fresh** `IEntityStrategy` instance per entity (never share stateful strategy instances across bots).

### Stage 1 Verification
- [x] Project builds cleanly (`dotnet build src\Arena.Desktop\Arena.Desktop.csproj`).
- [x] Calling `StrategyRegistry.CreateInstance("hunter")` twice returns two distinct instances.

---

## Stage 2: `BotRunnerService` + Unit Tests *(Background Loop)*

### Files to Create / Update
1. **`src/Arena.Bot.Core/EntityOrchestrator.cs`** *(small fix)*
   - Stop firing `onStrategyError` when `!_strategies.TryGetValue(...)` (or let `BotRunnerService` track paused IDs explicitly) so paused entities skip silently with zero fault spam.
2. **`src/Arena.Desktop/Services/BotRunnerService.cs`**
   - Subscribes to `IArenaConnectionService.TickReceived` and reuses a second `TickStateCoalescer` instance paired with `SemaphoreSlim(0, 1)` (acting as an async `AutoResetEvent` doorbell, woken only when `Publish` returns `true`). Gives an exact `500` individual-event cap, atomic snapshot+events handoff, and `droppedEvents` logging.
     - Add a comment explaining why a single loop + `SemaphoreSlim(0, 1)` is used instead of a plain `TickReceived` event handler: async sends can take >50 ms and overlap across ticks, whereas one loop processes frames sequentially without overlap or `async void` hazards.
     - Document on `EntityContext.Events` that buffered events may span multiple ticks (`e.Tick` can precede `Snapshot.Tick`).
   - Background `Task` loop waits on `await _signal.WaitAsync(ct)`, calls `_coalescer.TryConsume(...)`, and delegates to a `private Task ProcessFrameAsync(GridSnapshot grid, IReadOnlyList<Event> events, CancellationToken ct)` helper (keeps the loop thin; can flip to `internal` later if tests need a direct seam).
   - Hold `private volatile EntityOrchestrator? _orchestrator;` (comment noting why: avoids stale/null orchestrator references across login/logout with negligible cost at 20 Hz). Copy into a local `var orchestrator = _orchestrator;` once per tick and return if `null`.
   - Methods to control individual bots:
     - `SetStrategy(int entityId, string strategyId)` → creates fresh instance via `StrategyRegistry` and calls `AssignStrategy`.
     - `PauseEntity(int entityId)` → calls `RemoveStrategy(entityId)` (also used when an entity is removed).
     - `Reset(int playerId)` → replaces `_orchestrator` (or sets `null` when `playerId <= 0`) and flushes buffered state with a single `_coalescer.TryConsume(out _, out _, out _)` call (loop ignores wake-ups when `grid is null`).
   - Pass an `onStrategyError` callback into `EntityOrchestrator(playerId, onStrategyError)`:
     - Auto-pauses only the faulting entity (`RemoveStrategy(entityId)`).
     - Raises a fault event/callback so `EntityRosterViewModel` (marshaled onto the UI thread) sets `LastFaultMessage` + `ControlMode = Paused` (and Phase 4 `EventFeedViewModel` can display it).
   - Dispatches `MoveDecision` → `MoveAsync`, `AttackDecision` → `AttackAsync`, `SkipDecision` → `SkipAsync` via `IArenaConnectionService`, wrapping sends in `try/catch` for `InvalidOperationException` and `OperationCanceledException` so a mid-send disconnect doesn't kill the loop.
   - Implements `IAsyncDisposable` (cancels loop, unsubscribes `TickReceived`, disposes `SemaphoreSlim`); `App.xaml.cs`'s `_serviceProvider.DisposeAsync()` cleans it up automatically on exit.
3. **`tests/Arena.Desktop.Tests/BotRunnerServiceTests.cs`**
   - Paused entity produces no commands and does not trigger `onStrategyError`.
   - Throwing `IEntityStrategy` pauses only that entity while other bots keep producing commands.
   - Strategy swap pushes a fresh `IEntityStrategy` instance.

### Stage 2 Verification
- [x] `dotnet test tests\Arena.Desktop.Tests\Arena.Desktop.Tests.csproj` passes `BotRunnerServiceTests` (28/28 passed).

---

## Stage 3: `EntityRosterViewModel` + Reconciliation Tests

Build `src/Arena.Desktop/ViewModel/EntityRosterViewModel.cs` *(inherits `ObservableObject`)* and `tests/Arena.Desktop.Tests/EntityRosterViewModelTests.cs` in four small, independently testable slices:

### Stage 3a: Shell + Spawning
- [x] Create `EntityRosterViewModel.cs` with:
  - Constant: `MaxOwnedEntities = 10`.
  - External state (do **not** duplicate): read `LocalPlayerId` from `ArenaViewModel.LocalPlayerId`. Own `IsSpectatorOnly` on `EntityRosterViewModel` (do **not** inject `MainWindowViewModel`, to avoid a Stage 4 DI cycle).
  - Properties: `OwnedEntities` (`ObservableCollection<OwnedEntityState>`), `OwnedCount`, `DefaultStrategyId = "hunter"`, `SelectedBulkStrategy` (`StrategyDescriptor`), `IsSpectatorOnly` (`bool`), `Strategies` (directly from `StrategyRegistry.Strategies`), plus internal `_pendingSpawns` counter.
  - `[RelayCommand] SpawnOneCommand` → increments `_pendingSpawns`, calls `IArenaConnectionService.SpawnAsync()` (disabled if `OwnedCount + _pendingSpawns >= 10`, disconnected, or `IsSpectatorOnly`; no `IsSpawning` lock so valid spawns can queue freely; decrements on failed `SpawnAsync()` without crashing).
  - `[RelayCommand] FillToTenCommand` → loops `SpawnAsync()` for `10 - (OwnedCount + _pendingSpawns)` using the same `_pendingSpawns` tracking and error handling.
- [x] Test in `EntityRosterViewModelTests.cs`: enforces the 10-entity cap (`SpawnOne` / `FillToTen`) (18/18 passed; full suite 46/46 passed).

### Stage 3b: Strategy, Pause & Fault Handling
- [x] Add `[RelayCommand] ApplyToAllCommand` → applies selected `StrategyDescriptor` to all owned entities via `SetEntityStrategy` (fresh instance per active `Bot`-mode entity; keeps paused/faulted entities paused).
- [x] When `EntityRosterViewModel.IsSpectatorOnly` toggles **on**, suppress/pause all `BotRunnerService` command sends from this client via `BotRunnerService.IsSuppressed` (keeping each bot's `StrategyId` and `ControlMode` intact). When toggled **off**, resume active `Bot`-mode bots (clearing `LastFaultMessage = null` only on explicit per-entity resume, not automatically overriding individually paused/faulted bots).
- [x] Add `[RelayCommand] TogglePause(OwnedEntityState? entity)` (`TogglePauseCommand`) to toggle `Bot` ↔ `Paused` (preserves `StrategyId` on pause; clears `LastFaultMessage` and re-applies `StrategyId` via `BotRunnerService.SetStrategy` on resume; used by Stage 4 card bindings).
- [x] Add per-entity strategy swap helper `SetEntityStrategy(OwnedEntityState? entity, string strategyId)` (updates `StrategyId`; pushes fresh instance via `BotRunnerService.SetStrategy` only when `ControlMode == Bot`, keeping paused/faulted entities paused until resumed via `TogglePause`).
- [x] Subscribe to `BotRunnerService.StrategyFaulted` and marshal onto the UI thread via `Application.Current?.Dispatcher.BeginInvoke(...)` (matching `MainWindowViewModel.HandleConnectionStateChanged`) before setting `LastFaultMessage` and `ControlMode = Paused`.
- [x] Test in `EntityRosterViewModelTests.cs`: strategy swap pushes fresh instances, updates `ControlMode`, `TogglePause` preserves `StrategyId` and clears `LastFaultMessage` on resume, and faulting sets `LastFaultMessage` + `Paused`.

### Stage 3c: Tick & Lifecycle Event Reconciliation
- [x] Reconcile per drained tick (UI thread, via `TickStateCoalescer` or shared tick callback (event raised by arena subscribed by event) from `ArenaViewModel`):
  - Update living owned entities from `GridSnapshot.Entities.Where(e => e.PlayerId == LocalPlayerId)` (single source of truth for `Health`, `Kills`, `Deaths`). If a living owned entity is **not** already in `OwnedEntities`, add it **and** call `BotRunnerService.SetStrategy(entity.Id, DefaultStrategyId)` (note: expect an occasional 1-tick / 50 ms delay before the UI thread assigns a strategy to a brand-new entity, and dead entities at connect time won't appear until they respawn within ≤3s).
  - **`EntityJoined`** (`e.PlayerId == LocalPlayerId`): decrement `_pendingSpawns` (clamped `>= 0`), add `OwnedEntityState` (default `Bot` + `DefaultStrategyId`) if missing, and call `BotRunnerService.SetStrategy(...)`.
  - **`ActionCancelled`** (`Reason`/`CommandType` for `"Join"`): decrement `_pendingSpawns` (clamped `>= 0`).
  - **`EntityDeathEvent`** (`e.VictimPlayerId == LocalPlayerId`): mark `IsAlive = false`, `Health = 0`, `DiedAtTick = e.Tick` (do **not** manually increment `Deaths` — read stats from `GridSnapshot`).
  - **`EntityRespawned`** (match by `e.EntityId` in `OwnedEntities` — event has no `PlayerId`): mark `IsAlive = true`, update `(X, Y)`, clear `DiedAtTick`.
  - **`EntityRemoved`**: remove from `OwnedEntities` and call `BotRunnerService.PauseEntity(e.EntityId)`.
  - **`MatchEnded`**: reset `IsAlive = true`, `DiedAtTick = null`, `RespawnSecondsRemaining = 0` while **keeping** `OwnedEntities` and their assigned `BotRunnerService` strategies; next snapshot overwrites `Health` / `Kills` / `Deaths` (`ArenaObject.ResetBoard()` only resets `_grid` and entity stats — `_entities` carry over and `StartMatch()` re-places them next tick without emitting `EntityJoined`).
- [x] Update `RespawnSecondsRemaining` each tick while any owned entity is dead.
- [x] Test in `EntityRosterViewModelTests.cs`: full lifecycle (`EntityJoined` → `EntityDeathEvent` absent from snapshot with `3.0s` countdown → `EntityRespawned` → `EntityRemoved`) and `MatchEnded` reset.

### Stage 3d: Reconnect, Logout Cleanup & Selection Sync
- [x] Handle `IArenaConnectionService.StateChanged`: on `Reconnecting → Connected`, reconcile owned entities from the next `GridSnapshot` (no separate `Reconnected` event exists on `IArenaConnectionService`). On disconnect/logout, reset `_pendingSpawns = 0`.
- [x] Add `ClearForLogout()` (clears `OwnedEntities`, resets `_pendingSpawns = 0`, calls `BotRunnerService.Reset(0)`). Wire `MainWindowViewModel.LogoutAsync()` to call `Roster.ClearForLogout()`, and `MainWindowViewModel.SetLoginState(...)` to call `BotRunnerService.Reset(localPlayerId)`.
- [x] Use `ArenaViewModel.SelectedEntityId` directly via a two-way `SelectedEntityId` `DependencyProperty` on `EntityRosterView` (matching `ArenaGridCanvas`) instead of duplicating/forwarding it on `EntityRosterViewModel` — wired into the Stage 4 roster/detail card.
- [x] Test in `EntityRosterViewModelTests.cs`: reconnect re-syncs from snapshot and logout clears state / resets `_pendingSpawns`.

### Stage 3 Verification
- [x] `dotnet test tests\Arena.Desktop.Tests\Arena.Desktop.Tests.csproj` passes `EntityRosterViewModelTests`.

---

## Stage 4: `EntityRosterView.xaml` & `MainWindow` Wiring

RPG party-list layout: **compact 10-slot roster** tells you who needs attention; **one pinned fixed-height detail card** below it is where you manage the selected bot.

### Build Order
1. **Rows & selection sync** — 10 fixed rows (`SlotNumber` 1–10; `0` key = slot 10) with faint clickable empty `+ spawn` rows; two-way `SelectedEntityId` `DependencyProperty` on `EntityRosterView` bound to `Arena.SelectedEntityId` (matching `ArenaGridCanvas`).
2. **Pinned detail card** — fixed height under the list (no layout jump when switching bots); `HP`, `K/D`, `(X, Y)` on top, then strategy ComboBox + `Pause / Resume` (`Resume` when paused/faulted). Show actual `LastFaultMessage` inline when faulted; keep card open with countdown when dead (strategy swap still enabled); show `"Press 1-9 or 0 to pick a bot"` when nothing or an enemy is selected.
3. **State styling** — healthy bots stay quiet so troubled ones pop; show only one state per row in priority order:
   1. `Dead` — dimmed, countdown replaces HP bar
   2. `Faulted` — red `!`
   3. `Paused` — `⏸`, muted bar
   4. `Low HP` — bar amber, then red
   5. `Fine` — quiet green
4. **Number keys** — `1–9` select slots `1–9`, `0` selects slot `10` via `MainWindow` (ignored while focus is inside a `ComboBox` or `TextBox`).

### Files to Create / Update
1. **`src/Arena.Desktop/Views/Controls/EntityRosterView.xaml` & `.xaml.cs`**
   - Top controls (kept above and separate from single-bot card controls):
     - Header: `MY SWARM ({OwnedCount} / 10)`
     - Buttons: `Spawn 1`, `Fill to 10`
     - Bulk bar: `StrategyDescriptor` ComboBox (bound directly to `Strategies`) + **`Apply to active`** *(paused and faulted bots stay paused)*
   - Spectator mode (`IsSpectatorOnly`): hide the sidebar body or replace it with a short note while active.
   - Compact 10-slot roster (~30px/row, fixed columns so text doesn't jitter):
     - Filled row shows only: **slot number**, **HP bar / status**, **strategy name** (`TextTrimming="CharacterEllipsis"`), **single state icon** (no `EntityId`, `(X, Y)`, or `K/D`).
     - Empty slot shows as a faint clickable **`+ spawn`** row (cap of 10 is visible at a glance).
   - Pinned fixed-height detail card below the list (see Build Order #2).
   - Expose a two-way `SelectedEntityId` `DependencyProperty` on `EntityRosterView` (row click, grid click, and number key all highlight the same row, tile, and card; clicking an enemy clears the sidebar highlight and shows it in the bottom bar only).
2. **`src/Arena.Desktop/ViewModel/MainWindowViewModel.cs` & `MainWindow.xaml` & `.xaml.cs`**
   - `Roster` and `Arena` are already exposed as read-only properties on `MainWindowViewModel`.
   - Bind top-bar `Spectator Only` toggle to `{Binding Roster.IsSpectatorOnly}` (already wired).
   - Fix top-bar bindings in `MainWindow.xaml` (`{Binding Arena.LocalPlayerId}` and `{Binding Arena.MatchId}` instead of `{Binding LocalPlayerId}` / `{Binding MatchId}`).
   - Place `<controls:EntityRosterView DataContext="{Binding Roster}" SelectedEntityId="{Binding Arena.SelectedEntityId, Mode=TwoWay}" .../>` inside the left column (`Grid.Column="0" Grid.ColumnSpan="2"`).
   - Handle `1–9, 0` number keys in `MainWindow` (ignoring focus inside `ComboBox` / `TextBox`).
3. **`src/Arena.Desktop/App.xaml.cs`**
   - `StrategyRegistry`, `BotRunnerService`, and `EntityRosterViewModel` are already registered as singletons (`_serviceProvider.DisposeAsync()` disposes `BotRunnerService` on exit).

### Stage 4 Manual Verification
- [ ] Run `Arena.Server` + `Arena.Bot.Worker` + `Arena.Desktop` and log in; confirm top bar shows `LocalPlayerId` and `MatchId`.
- [ ] Click `Spawn 1` (or a faint `+ spawn` row) → bot appears in its slot (`1–10`) and on the grid.
- [ ] Click `Fill to 10` → fills remaining empty slots and disables `Spawn 1` / `Fill to 10`.
- [ ] Mix `Hunter` and `Random Walker`, use `Apply to active`, and hot-swap single-bot strategies mid-match with no UI stutter (confirm paused/faulted bots stay paused).
- [ ] Pause one bot (shows `⏸`, muted bar, stops moving, no error spam) and confirm `Spectator Only` swaps/hides sidebar and suppresses/resumes bot commands.
- [ ] Wait for a bot to die → row dims with countdown replacing HP bar, detail card stays open with countdown and strategy swap still working, matching actual board respawn.
- [ ] Trigger a strategy fault → row shows red `!`, detail card shows actual `LastFaultMessage` inline and button reads `Resume`.
- [ ] Select via row click, grid click, and `1–9` / `0` keys → all light up the same row, tile, and detail card; clicking an enemy clears sidebar highlight and shows in bottom bar only; nothing selected shows `"Press 1-9 or 0 to pick a bot"`.
- [ ] Check logout/re-login cleans up old roster and stops old bot loop.

---

## Key Rules to Remember
- **No bot logic on the UI thread:** `BotRunnerService` coalesces ticks via `TickStateCoalescer` + `SemaphoreSlim(0, 1)` on a single background loop (preventing overlapping >50 ms sends); `EntityRosterViewModel` updates `ObservableCollection` and fault state only on the UI thread.
- **Fresh strategy per entity:** always call `StrategyRegistry.CreateInstance(id)`—never reuse one `IEntityStrategy` instance for multiple bots.
- **Dead entities are absent from `GridSnapshot`:** drive death/respawn state from `EntityDeathEvent` and `EntityRespawned` (matching `EntityRespawned` by `EntityId`).
- **One fault must not kill the swarm:** `onStrategyError` pauses only the throwing entity.
