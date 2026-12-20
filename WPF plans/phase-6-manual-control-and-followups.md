# Phase 6: Optional Manual Control & Post-MVP Follow-ups

## Files to Create/Update in `src/Arena.Desktop/`
- Update `Models/EntityControlMode.cs` (`Bot, Manual, Paused`)
- `Services/ManualInputController.cs` (or inside `MainViewModel` + `MainWindow.xaml.cs`)
- Bottom bar controls in `MainWindow.xaml` (or `Views/Controls/EntityInspectorView.xaml`)
- Update `UserSettings` (`HoldToMoveEnabled`) & `EntityRosterView` mode ComboBox (`Manual`)

## Implementation Steps

1. **Manual Arbitration Rule**
   - `ArenaServer`'s `TickCommands.Collapse` applies **last action wins** per entity per 50 ms tick.
   - `BotRunnerService` removes any entity switched to `EntityControlMode.Manual` via `EntityOrchestrator.RemoveStrategy(entityId)` so AI never overwrites human input.

2. **Keyboard Bindings in `MainWindow` (`ManualInputController`)**
   - Handle `PreviewKeyDown` at window level (ignoring shortcuts when focus is inside a `TextBox` or `ComboBox` input):
     - `W` / `Up`: `Direction.Up`
     - `S` / `Down`: `Direction.Down`
     - `A` / `Left`: `Direction.Left`
     - `D` / `Right`: `Direction.Right`
     - Modifier check: `Shift` held OR `IsAttackMode` toggle active → `AttackAsync(selectedId, dir)`; otherwise `MoveAsync(selectedId, dir)`.
     - `Space`: `SkipAsync(selectedId)`.
     - `Tab` / `Shift+Tab`: cycle `SelectedEntityId` forward/backward through alive owned entities.
     - `D1`–`D9`, `D0`: select owned entity index `0..9` directly.
     - `P`: toggle global Pause/Resume for all `Bot`-mode entities.

3. **Rate-Limiting / Hold-to-Move Debounce**
   - Gate manual dispatch with a minimum interval of `50 ms` per entity (do not flood SignalR on OS key-repeat).
   - Optional `HoldToMoveEnabled`: buffer latest held direction and emit at most 1 command per 50 ms tick.

4. **Bottom Selected Entity Inspector & D-Pad UI**
   - Bind to `SelectedEntity`:
     - If enemy or null: show read-only stats (`#Id`, `PlayerId`, `(X, Y)`, `HP`, `ATK`, `K/D`) and disable manual controls.
     - If owned: show stats, quick `Switch to Manual` button, `[↑] [↓] [←] [→]` buttons, `[Attack Mode]` toggle button, and `[Skip]` button (enabled when `Connected`, `IsOwned`, `IsAlive`, `ControlMode == Manual`, and not in Spectator mode).

5. **Unit Tests in `tests/Arena.Desktop.Tests/ManualInputTests.cs`**
   - Maps `W/A/S/D` and Arrows to `MoveAsync` and `Shift`/AttackMode to `AttackAsync`.
   - Ignores commands when selected entity is null, dead, enemy-owned, or not `Manual`.
   - Verifies rapid repeated calls within `< 50 ms` are throttled.

6. **Optional Non-Breaking Server Enhancements (Separate PR)**
   - Expose `DisconnectEntity(int entityId)` on `ArenaHub` wiring to existing `DisconnectCommand` so individual bots can be despawned from the WPF roster.
   - Add `MatchId` property to `GridSnapshot` so mid-match joiners see the active match immediately (`Tick` is already added as `{ get; init; }` and stamped via `with { Tick = tick }` in `Arena.cs`).
   - Add a read-only anonymous SignalR hub `SpectatorHub : Hub<IArenaClient>` mapped at `/SpectatorHub` (no `[Authorize]`, no `SpawnEntity` / `Move` / `Attack` / `Skip` methods) for unauthenticated live spectating. Update `ArenaBroadcaster` and `LeaderboardBroadcaster` to also broadcast `OnTick` and `OnLeaderboard` to `IHubContext<SpectatorHub, IArenaClient>` so spectators receive full 20 Hz snapshots, events, and leaderboard pushes without relaxing auth on `ArenaHub`. *(Keep any HTTP `GET /api/state/json` endpoint strictly for debugging, tooling, or initial snapshot fetches—not live polling.)*
   - Spawn power-ups in `ArenaObject.Step` (using existing `PowerUpSpawned`/`PowerUpPicked` events) and add a power-up render layer to `ArenaGridCanvas`.
   - Enable `MessagePack` protocol on both `Arena.Server` and `src/Arena.Client/Services/ArenaConnectionService.cs` if payload optimization is needed.

7. **Post-MVP Follow-ups (Custom & Configurable Strategies)**
   - **Configurable & User-Codable Strategies**:
     - Store user presets/scripts under `%LocalAppData%\HeadlessArena\strategies\`.
     - Add a JSON/UI-driven `ConfigurableStrategy : IEntityStrategy` (target priority, retreat HP threshold, kite distance) and/or Roslyn C# / collectible `AssemblyLoadContext` / sandboxed script loader registering dynamic `StrategyDescriptor` entries into `StrategyRegistry` with hot-reload.
     - Before exposing `Arena.Bot.Core` as a public user SDK: normalize global namespaces (`EntityContext`, `EntityOrchestrator`, `Direction`) and add per-strategy execution timeout/watchdog guards on top of Phase 0.1's `ConcurrentDictionary` + `try/catch` isolation.
   - **Optional Coordinate Rulers (Deferred from Phase 2)**:
     - `ShowCoordinates` toggle + cached `0..Width-1` / `0..Height-1` edge coordinate labels (`#475569`, invalidated on `OnDpiChanged`), persisted in `UserSettings` if added.

## Verification
- `dotnet test HeadlessArena.slnx` passes all unit tests including `ManualInputTests`.
- Live test with `Arena.Server` + `Arena.Bot.Worker`: switch one entity to `Manual`, move/attack with `WASD` + `Shift+WASD`, confirm remaining 9 entities continue running bots autonomously.
