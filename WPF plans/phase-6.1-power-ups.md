# Phase 6.1: Power-Ups (`Arena.Contracts` / `Arena.Core` / `Arena.Desktop`)

Implements deterministic, tick-driven power-ups on the 32×32 arena (replaces the placeholder comment in `Arena.cs` and the stale unused event records in `Events.cs`).

## Design Verdict Summary

Evaluated proposals from `codex / gpt-6-luna` and `antigravity / gemini-4-hydrogen` against this repo's rules (20 Hz / 50 ms single-threaded loop, deterministic seeded RNG, immutable snapshots, 3 cardinal bot decisions, 10-bot swarms on an open grid).

### Power-Up Ideas

| Idea | Source | Verdict | Rationale |
|---|---|---|---|
| **Repair Kit** (+30 HP instant, cap 100) | Both (`+25` vs `+30`) | **Accepted (MVP)** | Core roadmap item. `+30` beats `+25` on hit breakpoints: at AP=10 restores 3 full hits; at AP=25, `50→80` survives 3 hits (vs `75` dying in 3) and `25→55` survives 2 (vs `50` dying in 2). No buff slot used. |
| **Overcharge / Overdrive** (2× `AttackPower`, 40 ticks / 2.0 s) | Both | **Accepted (MVP)** | Core roadmap item. Updating `Entity.AttackPower` directly lets even naive bots reading `enemy.AttackPower` react immediately. (Tune watch if AP=25 is ever adopted: 50 dmg = 2-hit kill.) |
| **Static Plating** (50% reflect, 50 ticks / 2.5 s) | Gemini Hydrogen | **Accepted (MVP)** | Punishes blind `AttackNearestEnemy` scripts and creates real target-switching counterplay on a bot grid. Non-recursive reflect keeps Phase 3 simple and uses Phase 4's unified death/kill-credit path. |
| **Rail Lance** (2-tile cardinal attack, 60 ticks / 3.0 s) | Gemini Hydrogen | **Accepted (MVP)** | Zero new commands; breaks pure 1-tile bumping on a flat no-terrain grid; fires over allied frontliners with no friendly fire. Clean diagonal/flanking counterplay. |
| **Guard Plate** (40% damage reduction, 40 ticks) | Codex | **Deferred (Maybe Later)** | Solid and simple, but overlaps Static Plating's defensive role. Keep as a drop-in swap if Static Plating proves too punishing or noisy in live 10v10 testing. |
| **Nova Core** (instant 5×5 AoE on pickup) | Gemini Hydrogen | **Deferred (Maybe Later)** | Fun anti-deathball objective, but adds a pending-AoE queue between Phase 2 and Phase 3 and risks random-spawn blowouts. Revisit in Phase 6.2 with a telegraphed or contested center spawn. |
| **Haste** (+1 extra cardinal tile/tick, 20 ticks) | Codex | **Rejected** | Breaks single-step `FindContestedTiles` / `IsValidMovementCommand` invariants (mid-path collisions, crossing paths, mid-path pickups) and hurts melee alignment for simple bots. |

### System-Rule Decisions

| Clash | Decision | Rationale |
|---|---|---|
| **Pickup timing** (Phase 2 vs Phase 5) | **Phase 2 (immediately after Movement)** | Prevents bots from dying on top of a Repair Kit or Static Plating on the pickup tick. Duration buffs initialize to `Duration + 1` in Phase 2 so Phase 5's decrement publishes the exact full `Duration` in `GridSnapshot`. |
| **Buff slots** (single vs list) | **Single slot** (`ActiveBuff` + `BuffTicksRemaining`) | Flat, allocation-free `EntitySnapshot`; forces tactical choice; prevents raid-boss stacking (e.g. Overcharge + Static Plating + Rail Lance at once). Instant `RepairKit` never overwrites the slot. |
| **Stacking vs replacing** | **Same buff refreshes; different buff replaces** | Simple, readable, zero stacking math. Replacing `Overcharge` immediately restores `BaseAttackPower`. |
| **Heal amount** (`+25` vs `+30`) | **`+30 HP`** (capped at 100) | Strictly cleaner hit breakpoints under both AP=10 and AP=25 with zero extra code. |
| **Active cap & TTL** (8/no TTL vs 4/300) | **Max `4` active, `300`-tick (15 s) TTL** | Prevents corner clutter on a 32×32 map and keeps spawns contested. Spawn cadence is every `60` ticks (3 s), skipped when cap is hit (at `100` ticks with a `300`-tick TTL and expire-before-spawn, active count capped at 3). |
| **Defensive buff** (DR vs reflect) | **Static Plating (50% reflect)** | More tactical counterplay against rule-based bots than passive DR; Guard Plate stays as fallback. |
| **Base `AttackPower`** (code `10` vs roadmap `25`) | **Keep `10` for Phase 6.1 (explicit decision note)** | Do **not** silently change `AttackPower` in a power-up PR — it would break existing `CombatTests` / `DeathAndKillTests` and shift baselines. Extract `Entity.BaseAttackPower = 10` so a future AP=25 decision is a clean, isolated 1-line PR with Overcharge re-tuning (e.g., 30 ticks or +15 flat). |

