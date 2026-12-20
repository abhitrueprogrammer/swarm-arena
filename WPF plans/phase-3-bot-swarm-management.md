# Phase 3: Bot Swarm Management (`BotRunnerService` & `Arena.Bot.Core`)

## Files to Create in `src/Arena.Desktop/`
- `Models/EntityControlMode.cs`: `enum EntityControlMode { Bot, Paused }` *(extended with `Manual` in Phase 6)*
- `Models/StrategyDescriptor.cs`: `sealed record StrategyDescriptor(string Id, string DisplayName, string Source, Func<IEntityStrategy> Create)`
- `Models/OwnedEntityState.cs`
- `Services/StrategyRegistry.cs`
- `Services/BotRunnerService.cs`
- `ViewModels/EntityRosterViewModel.cs`
- `Views/Controls/EntityRosterView.xaml` / `.cs`
- `Converters/ControlModeToVisibilityConverter.cs` (or bind roster card visibility/HP bar colors directly via `DataTrigger`s / ViewModel `Brush` properties)

## Implementation Steps

1. **`BotRunnerService`** (builds on Phase 0.1's `EntityOrchestrator`)
   - Subscribes to `ArenaConnectionService` ticks using **two separate channels** (matching `Arena.Server` and `TickStateCoalescer` so slow ticks never drop events): `Channel.CreateBounded<GridSnapshot>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true })` for the latest board snapshot, and `Channel.CreateUnbounded<IReadOnlyList<Event>>(new UnboundedChannelOptions { SingleReader = true })` (or bounded `500` with `DropOldest` for a hard cap) for events.
   - Background `Task` loop reads the latest `GridSnapshot`, drains all queued event batches, and calls `EntityOrchestrator.NextDecisions(grid, events)` off the UI thread.
   - Entities set to `Paused` (or `Manual` in Phase 6) have their strategy removed via `EntityOrchestrator.RemoveStrategy(entityId)` so `EntityOrchestrator` skips them with zero console output.
   - Pass an `onStrategyError` callback into `EntityOrchestrator(playerId, onStrategyError)` so any strategy exception removes/pauses only that entity (`ControlMode = EntityControlMode.Paused`) and emits a fault notification (surfaced in Phase 4 `EventFeedViewModel`).
   - Dispatch resulting `MoveDecision`, `AttackDecision`, `SkipDecision` via `IArenaConnectionService`.

2. **`StrategyRegistry`**
   - Register built-in `StrategyDescriptor` items on startup:
     - `("hunter", "Hunter", "BuiltIn", () => new HunterStrategy())`
     - `("random-walker", "Random Walker", "BuiltIn", () => new RandomWalkerStrategy())`
   - Expose `IReadOnlyList<StrategyDescriptor> Strategies`, `TryGet(string id, out StrategyDescriptor)`, and `CreateInstance(string strategyId)`.
   - Always instantiate a **fresh** `IEntityStrategy` per entity (`Create()`) so future stateful strategies never share state across entities.
   - Support runtime `Register(StrategyDescriptor)` / `Unregister(string id)` (raising `StrategiesChanged`) so future user presets/scripts plug directly into UI lists.

3. **`OwnedEntityState`**
   - Observable properties: `EntityId`, `X`, `Y`, `Health`, `AttackPower`, `Kills`, `Deaths`, `IsAlive`, `DiedAtTick`, `RespawnSecondsRemaining` (computed as `Math.Max(0, (DiedAtTick + 60 - snapshot.Tick) / 20.0)` using `GridSnapshot.Tick`), `ControlMode` (`Bot | Paused`), `StrategyId` (e.g., `"hunter"`), `LastFaultMessage`.

4. **`EntityRosterViewModel` Reconciliation Rules**
   - `MaxOwnedEntities = 10` (matches `ArenaObject.MaxEntitiesPerPlayer = 10`).
   - **Critical server behavior**: `ArenaObject.Mark0HealthEntitiesAsDead()` removes dead entities from `Grid`, so `GridSnapshot.Entities` only contains **living** entities.
   - Reconcile per consumed tick:
     - Update/add living owned entities from `GridSnapshot.Entities.Where(e => e.PlayerId == LocalPlayerId)`.
     - On `EntityJoined` where `e.PlayerId == LocalPlayerId`: add entry (default `ControlMode = Bot`, `StrategyId = defaultStrategyId`) and push strategy into `BotRunnerService`.
     - On `EntityDeathEvent` where `e.VictimPlayerId == LocalPlayerId`: mark matching `OwnedEntityState` `IsAlive = false`, `DiedAtTick = e.Tick`, increment `Deaths` / start 60-tick (`3.0s`) countdown.
     - On `EntityRespawned` where `OwnedEntities` contains `e.EntityId`: mark `IsAlive = true`, update `(X, Y)`, clear `DiedAtTick`. *(Note: `EntityRespawned` carries `EntityId`, not `PlayerId`, so match against tracked owned entity IDs.)*
     - On `EntityRemoved`: remove matching entity from roster and call `BotRunnerService.RemoveEntity(e.EntityId)` (which calls `EntityOrchestrator.RemoveStrategy(entityId)`).
     - On `MatchEnded`: reset match stats/timers (`Kills`, `Deaths`, `Health = 100`, `IsAlive = true`, `DiedAtTick = null`, `RespawnSecondsRemaining = 0`) while keeping existing `OwnedEntities` and their assigned `BotRunnerService` strategies (`ArenaObject.ResetBoard()` only resets `_grid` and entity stats — it keeps `_entities` and `StartMatch()` re-places them on the next tick with no new `EntityJoined` events).
     - On SignalR `Reconnected`: reconcile owned entities from the first incoming `GridSnapshot` (`Entities.Where(e => e.PlayerId == LocalPlayerId)`) and re-sync `BotRunnerService` strategies.

5. **`EntityRosterView.xaml` & Commands**
   - Header showing `MY SWARM ({OwnedCount} / 10)`.
   - Buttons: `Spawn 1` (disabled if `OwnedCount >= 10` or disconnected or Spectator mode) and `Fill to 10` (loops `SpawnEntityAsync` for `10 - OwnedCount`).
   - Bulk bar: selector for `<Registered Strategy> | Paused` + `Apply to All`, plus global `Pause All Bots` / `Resume All` toggle.
   - Per-entity card list: Entity `#Id`, `(X, Y)`, HP bar (`Health/100`), `K/D`, live `DEAD X.Xs` badge when respawning, mode/strategy ComboBox bound to `AvailableModesAndStrategies` (built dynamically from `Paused` and `StrategyRegistry.Strategies`).
   - Clicking a card updates `ArenaViewModel.SelectedEntityId`; clicking an owned entity on `ArenaGridCanvas` highlights its card in the roster.

6. **Unit Tests in `tests/Arena.Desktop.Tests/`**
   - `BotRunnerServiceTests`: verifies `Paused` entities are skipped and a throwing `IEntityStrategy` pauses only that entity.
   - `EntityRosterViewModelTests`: enforces 10-entity cap, reconciles `EntityJoined` → `EntityDeathEvent` (3.0s countdown, absent from `GridSnapshot`) → `EntityRespawned` → `EntityRemoved`, and pushes fresh per-entity instances on strategy swap.

## Verification
- `dotnet test tests/Arena.Desktop.Tests` passes `BotRunnerServiceTests` and `EntityRosterViewModelTests`.
- Run `Arena.Desktop` against `Arena.Server` + `Arena.Bot.Worker`: click `Fill to 10`, verify 10 entities spawn, mix `Hunter` and `Random Walker`, hot-swap strategies mid-match without stutter, pause/resume all bots, and confirm dead entity 3.0s respawn countdown matches actual board respawn.
