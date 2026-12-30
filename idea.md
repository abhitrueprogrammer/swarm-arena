# Ideas

Ideas that I thought were cool and asked LLM to add to this file to review layer.

---

## Priority Ideas

### 1. Coordinated 10-Bot Squads (`IPlayerStrategy`)

#### Minimal Non-Breaking Architecture
- **New interface** `src/Arena.Bot.Core/Strats/IPlayerStrategy.cs`:
  ```csharp
  namespace Arena.Bot.Core;

  public sealed record SquadContext(
      int PlayerId,
      GridSnapshot Snapshot,
      IReadOnlyList<Event> Events,
      IReadOnlyList<EntitySnapshot> OwnedLivingEntities,
      IReadOnlyList<EntitySnapshot> EnemyLivingEntities);

  public interface IPlayerStrategy
  {
      IReadOnlyList<BotDecision> DecideSquad(SquadContext context);
  }
  ```
- **Optional slot in `EntityOrchestrator`:** add `private IPlayerStrategy? _squadStrategy;` and `SetSquadStrategy(IPlayerStrategy? strategy)`. In `NextDecisions(snapshot, events)`, if set, run `DecideSquad(context)` in one pass (wrapped in `try/catch` calling `onStrategyError`); otherwise run the existing per-entity `_strategies` loop unchanged. Keep returning only `MoveDecision`, `AttackDecision`, or `SkipDecision`.
- **Desktop UI wiring:** add squad descriptors (with `Description`) in `StrategyRegistry` (or a sibling `SquadStrategyRegistry`) and a compact squad selector in `EntityRosterView` / `MainWindowViewModel` calling `BotRunnerService.SetSquadStrategy(strategyId)` (cleared when `"None (Individual)"` is selected).
- **Shared helper (`SquadMovePlanner`):**
  - Ignore ticks `<= _lastPlannedTick`; wipe state on `MatchEnded`/`MatchStarted` or tick rewind; rebuild role assignments when an entity's `Deaths` changes or entities join/leave.
  - Conflict-free move reservation: iterate proposals in deterministic order (`RolePriority`, then `EntityId`), considering only empty-in-snapshot in-bounds tiles; record chosen destinations in a `HashSet<(int X, int Y)>` so later bots pick their next-best candidate or `SkipDecision`. Zero friendly collisions, swaps, or chain blocks.

#### The 5 Squad Formations
1. **Checkerboard Swarm** (`checkerboard-swarm`) — *10 bots: 1 virtual center, 6 edge, 4 core*
   - All allies sit on the same colour `(x + y) % 2`. Shifting the entire formation 1 cardinal tile flips every bot onto the opposite colour simultaneously — zero blocked ally moves. Engulf enemies in internal gaps and strike simultaneously.
   - *Counters:* `PiercingLance`, `WhirlwindBlade`, `ReflectShield` divers, `move-blocker` blocking the leading edge.
2. **Shield + Sniper Pairs** (`shield-sniper-pairs`) — *5 dynamic `(shield, lancer)` pairs*
   - Shields hold the front (`ReflectShield` / `RepairKit`); Lancers stand directly behind (`PiercingLance`) firing through their partner with zero friendly fire. Survivors dynamically re-pair when a partner dies.
   - *Counters:* Flanking from the sides / forcing turns.
3. **Rotating Ring** (`rotating-ring`) — *10 bots on a 20-tile perimeter loop + 1 dynamic courier*
   - Alternating occupied/empty tiles let all 10 bots advance simultaneously every tick (no chain-blocking). The enemy-facing arc attacks; damaged bots rotate away while a courier fetches `RepairKit`s.
   - *Counters:* A `move-blocker` occupying an empty gap stalls the rotation.