### Final MVP Power-Up Table

| Type | Effect | Duration | AP=10 | AP=25 (if adopted later) |
|---|---|---|---|---|
| `RepairKit` (1) | Instant heal, capped at 100 HP | Instant | `+30 HP` (3 hits) | `+30 HP` (breaks 2- and 3-hit breakpoints) |
| `Overcharge` (2) | 2× `AttackPower` | 40 ticks (2.0 s) | `20` dmg (5-hit kill) | `50` dmg (2-hit kill — re-tune watch) |
| `StaticPlating` (3) | Reflect `ceil(damage / 2)` = `(damage + 1) / 2` to melee/lance attacker; non-recursive | 50 ticks (2.5 s) | `5` reflect (`10` vs Overcharge) | `13` reflect (`25` vs Overcharge) |
| `RailLance` (4) | `AttackCommand` hits first alive enemy at distance 1 or 2 in cardinal `Direction` (skips empty/allied tiles) | 60 ticks (3.0 s) | `10` dmg (`20` N/A; single slot) | `25` dmg |

---

## Files to Create/Update

- `src/Arena.Contracts/PowerUp.cs` *(new)* — `PowerUpType` enum and `PowerUpSnapshot` immutable record.
- `src/Arena.Contracts/Entity.cs` — `BaseAttackPower` constant, `ActiveBuff` / `BuffTicksRemaining`, buff apply/clear/tick helpers, `Heal(int)`, reset buffs in `Respawn()` and `ResetEntityStats()`.
- `src/Arena.Contracts/Events.cs` — replace stale `PowerUpSpawned` / `PowerUpPicked` records with `int` IDs, `PowerUpType`, and tick constructors; add `PowerUpExpired`.
- `src/Arena.Contracts/GridSnapshot.cs` — add optional `PowerUps` list to `GridSnapshot` and optional `ActiveBuff` / `BuffTicksRemaining` to `EntitySnapshot` (preserving existing constructor call sites).
- `src/Arena.Contracts/Grid.cs` — pass `entity.ActiveBuff` / `entity.BuffTicksRemaining` in `CreateSnapshot()`.
- `src/Arena.Core/Arena.cs` — power-up list, spawn/TTL constants, Phase 2 pickup resolution, Phase 3 `RailLance` targeting + `StaticPlating` non-recursive reflect, Phase 5 buff tick-down / expiry / spawn, power-up-free cell selection for joins/respawns/spawns, reset cleanup.
- `src/Arena.Desktop/Controls/ArenaGridCanvas.cs` — minimal power-up icon layer, subtle entity buff indicator ring, and power-up hover tooltip.
- `src/Arena.Desktop/ViewModel/EventFeedViewModel.cs` — format `PowerUpSpawned`, `PowerUpPicked`, and `PowerUpExpired` (replacing the `"_ => -"` fallback for those types).
- `tests/Arena.Core.Tests/PowerUpTests.cs` *(new)* — deterministic unit tests covering every power-up, edge case, cap/TTL, death/reset, and replay determinism.
- `src/Arena.Bot.Core/` *(optional follow-up PR)* — helper utilities/strategies that chase `RepairKit` at low HP, prioritize `Overcharge` / `RailLance`, or avoid blindly attacking `StaticPlating`.

---

## Implementation Steps

### 1. Contracts (`src/Arena.Contracts/`)

1. **Create `src/Arena.Contracts/PowerUp.cs`:**
   ```csharp
   namespace Arena.Contracts;

   public enum PowerUpType
   {
       None = 0,
       RepairKit = 1,
       Overcharge = 2,
       StaticPlating = 3,
       RailLance = 4
   }

   public sealed record PowerUpSnapshot(
       int Id,
       PowerUpType Type,
       int X,
       int Y,
       int TicksRemaining);
   ```

