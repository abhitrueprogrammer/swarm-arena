# Phase 6.1: Power-Ups (`Arena.Contracts` / `Arena.Core` / `Arena.Desktop`)

Implements deterministic, tick-driven power-ups on the 32×32 arena (replaces the placeholder comment in `Arena.cs` and the stale unused event records in `Events.cs`).

Updated with Claude's Phase 6.1 design/bug review: upgraded from timid 2–3 s buffs to high-impact **5-second** power-ups calibrated for a **no-cooldown 20 Hz** brawl (where 100 HP dies in 0.5 s / 10 ticks of base attacks).

---

## Design Decisions & Rule Baseline

### Final 5 MVP Power-Ups

| Type | Effect (all at `BaseAttackPower = 10`) | Duration | Spawn Weight | Spawn Zone |
|---|---|---|---|---|
| **`RepairKit`** (1) | Instant **`+50 HP`**, capped at 100. **Consumed even at 100 HP** (keeps empty-tile invariant & allows denial). Does **not** use the timed buff slot. | Instant | **30%** | Full 32×32 |
| **`WhirlwindBlade`** (2) | Any `AttackCommand` hits **all 8 surrounding enemy tiles** (1 hit per enemy, regardless of facing direction). Hard counter to `Surround Pack`. | **100 ticks** (5.0 s) | **20%** | Full 32×32 |
| **`PiercingLance`** (3) | `AttackCommand` hits **every enemy in the cardinal line to the board edge** for `10` dmg (skips empty & allied tiles). | **100 ticks** (5.0 s) | **20%** | Central 16×16 (`X,Y ∈ [8..23]`) |
| **`AegisPlating`** (4) | Takes **50% incoming damage** (`(dmg + 1) / 2` = `5` vs base 10) and reflects **100% of raw damage** (`10`) back to opposing attacker. Non-recursive (never reflects a reflect or shockwave). | **100 ticks** (5.0 s) | **20%** | Central 16×16 (`X,Y ∈ [8..23]`) |
| **`ShockwaveCore`** (5) | Spawns with a **40-tick (2.0 s) arming countdown** telegraph. Once armed, pickup queues a blast for **Phase 3** (after all movement) dealing **`40` dmg** to all alive **enemies** in a `5×5` square (`\|dx\| <= 2 && \|dy\| <= 2`). | Instant (40-tick arm) | **10%** | Central 16×16 (`X,Y ∈ [8..23]`) |

### Previously Considered / Deferred / Rejected

| Power-Up | Verdict | Rationale |
|---|---|---|
| **Overcharge** (2× dmg, 40 ticks) | **Replaced by `WhirlwindBlade`** | Strong numerically, but dull visually (just a bigger number) compared to an 8-neighbor anti-surround cleave. |
| **StaticPlating** (50% reflect, 50 ticks) | **Upgraded to `AegisPlating`** | 50% reflect with no mitigation still died in 4 ticks against 3 attackers; 50% DR + 100% raw reflect makes crowd diving actually work. |
| **RailLance** (2-tile line, 60 ticks) | **Upgraded to `PiercingLance`** | 1 extra tile was nearly invisible to spectators; full-line beam to board edge creates unmistakable counterplay and visuals. |
| **Siphon Core** (lifesteal up to 150 HP) | **Deferred (Phase 6.2/6.3)** | Cool raid-boss mechanic; requires net damage/healing ordering before death checks. |
| **Bounty Crown** (+1 bonus kill on kills / +2 on death) | **Deferred (Phase 6.2/6.3)** | Great spectator objective; needs entity-level crown scoring in `Mark0HealthEntitiesAsDead()`. |
| **Haste** (+1 extra tile/tick) | **Rejected** | Breaks single-step `FindContestedTiles` invariants (mid-path collisions, crossing paths). |

### Key System Rules