4. **Power-Up Guard** (`powerup-guard`) — *4 guards per contested pickup, 1 claimant, remaining flankers*
   - Guards hold the cardinal tiles around an active power-up without picking it up (and contest arming `ShockwaveCore` tiles until countdown hits `0`). Only the designated claimant (wounded bot for `RepairKit`, unbuffed bot for timed buffs) collects it.
   - *Counters:* Stalling until the `200`-tick TTL expires.
5. **Corner Lockdown** (`corner-lockdown`) — *toggleable endgame modifier for any squad*
   - Normal offense while behind or early. When ahead on `Kills` late in the match (e.g. `tick >= 4800`, last 60 s), collapse into a `4-3-2-1` right triangle in the nearest safe corner. Inner rows fire through front rows with `PiercingLance`; deepest 3 bots wait as fresh replacements.
   - *Counters:* `PiercingLance` / `ShockwaveCore` blasts on the exposed cluster.

#### Recommended Matchups
| Matchup | Lineup A | Lineup B |
|---|---|---|
| **Skirmish vs Swarm** | `4 × pre-fire-kiter` + `3 × even-step-evader` + `3 × move-blocker` | `Checkerboard Swarm` (10 bots) |
| **Pickup Siege** | `Power-Up Guard` (10 bots) | `5 × move-blocker` + `5 × pre-fire-kiter` |
| **Pairs vs Ring** | `Shield + Sniper Pairs` (+ `Corner Lockdown`) | `Rotating Ring` (10 bots) |

---

## Nice-to-Have Ideas

### `UserSettingsService`
- Why not done: other than email/server remember other things shouldn't be persisted
- Create `src/Arena.Desktop/Models/UserSettings.cs` and `src/Arena.Desktop/Services/UserSettingsService.cs`.
- Persist non-sensitive JSON settings to `%LocalAppData%\HeadlessArena\settings.json` using atomic write (temp file + `File.Move(..., overwrite: true)`), falling back to defaults on corrupt JSON:
  - `LastServerUrl`
  - `LastEmail` (**never** persist passwords or refresh tokens)
  - `DefaultStrategyId`
  - `ShowHealthBars`, `ShowVisualEffects`, `AutoScrollEventFeed` (plus `HoldToMoveEnabled` / `ShowCoordinates` if added later)
- Load on startup (`App.xaml.cs` / `LoginViewModel`); save on change and clean shutdown.
- Tests (`tests/Arena.Desktop.Tests/UserSettingsServiceTests.cs`): round-trip save/load in temp dir, fallback on corrupt JSON, password never serialized.