2. **Update `src/Arena.Contracts/Entity.cs`:**
   - Add `public const int BaseAttackPower = 10;` and `public const int MaxHealth = 100;`.
   - Change `AttackPower` default to `BaseAttackPower`.
   - Add:
     - `public PowerUpType ActiveBuff { get; private set; } = PowerUpType.None;`
     - `public int BuffTicksRemaining { get; private set; }`
   - Add clean mutation helpers (called only on the simulation thread):
     - `Heal(int amount)` — validates `amount >= 0`, no-op if `!IsAlive`, sets `Health = Math.Min(MaxHealth, Health + amount)`.
     - `ApplyBuff(PowerUpType type, int durationTicks)` — rejects `None`/`RepairKit` and `durationTicks <= 0`; sets `ActiveBuff = type`, `BuffTicksRemaining = durationTicks`, and sets `AttackPower = type == PowerUpType.Overcharge ? BaseAttackPower * 2 : BaseAttackPower`. (Handles both same-buff refresh and cross-buff replacement cleanly.)
     - `ClearBuff()` — sets `ActiveBuff = PowerUpType.None`, `BuffTicksRemaining = 0`, `AttackPower = BaseAttackPower`.
     - `TickBuff()` — if `ActiveBuff == PowerUpType.None`, return; decrement `BuffTicksRemaining`; if `<= 0`, call `ClearBuff()`.
   - Call `ClearBuff()` inside both `Respawn()` and `ResetEntityStats()`.

3. **Fix stale records in `src/Arena.Contracts/Events.cs`:**
   Keep the existing `[JsonDerivedType]` discriminators (`"powerUpSpawned"`, `"powerUpPicked"`) and add `[JsonDerivedType(typeof(PowerUpExpired), "powerUpExpired")]`. Match `EntityJoined` / `EntityRespawned` / `EntityDeathEvent` conventions (`int` IDs and coords, explicit constructors setting `Tick`):
   - `PowerUpSpawned(int tick, int powerUpId, PowerUpType type, int x, int y)`
   - `PowerUpPicked(int tick, int powerUpId, PowerUpType type, int entityId, int playerId, int x, int y)`
   - `PowerUpExpired(int tick, int powerUpId, PowerUpType type, int x, int y)`

4. **Update `src/Arena.Contracts/GridSnapshot.cs` & `src/Arena.Contracts/Grid.cs` (backward-compatible):**
   - Keep existing positional call sites compiling (25+ tests in `tests/Arena.Desktop.Tests` construct `EntitySnapshot` with 9 args and `GridSnapshot` with 3 args):
     ```csharp
     public sealed record EntitySnapshot(
         int Id,
         int PlayerId,
         int X,
         int Y,
         bool IsAlive,
         int Deaths,
         int Kills,
         int Health,
         int AttackPower,
         PowerUpType ActiveBuff = PowerUpType.None,
         int BuffTicksRemaining = 0);
     ```
   - On `GridSnapshot`, add `public IReadOnlyList<PowerUpSnapshot> PowerUps => _powerUps;` and make the `[JsonConstructor]` accept `IReadOnlyList<PowerUpSnapshot>? powerUps = null` (defaulting to empty read-only list).
   - In `Grid.CreateSnapshot()`, populate `entity.ActiveBuff` and `entity.BuffTicksRemaining`. (Leave `PowerUps` stamped in `ArenaObject.Step` via `with { Tick = tick, PowerUps = ... }` — or pass `_powerUps` snapshot list into a helper — so `Grid` stays focused solely on entity occupancy.)
     - *Note:* because `PowerUps` has a backing field, either add `init` or a `CreateSnapshot(..., IReadOnlyList<PowerUpSnapshot>? powerUps)` parameter on `Grid.CreateSnapshot`. Passing it to `Grid.CreateSnapshot` keeps `GridSnapshot` immutable and avoids changing `init` binding rules.

### 2. Simulation Core (`src/Arena.Core/Arena.cs`)

