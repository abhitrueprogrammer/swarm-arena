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
   - Countdown formula: `Math.Max(0, (DiedAtTick + 60 - snapshot.Tick) / 20.0)` (using `GridSnapshot.Tick`).
4. **`Services/StrategyRegistry.cs`**
   - Register built-in descriptors on startup:
     - `("hunter", "Hunter", "BuiltIn", () => new HunterStrategy())`
     - `("random-walker", "Random Walker", "BuiltIn", () => new RandomWalkerStrategy())`
   - Expose `IReadOnlyList<StrategyDescriptor> Strategies`, `TryGet(string id, out StrategyDescriptor? descriptor)`, and `CreateInstance(string strategyId)`.
   - Always invoke `Create()` for a **fresh** `IEntityStrategy` instance per entity (never share stateful strategy instances across bots).
   - Support runtime `Register(StrategyDescriptor)` / `Unregister(string id)` raising `StrategiesChanged`.

### Stage 1 Verification
- [ ] Project builds cleanly (`dotnet build src\Arena.Desktop\Arena.Desktop.csproj`).
- [ ] Calling `StrategyRegistry.CreateInstance("hunter")` twice returns two distinct instances.

---

## Stage 2: `BotRunnerService` + Unit Tests *(Background Loop)*

### Files to Create / Update
x. **`src/Arena.Bot.Core/EntityOrchestrator.cs`** *(small fix)*
   - Stop firing `onStrategyError` when `!_strategies.TryGetValue(...)` (or let `BotRunnerService` track paused IDs explicitly) so paused entities skip silently with zero fault spam.
2. **`src/Arena.Desktop/Services/BotRunnerService.cs`**
   - Subscribes to `IArenaConnectionService.TickReceived` and splits snapshots from events (matching `Arena.Server` and `TickStateCoalescer` so slow ticks never silently drop events):
     ```csharp
     // Latest grid only (overwrite stale frames):
     Channel.CreateBounded<GridSnapshot>(
         new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true })
     // Preserve events across skipped ticks (drain all queued batches per loop iteration):
     Channel.CreateUnbounded<IReadOnlyList<Event>>(
         new UnboundedChannelOptions { SingleReader = true })
     ```
     *(If you want a hard memory cap on the event channel too, use `BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true }`.)*
   - Background `Task` loop waits for the next `GridSnapshot`, drains all queued event batches into a list, and calls `EntityOrchestrator.NextDecisions(grid, events)` off the UI thread.
   - Methods to control individual bots:
     - `SetStrategy(int entityId, string strategyId)` → creates fresh instance via `StrategyRegistry` and calls `AssignStrategy`.
     - `PauseEntity(int entityId)` / `RemoveEntity(int entityId)` → calls `RemoveStrategy(entityId)`.
     - `Reset(int playerId)` → initializes/replaces the `EntityOrchestrator` for the logged-in player.
   - Pass an `onStrategyError` callback into `EntityOrchestrator(playerId, onStrategyError)`:
     - Auto-pauses only the faulting entity (`RemoveStrategy(entityId)`).
     - Raises a fault event/callback so `EntityRosterViewModel` sets `LastFaultMessage` + `ControlMode = Paused` (and Phase 4 `EventFeedViewModel` can display it).
   - Dispatches `MoveDecision` → `MoveAsync`, `AttackDecision` → `AttackAsync`, `SkipDecision` → `SkipAsync` via `IArenaConnectionService` (guarding against disconnected state/cancellation on shutdown).
3. **`tests/Arena.Desktop.Tests/BotRunnerServiceTests.cs`**
   - Paused entity produces no commands and does not trigger `onStrategyError`.
   - Throwing `IEntityStrategy` pauses only that entity while other bots keep producing commands.
   - Strategy swap pushes a fresh `IEntityStrategy` instance.

### Stage 2 Verification
- [ ] `dotnet test tests\Arena.Desktop.Tests\Arena.Desktop.Tests.csproj` passes `BotRunnerServiceTests`.

---

## Stage 3: `EntityRosterViewModel` + Reconciliation Tests

