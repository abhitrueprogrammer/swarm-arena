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
   - Subscribes to `ArenaConnectionService.TickReceived` and reuses a second `TickStateCoalescer` instance paired with `SemaphoreSlim(0, 1)` (async `AutoResetEvent` doorbell woken only when `Publish` returns `true`) — exact `500` individual-event cap, atomic snapshot+events handoff, and `droppedEvents` logging. Add a comment explaining why a single loop + `SemaphoreSlim(0, 1)` is used instead of a plain `TickReceived` handler (async sends can take >50 ms and overlap across ticks / `async void` hazards). Document on `EntityContext.Events` that buffered events may span multiple ticks (`e.Tick` can precede `Snapshot.Tick`).
   - Background `Task` loop waits on `await _signal.WaitAsync(ct)`, calls `_coalescer.TryConsume(...)`, and delegates to a `private Task ProcessFrameAsync(GridSnapshot grid, IReadOnlyList<Event> events, CancellationToken ct)` helper (can flip to `internal` later if tests need a direct seam).
   - Holds `private volatile EntityOrchestrator? _orchestrator;` (comment noting why: avoids stale/null references across login/logout with negligible cost at 20 Hz), snapshotted into a local variable per tick. `Reset(int playerId)` replaces `_orchestrator` (or `null` when logged out) and flushes buffered ticks via `_coalescer.TryConsume(out _, out _, out _)`.
   - Entities set to `Paused` (or `Manual` in Phase 6) have their strategy removed via `EntityOrchestrator.RemoveStrategy(entityId)` so `EntityOrchestrator` skips them with zero console output.
   - Pass an `onStrategyError` callback into `EntityOrchestrator(playerId, onStrategyError)` so any strategy exception removes/pauses only that entity and emits a fault notification (marshaled onto the UI thread by `EntityRosterViewModel`; surfaced in Phase 4 `EventFeedViewModel`).
   - Dispatch resulting `MoveDecision`, `AttackDecision`, `SkipDecision` via `IArenaConnectionService`, catching `InvalidOperationException` and `OperationCanceledException` around mid-send disconnects.
   - Implements `IAsyncDisposable` (`App.xaml.cs`'s `_serviceProvider.DisposeAsync()` disposes it automatically on exit).

2. **`StrategyRegistry`**
   - Constructor takes `IEnumerable<StrategyDescriptor>` (built-ins now; future startup-loaded JSON presets/scripts plug in without changing `BotRunnerService`, `EntityRosterViewModel`, or XAML):
     - `("hunter", "Hunter", "BuiltIn", () => new HunterStrategy())`
     - `("random-walker", "Random Walker", "BuiltIn", () => new RandomWalkerStrategy())`
   - Read-only after startup (no public `Register`, `Unregister`, or `StrategiesChanged` in Phase 3).
   - Expose `IReadOnlyList<StrategyDescriptor> Strategies`, `TryGet(string id, out StrategyDescriptor)`, and `CreateInstance(string strategyId)`.
   - Always instantiate a **fresh** `IEntityStrategy` per entity (`Create()`) so future stateful strategies never share state across entities.

3. **`OwnedEntityState`**
   - Observable properties: `EntityId`, `X`, `Y`, `Health`, `AttackPower`, `Kills`, `Deaths`, `IsAlive`, `DiedAtTick`, `RespawnSecondsRemaining` (computed as `DiedAtTick is int diedAt ? Math.Max(0, (diedAt + 60 - snapshot.Tick) / 20.0) : 0` using `GridSnapshot.Tick`, with a comment noting `Math.Clamp(..., 0, 3.0)` for later in case `Tick = 0` rollover/placeholder snapshots hit while `DiedAtTick` is still set), `ControlMode` (`Bot | Paused`), `StrategyId` (e.g., `"hunter"`), `LastFaultMessage`.

4. **`EntityRosterViewModel` Reconciliation Rules**
   - `MaxOwnedEntities = 10` (matches `ArenaObject.MaxEntitiesPerPlayer = 10`). Read `LocalPlayerId` from `ArenaViewModel.LocalPlayerId` and `IsSpectatorOnly` from `MainWindowViewModel.IsSpectatorOnly` (do not duplicate). Default strategy: `"hunter"`.
   - **Critical server behavior**: `ArenaObject.Mark0HealthEntitiesAsDead()` removes dead entities from `Grid`, so `GridSnapshot.Entities` only contains **living** entities.
   - Reconcile per consumed tick:
     - Update living owned entities from `GridSnapshot.Entities.Where(e => e.PlayerId == LocalPlayerId)` (single source of truth for `Health`, `Kills`, `Deaths`). If a living owned entity is not yet in `OwnedEntities`, add it **and** call `BotRunnerService.SetStrategy(entity.Id, DefaultStrategyId)` (expect an occasional 1-tick / 50 ms delay for brand-new entities; dead entities at connect appear once they respawn within ≤3s).
     - On `EntityJoined` where `e.PlayerId == LocalPlayerId`: decrement `_pendingSpawns` (clamped `>= 0`), add entry if missing (default `ControlMode = Bot`, `StrategyId = defaultStrategyId`), and push strategy into `BotRunnerService`.
     - On `ActionCancelled` for `"Join"`: decrement `_pendingSpawns` (clamped `>= 0`).
     - On `EntityDeathEvent` where `e.VictimPlayerId == LocalPlayerId`: mark matching `OwnedEntityState` `IsAlive = false`, `Health = 0`, `DiedAtTick = e.Tick` (do not manually increment `Deaths` — read stats from `GridSnapshot`).
     - On `EntityRespawned` where `OwnedEntities` contains `e.EntityId`: mark `IsAlive = true`, update `(X, Y)`, clear `DiedAtTick`. *(Note: `EntityRespawned` carries `EntityId`, not `PlayerId`, so match against tracked owned entity IDs.)*
     - On `EntityRemoved`: remove matching entity from roster and call `BotRunnerService.RemoveEntity(e.EntityId)` (which calls `EntityOrchestrator.RemoveStrategy(entityId)`).
     - On `MatchEnded`: reset `IsAlive = true`, `DiedAtTick = null`, `RespawnSecondsRemaining = 0` while keeping existing `OwnedEntities` and their assigned `BotRunnerService` strategies; next snapshot overwrites `Health` / `Kills` / `Deaths` (`ArenaObject.ResetBoard()` only resets `_grid` and entity stats — it keeps `_entities` and `StartMatch()` re-places them on the next tick with no new `EntityJoined` events).
     - On reconnect (`IArenaConnectionService.StateChanged` transitioning `Reconnecting → Connected`): reconcile owned entities from the next `GridSnapshot` (no separate `Reconnected` event exists on `IArenaConnectionService`). On disconnect/logout, reset `_pendingSpawns = 0`.
   - Logout / re-login cleanup: `ClearForLogout()` clears `OwnedEntities`, resets `_pendingSpawns = 0`, and calls `BotRunnerService.Reset(0)`. Wire into `MainWindowViewModel.LogoutAsync()`, and call `BotRunnerService.Reset(localPlayerId)` inside `SetLoginState(...)`.
   - Fault callback: marshal `BotRunnerService`'s `onStrategyError` callback onto the UI thread via `Application.Current?.Dispatcher.BeginInvoke(...)` (matching `MainWindowViewModel.HandleConnectionStateChanged`) before updating `LastFaultMessage` and `ControlMode = Paused`.

5. **`EntityRosterView.xaml` & Commands**
   - Header showing `MY SWARM ({OwnedCount} / 10)`.
   - Buttons: `Spawn 1` (disabled if `OwnedCount + _pendingSpawns >= 10`, disconnected, or Spectator mode; no `IsSpawning` lock so valid spawns can queue freely; decrements `_pendingSpawns` and catches errors on failed `SpawnAsync()`) and `Fill to 10` (loops `SpawnAsync()` for `10 - (OwnedCount + _pendingSpawns)`).
   - Bulk bar: `StrategyDescriptor` ComboBox (bound directly to `StrategyRegistry.Strategies`) + `Apply to All`, plus separate `Pause All Bots` / `Resume All` toggle button (pausing leaves `StrategyId` unchanged; resuming clears `LastFaultMessage = null` and calls `SetStrategy(id, entity.StrategyId)` for a fresh instance).
   - Per-entity card list: Entity `#Id`, `(X, Y)`, HP bar (`Health/100`), `K/D`, live `DEAD X.Xs` badge when respawning, fault indicator tooltip if `LastFaultMessage` is set, strategy ComboBox bound directly to `StrategyRegistry.Strategies`, and separate **Pause / Resume** toggle button.
   - Exposed as `Roster` on `MainWindowViewModel` (matching `Arena`), so `EntityRosterView` binds to `{Binding Roster}` and the top-bar `Pause All Bots` button binds to `{Binding Roster.TogglePauseAllCommand}`.
   - Clicking a card updates `ArenaViewModel.SelectedEntityId`; clicking an owned entity on `ArenaGridCanvas` highlights its card in the roster.

6. **Unit Tests in `tests/Arena.Desktop.Tests/`**
   - `BotRunnerServiceTests`: verifies `Paused` entities are skipped and a throwing `IEntityStrategy` pauses only that entity.
   - `EntityRosterViewModelTests`: enforces 10-entity cap, reconciles `EntityJoined` → `EntityDeathEvent` (3.0s countdown, absent from `GridSnapshot`) → `EntityRespawned` → `EntityRemoved`, and pushes fresh per-entity instances on strategy swap.

## Verification
- `dotnet test tests/Arena.Desktop.Tests` passes `BotRunnerServiceTests` and `EntityRosterViewModelTests`.
- Run `Arena.Desktop` against `Arena.Server` + `Arena.Bot.Worker`: click `Fill to 10`, verify 10 entities spawn, mix `Hunter` and `Random Walker`, hot-swap strategies mid-match without stutter, pause/resume all bots, and confirm dead entity 3.0s respawn countdown matches actual board respawn.