1. **Constants & State:**
   ```csharp
   private const int PowerUpSpawnIntervalTicks = 60;  // 3 s
   private const int PowerUpTtlTicks = 300;           // 15 s
   private const int MaxActivePowerUps = 4;
   private const int RepairKitHealAmount = 30;
   private const int OverchargeDurationTicks = 40;    // 2.0 s
   private const int StaticPlatingDurationTicks = 50; // 2.5 s
   private const int RailLanceDurationTicks = 60;     // 3.0 s

   private static readonly PowerUpType[] SpawnablePowerUps =
   [
       PowerUpType.RepairKit,
       PowerUpType.Overcharge,
       PowerUpType.StaticPlating,
       PowerUpType.RailLance
   ];

   private sealed class ActivePowerUp(int id, PowerUpType type, int x, int y, int ticksRemaining)
   {
       public int Id { get; } = id;
       public PowerUpType Type { get; } = type;
       public int X { get; } = x;
       public int Y { get; } = y;
       public int TicksRemaining { get; set; } = ticksRemaining;
   }

   private readonly List<ActivePowerUp> _powerUps = new();
   private int _nextPowerUpId;
   ```
   Keep `_random` as the single seeded RNG source so replays stay 100% deterministic.

2. **Empty-tile invariant (entities + power-ups):**
   - Add `private bool HasPowerUpAt(int x, int y) => _powerUps.Any(p => p.X == x && p.Y == y);`.
   - Add `TryGetRandomFreeCellExcludingPowerUps(out int x, out int y)`:
     - Fast path: try `_grid.TryGetRandomFreeCell(_random, out x, out y)` up to a small bound (e.g. 16 attempts) checking `!HasPowerUpAt(x, y)`.
     - Guaranteed fallback: scan `(x, y)` in deterministic `(x, y)` order collecting cells where `_grid.IsFree(x, y) && !HasPowerUpAt(x, y)`, and pick `candidates[_random.Next(candidates.Count)]`.
   - Use this helper in `AddEntity`, `RespawnEntity`, `StartMatch`, and `SpawnPowerUp`. This guarantees a respawned or newly joined bot never lands on a power-up, and a power-up never spawns on an occupied tile or another power-up.

3. **Phase 2 — Resolve pickups immediately after Movement:**
   - For each valid, non-contested `MoveCommand` that succeeds via `MoveEntity(entity, targetX, targetY)`, call `TryPickupPowerUp(entity)`.
   - `TryPickupPowerUp(Entity entity)`:
     - Look up power-up at `(entity.Position.X, entity.Position.Y)`. If none, return.
     - Remove it from `_powerUps` first (ensures single pickup).
     - Apply effect:
       - `RepairKit`: `entity.Heal(RepairKitHealAmount)`.
       - `Overcharge`: `entity.ApplyBuff(PowerUpType.Overcharge, OverchargeDurationTicks + 1)`.
       - `StaticPlating`: `entity.ApplyBuff(PowerUpType.StaticPlating, StaticPlatingDurationTicks + 1)`.
       - `RailLance`: `entity.ApplyBuff(PowerUpType.RailLance, RailLanceDurationTicks + 1)`.
     - Emit `new PowerUpPicked(tick, powerUp.Id, powerUp.Type, entity.Id, entity.PlayerId, powerUp.X, powerUp.Y)`.
   - Note: contested moves are cancelled before `MoveEntity`, so nobody collects on a contested tile.
   - Note: because `+1` is added only on pickup in Phase 2, Phase 5's `TickBuff()` decrements it right back to the exact full duration (`40`, `50`, `60`) for the published snapshot (so Combat in the pickup tick *and* the next `Duration - 1` ticks benefit, totaling exactly `Duration` combat phases).