### JSON / Configurable & User-Codable Strategies
- JSON is restrictive, Rosyln is too complicated for v1.0
- Store user presets/scripts under `%LocalAppData%\HeadlessArena\strategies\`.
- Add a JSON/UI-driven `ConfigurableStrategy : IEntityStrategy` (target priority, retreat HP threshold, kite distance).
- Optional later step: Roslyn C# / collectible `AssemblyLoadContext` / sandboxed script loader registering dynamic `StrategyDescriptor` entries into `StrategyRegistry` with hot-reload.
- **Prerequisite before exposing `Arena.Bot.Core` as a public SDK:** normalize global namespaces (`EntityContext`, `EntityOrchestrator`, `Direction`) and add per-strategy execution timeout/watchdog guards on top of `EntityOrchestrator`'s `ConcurrentDictionary` + `try/catch` isolation.

### Manual Control
- Why not done: ticks are too fast
- Extend `EntityControlMode` (`Bot`, `Manual`, `Paused`). `BotRunnerService` removes any entity switched to `Manual` via `EntityOrchestrator.RemoveStrategy(entityId)` so AI never overwrites human input (`TickCommands.Collapse` is last-action-wins per 50 ms tick).
- Window-level `PreviewKeyDown` controller (`ManualInputController`, ignoring input when focus is in a `TextBox`/`ComboBox`):
  - `W/A/S/D` or Arrow keys: `MoveAsync(selectedId, dir)`
  - `Shift` + direction: `AttackAsync(selectedId, dir)`
  - `Space`: `SkipAsync(selectedId)`
  - `Tab` / `Shift+Tab`: cycle `SelectedEntityId` through alive owned entities
  - `D1`–`D9`, `D0`: select owned entity index `0..9`
- Rate-limit manual dispatch to min `50 ms` per entity (don't flood SignalR on OS key repeat). Optional `HoldToMoveEnabled` setting buffers the latest held direction and emits at most 1 command per tick.
- Bottom selected-entity inspector: read-only stats for enemies/null; quick `Switch to Manual` button for alive owned bots when connected and not in Spectator mode.
- Tests (`tests/Arena.Desktop.Tests/ManualInputTests.cs`): key mappings, ignoring null/dead/enemy/non-Manual entities, `< 50 ms` throttling.

---

## More Gameplay & Visual Ideas

### 1-Click 10-Bot Solo Loadout Presets
Works with existing `IEntityStrategy` bots (no `IPlayerStrategy` required):
- **Kiting & Blocking:** `4 × pre-fire-kiter` + `3 × even-step-evader` + `3 × move-blocker`
- **Pack & Finish:** `4 × surround-pack` + `2 × powerup-denier` + `2 × low-hp-finisher` + `2 × vendetta-chaser`
- **Buffed Frontline:** `4 × reflect-tank` + `4 × rail-sniper` + `2 × move-blocker`

### Arena Rule Tweaks
- **Collision damage:** contested moves deal `5 HP` to all colliding movers (makes `move-blocker` lethal).
- **Respawn telegraph:** render the chosen spawn tile 1 s early (allows coordinated spawn traps).
- **Leader Crown:** top killer wears a visible crown and awards `2` kills on death.
- **Dash / Shove power-ups:** 2-tile move (counters `pre-fire-kiter` & `even-step-evader`) and 1-tile knockback (breaks `Checkerboard Swarm` & `Rotating Ring`). *(Keep `Haste` deferred — breaks single-step `FindContestedTiles`.)*
- **Friendly-fire review:** regular melee attacks between same-player bots currently deal damage (only kill credit is blocked); power-up AoE/beam/reflect hit enemies only.

### Renderer & Snapshot Ideas
- **Coordinate rulers:** `ShowCoordinates` toggle + cached `0..Width-1` / `0..Height-1` edge coordinate labels (`#475569`, invalidated on `OnDpiChanged`), persisted in `UserSettings`.
- **Smooth movement interpolation** between 20 Hz snapshots (currently discrete tile updates).
- **Variable `MaxHealth` on `GridSnapshot`** (currently relies on `GameRules.MaxHealth` constant in renderer).

---

## Server & Platform Ideas

- **Per-bot despawn (`DisconnectEntity`)** — expose `DisconnectEntity(int entityId)` on `ArenaHub` wired to the existing `DisconnectCommand` so individual bots can be despawned from the WPF roster.
- **Anonymous read-only `/SpectatorHub`** — `SpectatorHub : Hub<IArenaClient>` with no `[Authorize]` and no command methods (`SpawnEntity`/`Move`/`Attack`/`Skip`), fed by `ArenaBroadcaster` and `LeaderboardBroadcaster` so unauthenticated viewers get live 20 Hz updates without relaxing auth on `ArenaHub`.
- **`MessagePack` SignalR protocol** — enable on both `Arena.Server` and `Arena.Client`'s `ArenaConnectionService` if payload optimization is needed (keep JSON until then for debugging and `[JsonPolymorphic]` compatibility).
- **Expose `MatchDurationTicks` from server** — add to `MatchStarted` / `GridSnapshot` so clients don't hardcode `6000` if non-default match durations are ever used.
- **Explicit immediate disconnect on intentional logout** *(low priority)* — only worth doing if instant cleanup on logout is desired, and must only skip the 10 s grace timer when disconnecting the player's **last** active connection (so logging out of `Arena.Desktop` doesn't kill a co-connected `Arena.Bot.Worker`'s bots).