| Rule | Decision | Rationale |
|---|---|---|
| **Attack cooldown** | **Confirmed: none** (20 Hz / 50 ms) | `100 HP` dies in 10 ticks (0.5 s) of 1 attacker — justifies `+50 HP` heal and `100`-tick (5 s) timed buffs. |
| **Friendly fire** | **Keep enabled on regular melee** (explicit user decision) | Phase 4 already blocks same-player *kill credit* (`Mark0HealthEntitiesAsDead()`). Power-up AoE/beam/reflect effects (`WhirlwindBlade`, `PiercingLance`, `AegisPlating`, `ShockwaveCore`) affect **enemies only** so bots don't accidentally team-wipe allied formations. |
| **Buff slots** | **Single timed slot** (`ActiveBuff` + `BuffTicksRemaining`) | Flat, allocation-free `EntitySnapshot`. Same buff refreshes duration; different timed buff replaces the old one (reported via `ReplacedBuff` on `PowerUpPicked`). Instant `RepairKit` and `ShockwaveCore` never touch the buff slot. |
| **Duration tick math** *(bug fixed!)* | **Initialize to exact `D` (`100`) in Phase 2** | Previous `D + 1` draft caused **`D + 1`** combat phases (`D+1` down to `1`). Initializing to `D` gives combat on the pickup tick (`D`) + Phase 5 decrements to `D - 1` for the published snapshot (exact remaining swings left) = **exact `D` total combat phases**. |
| **`AttackPower` derivation** | **Derive from `ActiveBuff`** (no stored mutable multiplier) | Eliminates stale-multiplier bugs permanently. Today all buffs use `BaseAttackPower = 10` (future damage buffs plug into one getter). |
| **Spawn cadence, TTL, cap** | **Every `40` ticks (2 s), `200`-tick TTL (10 s), max `5` active** | Expire-before-spawn order hits cap 5 at tick 200, expires #1 and spawns #6 at tick 240. Newly spawned pickups never lose a tick immediately. |
| **Empty-tile invariant** | **No entity or pickup spawns on another entity or pickup** | Use `TryGetRandomFreeCellExcludingPowerUps` in `AddEntity`, `RespawnEntity`, `StartMatch`, and `SpawnPowerUp`. Full-HP bots **still consume `RepairKit`**. |
| **Order independence** | **Check `target.IsAlive`, never `Health > 0`** | Prevents earlier attacks in the same tick from zeroing a target mid-loop and changing `PiercingLance` / `WhirlwindBlade` / `ShockwaveCore` hits. `IsAlive` flips only in Phase 4. |
| **Contested pickup deadlock** | **Keep standard contested cancel for Phase 6.1** | Same rule as empty tiles; bots coordinate or disengage. *(Optional Phase 6.3 tweak: seeded winner on pickup tiles.)* |
| **Reset safety** | **Clear `_powerUps` & `_pendingShockwaves` *before* placing bots** | Reset `_nextPowerUpId = 0` inside `ResetBoard()`. Desktop UI wipes VFX/pickup state on `MatchStarted` / `MatchEnded` so reused IDs never collide. |

---

## Files to Create / Update