### Files to Create
1. **`src/Arena.Desktop/ViewModel/EntityRosterViewModel.cs`** *(inherits `ObservableObject`)*
   - Constants: `MaxOwnedEntities = 10`.
   - Properties: `OwnedEntities` (`ObservableCollection<OwnedEntityState>`), `OwnedCount`, `DefaultStrategyId`, `SelectedBulkOption`, `AllPaused`, `AvailableModesAndStrategies` (built dynamically from `StrategyRegistry.Strategies` + `Paused`).
   - Commands (`[RelayCommand]`):
     - `SpawnOneCommand` → calls `IArenaConnectionService.SpawnAsync()` (disabled if `OwnedCount >= 10`, disconnected, or `IsSpectatorOnly`).
     - `FillToTenCommand` → loops `SpawnAsync()` for `10 - OwnedCount`.
     - `ApplyToAllCommand` → applies selected strategy or `Paused` to all owned entities.
     - `TogglePauseAllCommand` → pauses or resumes all owned bots.
   - Reconcile per drained tick (UI thread, via `TickStateCoalescer` or shared tick callback from `ArenaViewModel`):
     - Update/add living owned entities from `GridSnapshot.Entities.Where(e => e.PlayerId == LocalPlayerId)`.
     - **`EntityJoined`** (`e.PlayerId == LocalPlayerId`): add `OwnedEntityState` (default `Bot` + `DefaultStrategyId`) and call `BotRunnerService.SetStrategy(...)`.
     - **`EntityDeathEvent`** (`e.VictimPlayerId == LocalPlayerId`): mark `IsAlive = false`, `Health = 0`, `DiedAtTick = e.Tick`, update `Deaths` / `RespawnSecondsRemaining` (`3.0s` countdown).
     - **`EntityRespawned`** (match by `e.EntityId` in `OwnedEntities` — event has no `PlayerId`): mark `IsAlive = true`, update `(X, Y)`, clear `DiedAtTick`.
     - **`EntityRemoved`**: remove from `OwnedEntities` and call `BotRunnerService.RemoveEntity(e.EntityId)`.
     - **`MatchEnded`**: reset match stats/timers (`Kills`, `Deaths`, `Health = 100`, `IsAlive = true`, `DiedAtTick = null`, `RespawnSecondsRemaining = 0`) while **keeping** `OwnedEntities` and their assigned `BotRunnerService` strategies (`ArenaObject.ResetBoard()` only resets `_grid` and entity stats — `_entities` carry over and `StartMatch()` re-places them next tick without emitting `EntityJoined`).
     - **SignalR `Reconnected`**: reconcile owned entities from the first incoming `GridSnapshot` and re-sync `BotRunnerService` strategies.
   - Update `RespawnSecondsRemaining` each tick while any owned entity is dead.
   - Keep `SelectedEntityId` synced with `ArenaViewModel.SelectedEntityId`.
2. **`tests/Arena.Desktop.Tests/EntityRosterViewModelTests.cs`**
   - Enforces the 10-entity cap (`SpawnOne` / `FillToTen`).
   - Reconciles full lifecycle: `EntityJoined` → `EntityDeathEvent` (absent from snapshot, `3.0s` countdown) → `EntityRespawned` → `EntityRemoved`.
   - `MatchEnded` resets stats/timers while keeping entities and strategies; `Reconnected` re-syncs from snapshot.
   - Strategy swap pushes fresh instances and updates `ControlMode`.

### Stage 3 Verification
- [ ] `dotnet test tests\Arena.Desktop.Tests\Arena.Desktop.Tests.csproj` passes `EntityRosterViewModelTests`.

---

## Stage 4: `EntityRosterView.xaml` & `MainWindow` Wiring

### Files to Create / Update
1. **`src/Arena.Desktop/Views/Controls/EntityRosterView.xaml` & `.xaml.cs`**
   - Header: `MY SWARM ({OwnedCount} / 10)`.
   - Top buttons: `Spawn 1`, `Fill to 10`.
   - Bulk bar: `<Registered Strategy> | Paused` ComboBox + `Apply to All`, plus `Pause All` / `Resume All` toggle.
   - Scrollable per-entity card list:
     - Entity `#Id`, `(X, Y)`, HP bar (`Health/100`), `K/D`
     - Live `DEAD X.Xs` badge when `!IsAlive`
     - Fault indicator tooltip if `LastFaultMessage` is set
     - Mode/strategy ComboBox bound to `AvailableModesAndStrategies`
   - Clicking a card sets `ArenaViewModel.SelectedEntityId`; selecting on `ArenaGridCanvas` highlights the matching card.
2. **`src/Arena.Desktop/MainWindow.xaml`**
   - Place `<controls:EntityRosterView .../>` inside the left column (`Grid.Column="0" Grid.ColumnSpan="2"`).
   - Wire the top-bar `Pause All Bots` button to the real command (instead of placeholder).
3. **`src/Arena.Desktop/App.xaml.cs`**
   - Register `StrategyRegistry`, `BotRunnerService`, and `EntityRosterViewModel` as singletons in DI.
   - Dispose `BotRunnerService` cleanly on exit.

### Stage 4 Manual Verification
- [ ] Run `Arena.Server` + `Arena.Bot.Worker` + `Arena.Desktop` and log in.
- [ ] Click `Spawn 1` → 1 entity spawns and immediately appears in `MY SWARM (1 / 10)` and on the grid.
- [ ] Click `Fill to 10` → spawns up to 10 total and disables `Spawn 1` / `Fill to 10`.
- [ ] Mix `Hunter` and `Random Walker`, hot-swap strategies mid-match with no UI stutter.
- [ ] Pause one bot (stops moving, no error spam) and test `Pause All` / `Resume All`.
- [ ] Wait for a bot to die → card shows `DEAD X.Xs` counting down ~3.0s, matching its actual respawn on the grid.
- [ ] Click a card → highlights entity on the grid & updates bottom bar; click an owned entity on the grid → highlights its card.
- [ ] Check logout/re-login cleans up old roster and stops old bot loop.

---

## Key Rules to Remember
- **No bot logic on the UI thread:** `BotRunnerService` reads ticks from the bounded `DropOldest` channel on a background task; `EntityRosterViewModel` updates `ObservableCollection` only on the UI thread.
- **Fresh strategy per entity:** always call `StrategyRegistry.CreateInstance(id)`—never reuse one `IEntityStrategy` instance for multiple bots.
- **Dead entities are absent from `GridSnapshot`:** drive death/respawn state from `EntityDeathEvent` and `EntityRespawned` (matching `EntityRespawned` by `EntityId`).
- **One fault must not kill the swarm:** `onStrategyError` pauses only the throwing entity.