4. **Phase 3 — Combat (`RailLance` targeting + `StaticPlating` reflect):**
   - **Target resolution for `AttackCommand`:**
     - Default (no `RailLance`): keep exact current behavior (check tile at distance 1; emit `ActionCancelled` if null).
     - With `RailLance`:
       - Step 1: check `(X + dx, Y + dy)`. If an alive entity is there **and** `target.PlayerId != entity.PlayerId`, target it. (If an **allied** entity is at distance 1, pass through it.)
       - Step 2: check `(X + 2*dx, Y + 2*dy)`. If in bounds and an alive entity is there with `target.PlayerId != entity.PlayerId`, target it.
       - Otherwise emit `ActionCancelled` (`"No target entity at the specified direction."`).
   - **Non-recursive `StaticPlating` reflect in `AttackAction`:**
     - Record `var damage = attacker.AttackPower;`.
     - Apply `target.TakeDamage(damage)` and emit `EntityHitEvent(tick, attacker.Id, target.Id, damage, attacker.PlayerId, target.PlayerId)`.
     - If `target.ActiveBuff == PowerUpType.StaticPlating && target.PlayerId != attacker.PlayerId`:
       - `var reflectDamage = (damage + 1) / 2;` (integer ceiling).
       - Apply `attacker.TakeDamage(reflectDamage)` **without** checking `attacker.ActiveBuff == StaticPlating` (prevents recursion).
       - Emit `EntityHitEvent(tick, target.Id, attacker.Id, reflectDamage, target.PlayerId, attacker.PlayerId)`.
   - **Double-credit safety in kill accounting:**
     - Today `AttackAction` calls `attacker.RecordKill()` inline when `target.Health <= 0`. With reflect damage able to hit an attacker who *also* takes melee hits later in the same tick, moving kill credit into `Mark0HealthEntitiesAsDead()` (iterating distinct `EntityHitEvent.AttackerId` for each dying victim and calling `RecordKill()` only on living killers — wait: confirm whether a dead attacker who lands a simultaneous killing blow should still get kill credit! Right now `Entity.RecordKill()` throws if `!IsAlive`, so calling `RecordKill()` in Phase 4 **before** calling `MarkDead` on all zero-HP entities preserves simultaneous mutual-kill credit **and** prevents duplicate credit when one defender both attacks and reflects against the same victim!).
     - Even simpler check: collect all `Entity` instances with `Health <= 0 && IsAlive` into `var dying`, award kill credit to distinct `AttackerId`s from `_tickEvents.OfType<EntityHitEvent>()` (only once per `(killer, victim)` pair, while `IsAlive` is still `true`), and *then* remove from `_grid` and call `MarkDead(tick)` + emit `EntityDeathEvent` for each dying entity.
     - Note: check `Entity.RecordKill()` behavior on existing `DeathAndKillTests` so existing single-hit and multi-attacker kill expectations stay 100% identical.

5. **Phase 5 — Respawns, buff tick-down, TTL expiry, and spawning (strictly inside the `else` branch!):**
   - Existing comment `// After 100 ticks, put power-ups on the grid` currently sits **outside** the `else` branch after match-end reset — move all power-up logic **inside** `else` so tick 0 / reset never spawns a power-up.
   - Order inside Phase 5:
     1. **Respawn** eligible dead entities (`entity.Respawn()` clears buffs; uses power-up-excluding free-cell helper).
     2. **Tick buffs** on alive entities (`entity.TickBuff()`). Dead entities already had `ClearBuff()` called in Phase 4 (`Mark0HealthEntitiesAsDead()` -> call `entity.ClearBuff()` when marking dead so dead entity snapshots immediately show `ActiveBuff = None, AttackPower = 10`).
     3. **Expire power-ups**: decrement `TicksRemaining` on each `ActivePowerUp` in `_powerUps` (reverse index loop); if `<= 0`, remove and emit `PowerUpExpired(tick, p.Id, p.Type, p.X, p.Y)`.
     4. **Spawn power-up**: if `tick % PowerUpSpawnIntervalTicks == 0 && _powerUps.Count < MaxActivePowerUps`:
        - Call `TryGetRandomFreeCellExcludingPowerUps(out var x, out var y)`; if false, skip.
        - Pick `var type = SpawnablePowerUps[_random.Next(SpawnablePowerUps.Length)];`.
        - Add `new ActivePowerUp(_nextPowerUpId++, type, x, y, PowerUpTtlTicks)` to `_powerUps`.
        - Emit `new PowerUpSpawned(tick, p.Id, p.Type, x, y)`.

6. **Match Reset (`ResetBoard`):**
   - Clear `_powerUps.Clear();` and reset `_nextPowerUpId = 0;`.
   - `Entity.ResetEntityStats()` already clears `ActiveBuff`, `BuffTicksRemaining`, and resets `AttackPower = BaseAttackPower`.

7. **Publish (Phase 6):**
   - Project `_powerUps` to `PowerUpSnapshot[]` (ordered by `Id` for determinism) and pass to `_grid.CreateSnapshot(powerUpSnapshots) with { Tick = tick }`.

### 3. Minimal Desktop UI (`src/Arena.Desktop/`)