- `src/Arena.Contracts/PowerUp.cs` *(new)* — `PowerUpType`, `DamageSource` (serialized as strings via `JsonStringEnumConverter`), `PowerUpSnapshot` (with `ArmingTicksRemaining`).
- `src/Arena.Contracts/Entity.cs` — `BaseAttackPower = 10`, `MaxHealth = 100`, derived `AttackPower`, `ActiveBuff` / `BuffTicksRemaining`, `Heal(int)`, `ApplyBuff(...)`, `ClearBuff()`, `TickBuff()` returning `bool expired`; reset buffs in `Respawn()` and `ResetEntityStats()`.
- `src/Arena.Contracts/Events.cs` — replace stale `PowerUpSpawned` / `PowerUpPicked` records; add `PowerUpExpired` (map despawn) and `BuffExpired` (buff ended on entity); add `ReplacedBuff` on `PowerUpPicked`; add `DamageSource Source = DamageSource.Melee` on `EntityHitEvent`.
- `src/Arena.Contracts/GridSnapshot.cs` — add optional `PowerUps` list to `GridSnapshot` and optional `ActiveBuff` / `BuffTicksRemaining` to `EntitySnapshot` (preserving all existing 9-arg / 3-arg call sites and JSON payloads).
- `src/Arena.Contracts/Grid.cs` — pass `entity.ActiveBuff` / `entity.BuffTicksRemaining` in `CreateSnapshot(...)` and accept optional `IReadOnlyList<PowerUpSnapshot>? powerUps`.
- `src/Arena.Core/Arena.cs` — weighted power-up pool, central 16×16 spawn helper, Phase 2 pickup + `ShockwaveCore` arming/queueing, Phase 3 `WhirlwindBlade` / `PiercingLance` / `AegisPlating` / `ShockwaveCore` resolution, Phase 4 `ClearBuff()` on death, Phase 5 exact order (respawn → tick buffs → arm/expire pickups → spawn), `ResetBoard()` cleanup.
- `src/Arena.Desktop/Controls/ArenaGridCanvas.cs` — distinct geometric pickup icons, arming countdown ring for `ShockwaveCore`, thick draining buff rings on entities, hover tooltips, match-reset cleanup. *(250 ms beam/slash/blast fade-out effects belong with Phase 4's `TransientVisualEffect` — see [phase-4-telemetry-and-effects.md](file:///D:/git/sexy_sexy_arena/WPF%20plans/phase-4-telemetry-and-effects.md) — rather than building a second VFX queue here.)*
- `src/Arena.Desktop/ViewModel/EventFeedViewModel.cs` — format `PowerUpSpawned`, `PowerUpPicked`, `PowerUpExpired`, and `BuffExpired` (`Mine` filter catches owned `PowerUpPicked` and `BuffExpired`).
- `tests/Arena.Core.Tests/PowerUpTests.cs` *(new)* — deterministic unit tests for all 5 power-ups, edge cases, order independence, serialization, and replay determinism.

---

## Implementation Steps

### 1. Contracts (`src/Arena.Contracts/`)

1. **Create `src/Arena.Contracts/PowerUp.cs`:**
   ```csharp
   using System.Text.Json.Serialization;

   namespace Arena.Contracts;

   [JsonConverter(typeof(JsonStringEnumConverter))]
   public enum PowerUpType
   {
       None = 0,
       RepairKit = 1,
       WhirlwindBlade = 2,
       PiercingLance = 3,
       AegisPlating = 4,
       ShockwaveCore = 5
   }

   [JsonConverter(typeof(JsonStringEnumConverter))]
   public enum DamageSource
   {
       Melee = 0,
       Reflect = 1,
       PiercingLance = 2,
       Whirlwind = 3,
       Shockwave = 4
   }

   public sealed record PowerUpSnapshot(
       int Id,
       PowerUpType Type,
       int X,
       int Y,
       int TicksRemaining,
       int ArmingTicksRemaining = 0);
   ```

2. **Update `src/Arena.Contracts/Entity.cs`:**
   - Add `public const int BaseAttackPower = 10;` and `public const int MaxHealth = 100;`.
   - Derive `public int AttackPower => BaseAttackPower;` *(expression-bodied so any future damage buff is calculated directly from `ActiveBuff`, never risking stale state)*.
   - Add `ActiveBuff` (`PowerUpType.None`) and `BuffTicksRemaining` (`0`).
   - Add simulation-thread helpers:
     - `Heal(int amount)` — no-op if `!IsAlive`, clamps to `MaxHealth`.
     - `ApplyBuff(PowerUpType type, int durationTicks)` — rejects `None`/`RepairKit`/`ShockwaveCore` and `durationTicks <= 0`; returns previous `ActiveBuff` so `PowerUpPicked.ReplacedBuff` is exact.
     - `ClearBuff()` — resets `ActiveBuff = None`, `BuffTicksRemaining = 0`.
     - `TickBuff()` — decrements `BuffTicksRemaining`; returns `true` when it transitions to `None` (so `Arena` emits `BuffExpired`).
   - Call `ClearBuff()` in `Respawn()` and `ResetEntityStats()`.

3. **Update `src/Arena.Contracts/Events.cs`:**
   Keep `[JsonDerivedType]` discriminators `"powerUpSpawned"`, `"powerUpPicked"`, and add `"powerUpExpired"` and `"buffExpired"`:
   - `PowerUpSpawned(int tick, int powerUpId, PowerUpType type, int x, int y, int armingTicks = 0)`
   - `PowerUpPicked(int tick, int powerUpId, PowerUpType type, int entityId, int playerId, int x, int y, PowerUpType replacedBuff = PowerUpType.None)`
   - `PowerUpExpired(int tick, int powerUpId, PowerUpType type, int x, int y)` *(map despawn)*
   - `BuffExpired(int tick, int entityId, int playerId, PowerUpType type)` *(timed buff ran out on bot)*
   - Update `EntityHitEvent`: add optional `DamageSource Source = DamageSource.Melee` parameter (default keeps all existing tests and call sites compiling).

4. **Update `src/Arena.Contracts/GridSnapshot.cs` & `src/Arena.Contracts/Grid.cs`:**
   - Append `PowerUpType ActiveBuff = PowerUpType.None, int BuffTicksRemaining = 0` to `EntitySnapshot`.
   - Add `public IReadOnlyList<PowerUpSnapshot> PowerUps => _powerUps;` and optional `IReadOnlyList<PowerUpSnapshot>? powerUps = null` to `GridSnapshot`'s `[JsonConstructor]`.
   - Pass `_powerUps` snapshot projection into `Grid.CreateSnapshot(powerUpSnapshots)`.

### 2. Simulation Core (`src/Arena.Core/Arena.cs`)

1. **Constants & State:**
   ```csharp
   private const int PowerUpSpawnIntervalTicks = 40;   // 2.0 s
   private const int PowerUpTtlTicks = 200;            // 10.0 s (after armed)
   private const int MaxActivePowerUps = 5;
   private const int RepairKitHealAmount = 50;
   private const int TimedBuffDurationTicks = 100;     // 5.0 s (Whirlwind, Piercing, Aegis)
   private const int ShockwaveArmingTicks = 40;        // 2.0 s telegraph before pickupable
   private const int ShockwaveDamage = 40;
   private const int ShockwaveRadius = 2;              // 5×5 square (|dx| <= 2 && |dy| <= 2)
   private const int CentralZoneMin = 8;               // Central 16×16: [8..23]
   private const int CentralZoneMax = 23;
   ```
   - Weighted picker (`_random.Next(100)`):
     - `0..29` (30%): `RepairKit` (full 32×32)
     - `30..49` (20%): `WhirlwindBlade` (full 32×32)
     - `50..69` (20%): `PiercingLance` (central 16×16)
     - `70..89` (20%): `AegisPlating` (central 16×16)
     - `90..99` (10%): `ShockwaveCore` (central 16×16)
   - Track `_powerUps`, `_nextPowerUpId`, and `_pendingShockwaves` (cleared in `ResetBoard()`).

2. **Free-cell helpers:**
   - `TryGetRandomFreeCellExcludingPowerUps(out int x, out int y, bool centralOnly = false)` — fast random probes inside bounds, then deterministic scan fallback (`(x, y)` order) filtering `_grid.IsFree(x, y) && !HasPowerUpAt(x, y)`.
   - Use for `AddEntity`, `RespawnEntity`, `StartMatch`, and `SpawnPowerUp`.

3. **Phase 2 — Pickups & Shockwave Queueing:**
   - After valid non-contested `MoveEntity(...)`, call `TryPickupPowerUp(entity)`.
   - Ignore pickups still arming (`powerUp.ArmingTicksRemaining > 0`) — bots can step onto/across an arming `ShockwaveCore`, and if an alive bot is occupying the tile when `ArmingTicksRemaining` hits `0` in Phase 5, it collects immediately.
   - Remove pickup from `_powerUps` first, then apply:
     - `RepairKit`: `entity.Heal(RepairKitHealAmount)` (always consumed, even at 100 HP).
     - `WhirlwindBlade` / `PiercingLance` / `AegisPlating`: `replaced = entity.ApplyBuff(type, TimedBuffDurationTicks)` (**exact `100`, not `101`!**).
     - `ShockwaveCore`: enqueue `(entity.Id, entity.PlayerId, entity.Position.X, entity.Position.Y)` in `_pendingShockwaves` for Phase 3.
   - Emit `PowerUpPicked(tick, powerUp.Id, powerUp.Type, entity.Id, entity.PlayerId, powerUp.X, powerUp.Y, replaced)`.

4. **Phase 3 — Combat (`WhirlwindBlade`, `PiercingLance`, `AegisPlating`, `ShockwaveCore`):**
   - **Order independence:** check `target.IsAlive` (never `Health > 0`) everywhere in Phase 3; `Mark0HealthEntitiesAsDead()` flips `IsAlive` only in Phase 4.
   - **Direct `AttackCommand` routing:**
     - `WhirlwindBlade`: hit every alive **enemy** (`target.PlayerId != entity.PlayerId`) in the 8 surrounding tiles (`|dx| <= 1, |dy| <= 1, !(dx==0 && dy==0)`), once per target, `DamageSource.Whirlwind`. If none, emit `ActionCancelled`.
     - `PiercingLance`: march `(X + k*dx, Y + k*dy)` for `k = 1..` until out of bounds. Skip empty and allied tiles; apply hit to every alive **enemy** along the line, `DamageSource.PiercingLance`. If none, emit `ActionCancelled`.
     - Default (no offensive buff): existing 1-tile behavior (`DamageSource.Melee`, **friendly fire stays enabled**).
   - **Single hit helper `ApplyHit(Entity attacker, Entity target, int rawDamage, DamageSource source)`:**
     - If `target.ActiveBuff == PowerUpType.AegisPlating && target.PlayerId != attacker.PlayerId && source != DamageSource.Reflect`:
       - `var taken = (rawDamage + 1) / 2;` (`5` for `10` raw).
       - Apply `target.TakeDamage(taken)` and emit `EntityHitEvent(..., taken, ..., source)`.
       - If `source != DamageSource.Shockwave`: reflect `rawDamage` (`10`) back to `attacker` via `attacker.TakeDamage(rawDamage)` + `EntityHitEvent(..., target.Id, attacker.Id, rawDamage, ..., DamageSource.Reflect)` (never recursive).
     - Else:
       - Apply `target.TakeDamage(rawDamage)` and emit `EntityHitEvent(..., rawDamage, ..., source)`.
   - **Resolve `_pendingShockwaves`** after all `AttackCommand`s (or before them — both are post-movement and `IsAlive`-based so order doesn't change hits): for each queued blast, hit every alive **enemy** (`e.PlayerId != ownerPlayerId`) with `|e.X - cx| <= 2 && |e.Y - cy| <= 2` for `ShockwaveDamage = 40` with `DamageSource.Shockwave` (no reflect). Clear `_pendingShockwaves`.

5. **Phase 4 — Deaths:**
   - Existing Pass 1 / Pass 2 in `Mark0HealthEntitiesAsDead()` already dedupes kill credit per `(victim, AttackerPlayerId)`, skips same-player hits, and preserves mutual kills!
   - In Pass 2 (alongside `entity.MarkDead(tick)`), call `entity.ClearBuff()`.

6. **Phase 5 — Respawns, Buffs, Arming/TTL, Spawn (strictly inside `else`):**
   1. **Respawn** eligible dead entities (`entity.Respawn()` clears buffs; excludes pickups).
   2. **Tick buffs** on alive entities; if `entity.TickBuff()` returns `true`, emit `BuffExpired(tick, entity.Id, entity.PlayerId, expiredType)`.
   3. **Arm & expire pickups** (reverse loop, *before* spawning so new pickups keep full TTL):
      - If `ArmingTicksRemaining > 0`: decrement. When it hits `0`, if an alive entity is standing on `(p.X, p.Y)`, immediately collect via `TryPickupPowerUp(occupant)`.
      - Else: decrement `TicksRemaining`; if `<= 0`, remove and emit `PowerUpExpired(tick, p.Id, p.Type, p.X, p.Y)`.
   4. **Spawn pickup:** if `tick % PowerUpSpawnIntervalTicks == 0 && _powerUps.Count < MaxActivePowerUps`, pick weighted type, choose cell (`centralOnly` for `PiercingLance`, `AegisPlating`, `ShockwaveCore`), add with `TicksRemaining = PowerUpTtlTicks` and `ArmingTicksRemaining = (type == ShockwaveCore ? ShockwaveArmingTicks : 0)`, and emit `PowerUpSpawned`.

7. **Reset (`ResetBoard()`):**
   - Clear `_powerUps.Clear()`, `_pendingShockwaves.Clear()`, and reset `_nextPowerUpId = 0` *before* `StartMatch()` places bots.

### 3. Desktop UI & VFX (`src/Arena.Desktop/`)

1. **`src/Arena.Desktop/Controls/ArenaGridCanvas.cs`:**
   - Draw distinct geometric pickup icons:
     - `RepairKit`: green (`#22C55E`) cross
     - `WhirlwindBlade`: amber (`#F97316`) spinning/crossed blades or diamond
     - `PiercingLance`: violet (`#A855F7`) directional spear/chevron
     - `AegisPlating`: cyan (`#06B6D4`) shield hexagon
     - `ShockwaveCore`: red/rose (`#EF4444`) concentric rings (pulsing while `ArmingTicksRemaining > 0` with a faint `5×5` danger outline)
   - Draw **thick, type-colored draining arc/ring** around entities with `ActiveBuff != None` proportional to `BuffTicksRemaining / 100.0`.
   - Clear cached pickup/hover state on `MatchStarted` / `MatchEnded` (since IDs reset to `0`).
   - Add hover tooltip for pickup type + arming/TTL seconds remaining and entity buff remaining.
   - *Follow-up (Phase 4 `TransientVisualEffect`, not built yet):* once Phase 4's unified `TransientVisualEffect` + `DispatcherTimer` fade-out lands, feed `EntityHitEvent.Source` into it for ~250 ms `PiercingLance` beam lines, `Whirlwind` 3×3 flashes, `Shockwave` 5×5 expanding squares, and `Reflect` sparks.

2. **`src/Arena.Desktop/ViewModel/EventFeedViewModel.cs`:**
   - Format `PowerUpSpawned`, `PowerUpPicked` (showing `ReplacedBuff` if overwritten), `PowerUpExpired`, and `BuffExpired`.
   - `Mine` filter matches `PowerUpPicked` and `BuffExpired` where `PlayerId == localPlayerId`.

---

## Tests (`tests/Arena.Core.Tests/PowerUpTests.cs`)

- **Spawn, Cap, Zone & TTL:** spawns at tick 40 (not 39); hits cap 5 at tick 200; expires oldest at tick 240 and spawns #6; never loses a tick on spawn; `PiercingLance`/`AegisPlating`/`ShockwaveCore` always spawn inside `[8..23]`; never overlaps entities or pickups; `ResetBoard()` clears pickups, pending blasts, buffs, and resets IDs.
- **Pickup & `RepairKit`:** contested move leaves pickup uncollected; `RepairKit` heals `+50` (cap `100`), is **consumed even at 100 HP**, does not touch timed buff slot, and saves a bot from lethal Phase 3 combat on the same tick.
- **Buff Duration (off-by-one check):** picking up at tick `T` initializes `100`, runs combat on tick `T`, publishes `BuffTicksRemaining == 99` at end of tick `T`, applies to **exact `100` combat phases**, and emits `BuffExpired` when it ends; death clears buff immediately.
- **`WhirlwindBlade`:** hits all 8 surrounding enemies once each; skips allies; unaffected by facing direction.
- **`PiercingLance`:** hits every enemy in full cardinal line to board edge; skips empty and allied tiles; order-independent (uses `IsAlive`, not `Health > 0`).
- **`AegisPlating`:** takes `5` and reflects `10` on base `10` hit; non-recursive vs another `AegisPlating` bot; ignores friendly hits; dedupes kill credit when reflect + melee both hit same victim on lethal tick.
- **`ShockwaveCore`:** unpickupable during 40-tick arming countdown; triggers immediately if a bot stands on the tile when arming hits `0`; detonates in Phase 3 (post-movement) for `40` dmg to enemies in `5×5` only; no reflect triggered.
- **Friendly fire kept:** regular melee attack between same-player bots still applies damage (with `Kills == 0` on lethal friendly hit).
- **Determinism & JSON:** identical seed + commands yield identical snapshots & events; `PowerUpType` / `DamageSource` serialize as strings; old 9-arg `EntitySnapshot` / 3-arg `GridSnapshot` JSON still deserializes with defaults.

---

## Rough Time Estimate

| Part | Effort | Notes |
|---|---|---|
| **Contracts & Events** (`PowerUp.cs`, `Entity.cs`, `Events.cs`, `GridSnapshot.cs`, `Grid.cs`) | **~30–45 min** | Small, clean records + backward-compat defaults. |
| **Simulation Core** (`Arena.cs`) | **~1.5–2 hours** | Weighted central spawn, arming `ShockwaveCore`, `WhirlwindBlade`, `PiercingLance`, `AegisPlating`, `ApplyHit`, Phase 5 order, `ResetBoard`. |
| **Unit Tests** (`PowerUpTests.cs`) | **~1 hour** | Covers all 5 power-ups, off-by-one duration, order independence, friendly fire, determinism, JSON compat. |
| **Desktop UI** (`ArenaGridCanvas.cs`, `EventFeedViewModel.cs`) | **~30–45 min** | Icons, draining rings, arming ring, event feed, tooltip. *(250 ms beam/blast FX deferred to Phase 4's `TransientVisualEffect`.)* |
| **Manual Playtest & Tuning** | **~30 min** | Verify live 10v10 readability and tick speed at 20 Hz. |
| **Total** | **~4–5 hours** | Backend + tests alone (before UI): **~3–3.5 hours**. |