1. **`src/Arena.Desktop/Controls/ArenaGridCanvas.cs`:**
   - Between drawing grid lines and drawing entities, render each `PowerUpSnapshot` in `snapshot.PowerUps` as a distinct geometric icon (no image assets needed):
     - `RepairKit`: green (`#22C55E`) cross / plus
     - `Overcharge`: amber/orange (`#F97316`) diamond
     - `StaticPlating`: cyan (`#06B6D4`) shield hexagon / hollow square
     - `RailLance`: violet (`#A855F7`) star / chevron
   - Optionally draw a subtle colored outer ring/dot on entities with `entity.ActiveBuff != PowerUpType.None` matching the buff color so players immediately spot active buffs.
   - Update hover tooltip (`_hoverTip`) to show power-up type + remaining time (`ticks / 20.0`) when hovering an empty tile containing a power-up, and active buff + ticks remaining when hovering a buffed entity.

2. **`src/Arena.Desktop/ViewModel/EventFeedViewModel.cs`:**
   - Add switch arms in `FormatEvent` for `PowerUpSpawned`, `PowerUpPicked`, and `PowerUpExpired`:
     - `Category`: `EventFeedCategory.Info`
     - `IsMine`: `PowerUpPicked pp => pp.PlayerId == localPlayerId` (so the `Mine` filter shows pickups by your bots).

3. **Optional `src/Arena.Bot.Core/` follow-up (separate PR):**
   - Expose concise helper methods on `EntityContext` (or a small static helper) such as nearest power-up lookup and `IsEnemyReflecting(EntitySnapshot)`.
   - Keep `EntityDecision` unchanged — zero protocol churn needed for bots.

---

## Tests (`tests/Arena.Core.Tests/PowerUpTests.cs`)

- **Spawn & Cap & TTL:**
  - Spawns at tick 60 (and not tick 59); never spawns on match-reset tick.
  - Respects `MaxActivePowerUps = 4` (skips spawn when 4 are active).
  - Expires at exactly 300 ticks, emits `PowerUpExpired`, and frees the cap slot for the next spawn tick.
  - Never spawns on an occupied entity tile or another power-up tile.
- **Pickup & Contest:**
  - Contested move onto a power-up cancels both moves and leaves the power-up uncollected.
  - Respawn never lands on a power-up tile and never triggers pickup.
  - `RepairKit` heals `+30` capped at `100`, emits `PowerUpPicked`, and does **not** overwrite an existing timed buff.
  - Picking up a `RepairKit` in Phase 2 saves a bot from lethal Phase 3 combat on the same tick.
- **Buff Lifecycle:**
  - `Overcharge` doubles `AttackPower` to `20`, shows `BuffTicksRemaining == 40` at end of pickup tick, applies to exactly 40 combat phases, then reverts to `10`.
  - Refreshing the same buff resets duration to full; picking up a different buff replaces the previous one and resets `AttackPower` if leaving `Overcharge`.
  - Death clears `ActiveBuff`, `BuffTicksRemaining`, and `AttackPower` immediately; `ResetBoard()` clears all power-ups, IDs, and buffs.
- **Rail Lance:**
  - Hits enemy at distance 2 over an empty tile and over an allied bot (no friendly fire).
  - Hits distance-1 enemy when enemies occupy both distance 1 and distance 2 (no double-hit pierce).
- **Static Plating:**
  - Reflects `ceil(damage / 2)` (`5` at AP=10, `10` vs Overcharge) back to attacker.
  - Non-recursive when *both* bots have `StaticPlating`.
  - Awards kill credit once when reflect damage kills the attacker (including simultaneous mutual kill).
- **Determinism & Serialization:**
  - Two arenas with identical seed and commands produce identical `PowerUps`, `ActiveBuff`, `BuffTicksRemaining`, and event sequences.
  - `GridSnapshot` JSON round-trips `PowerUps` and `ActiveBuff` cleanly; old 3-arg `GridSnapshot` and 9-arg `EntitySnapshot` JSON payloads still deserialize with defaults.

## Verification Checklist

- [ ] `dotnet test HeadlessArena.slnx` passes (all existing `Arena.Core.Tests` + `Arena.Desktop.Tests` + new `PowerUpTests`).
- [ ] Run `Arena.Server` + `Arena.Desktop` + `Arena.Bot.Worker`: confirm power-ups render cleanly at 20 Hz, pickups/spawns/expiries appear in `EventFeedView`, and `Mine` filter catches owned pickups.
- [ ] Wait for a match reset: confirm all active power-ups and buffs clear cleanly and next spawn occurs at tick 60 of the new match.
- [ ] Inspect tick duration logs / debug metrics to verify zero measurable tick-loop regression at 20 Hz.
