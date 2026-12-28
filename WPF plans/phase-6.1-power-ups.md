# Phase 6.1: Power-Ups (`Arena.Contracts` / `Arena.Core` / `Arena.Desktop`)

Implements deterministic, tick-driven power-ups on the 32×32 arena, replacing the stale placeholder comment in [Arena.cs:120](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L120) and the old unused event records in `Events.cs`.

> **Current status (after commit `40f030a`):** Contracts (`GameRules.cs`, `PowerUp.cs`, `Entity.cs`, `Events.cs`) and the new `ArenaObject` partial files (`Arena.PowerUps.cs`, `Arena.Combat.cs`, `Arena.Commands.cs`) are already written. What remains is **wiring them together** (a few small edits in `GridSnapshot.cs`, `Grid.cs`, `Arena.Combat.cs`, `Arena.Commands.cs`, and `Arena.cs`), **Desktop UI** (`ArenaGridCanvas.cs`, `EventFeedViewModel.cs`), and **tests** (`PowerUpTests.cs`, `EventFeedViewModelTests.cs`).

---

## Rules & Roster

All effects assume `BaseAttackPower = 10`, `MaxHealth = 100`, and no attack cooldown at 20 Hz (50 ms ticks).

| Type | Effect | Duration | Weight | Spawn Zone |
|---|---|---|---|---|
| **`RepairKit`** (1) | Instant **`+50 HP`**, capped at 100. Consumed even at 100 HP. Does not use the timed buff slot. | Instant | **30%** | Full 32×32 |
| **`WhirlwindBlade`** (2) | `AttackCommand` hits **all 8 surrounding enemies** (1 hit each, ignores facing). | **100 ticks** (5.0 s) | **20%** | Full 32×32 |
| **`PiercingLance`** (3) | `AttackCommand` hits **every enemy in the cardinal line to the board edge** for `10` dmg (skips empty & allied tiles). | **100 ticks** (5.0 s) | **20%** | Central 16×16 (`X,Y ∈ [8..23]`) |
| **`ReflectShield`** (4) | Takes **50% incoming dmg** (`(dmg + 1) / 2` = `5` vs base 10) and reflects **100% raw dmg** (`10`) back to the attacker per hit (e.g., hitting 3 shielded enemies reflects `30` total). Non-recursive (never reflects `Reflect` or `Shockwave`). | **100 ticks** (5.0 s) | **20%** | Central 16×16 (`X,Y ∈ [8..23]`) |
| **`ShockwaveCore`** (5) | Spawns with a **40-tick (2.0 s) arming countdown**. Once armed, pickup queues a blast for Phase 3 dealing **`40` dmg** to all alive **enemies** in a `5×5` square (`\|dx\| <= 2 && \|dy\| <= 2`). | Instant (40-tick arm) | **10%** | Central 16×16 (`X,Y ∈ [8..23]`) |

### Core Invariants
- **Single timed buff slot:** `ActiveBuff? Buff` (`Type`, `TicksRemaining`). Same buff refreshes duration; a different timed buff replaces the old one (reported via `PowerUpPicked.ReplacedBuff`). `RepairKit` and `ShockwaveCore` never touch the slot.
- **Exact duration math:** initialize `Buff = new ActiveBuff(type, 100)` (exact `100`, not `101`). Pickup tick runs combat with `100`, Phase 5 decrements to `99` for the published snapshot → **exact `100` combat phases**.
- **Friendly fire:** regular melee stays as-is (deals damage; `Arena.cs` `Mark0HealthEntitiesAsDead()` already blocks same-player kill credit). Power-up AoE/beam/reflect effects hit **enemies only**.
- **Spawn cadence, TTL, cap:** spawn every `40` ticks (2 s), `200`-tick TTL (10 s, counting only after armed), max `5` active. Expire *before* spawn so new pickups never lose a tick immediately (hits cap 5 at tick 200; expires #1 and spawns #6 at tick 240).
- **Empty-tile invariant:** no entity or pickup spawns on another entity or pickup. Contested pickup moves follow normal contested-cancel rules.
- **Order independence:** check `target.IsAlive`, never `Health > 0`, throughout Phase 3 (`IsAlive` flips only in Phase 4).

---

## Files & Status

- [src/Arena.Contracts/GameRules.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/GameRules.cs) *(done)* — centralized timing, grid, entity, and power-up constants shared across all projects and tests.
- [src/Arena.Contracts/PowerUp.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/PowerUp.cs) *(done)* — `PowerUpType`, `DamageSource`, `ActiveBuff`, `PowerUpSnapshot`, `PowerUpTypeExtensions.IsTimedBuff()`.
- [src/Arena.Contracts/Entity.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/Entity.cs) *(done)* — constants aliased to `GameRules.*`, `ActiveBuff? Buff`, `Heal`, `ApplyBuff`, `TickBuff`, `ClearBuff`, plus `ClearBuff()` in `Respawn()` and `ResetEntityStats()`.
- [src/Arena.Contracts/Events.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/Events.cs) *(done)* — `PowerUpSpawned`, `PowerUpPicked`, `PowerUpExpired`, `BuffExpired`, `PiercingLanceFired`, `WhirlwindSwung`, `ShockwaveDetonated`, and `EntityHitEvent.Source`.
- [src/Arena.Contracts/GridSnapshot.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/GridSnapshot.cs) *(1 line left)* — `EntitySnapshot.Buff` is done; add `init;` setter to `PowerUps` (line 28) so `snapshot with { PowerUps = ... }` compiles.
- [src/Arena.Contracts/Grid.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/Grid.cs) *(1 line left)* — `TryGetRandomFreeCell(rng, isAllowed, out x, out y)` is done (line 117); pass `entity.Buff` in `CreateSnapshot()` (lines 50–59).
- [src/Arena.Core/Arena.PowerUps.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.PowerUps.cs) *(done, not yet called)* — `PendingShockwave`, `_powerUps`, `_pendingShockwaves`, `_nextPowerUpId`, `HasPowerUpAt`, `IsCentralOnly`, `RollPowerUpType`, `IsInCentralZone`, `TryGetRandomFreeCellExcludingPowerUps`, `CollectPowerUps`, `TryPickupPowerUp`, `ResolvePendingShockwaves` (5×5 grid scan), `UpdatePowerUps`, `ResetPowerUps`.
- [src/Arena.Core/Arena.Combat.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.Combat.cs) *(1 line left)* — `ApplyHit`, `ResolveAttack`, `ResolveWhirlwind`, `ResolvePiercingLance`, `ResolveMelee` are done; add `entity.ClearBuff();` in Pass 2 of `Mark0HealthEntitiesAsDead()` (lines 41–46).
- [src/Arena.Core/Arena.Commands.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.Commands.cs) *(2 lines left)* — `ResolveAttack` is already wired (line 134); switch `_grid.TryGetRandomFreeCell(...)` → `TryGetRandomFreeCellExcludingPowerUps(...)` in `RespawnEntity` (line 148) and `AddEntity` (line 161).
- [src/Arena.Core/Arena.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs) *(todo — main wiring)* — call power-up/buff hooks inside `Step()` (Phase 2, 3, and **inside `else`** for Phase 5), publish `PowerUps` on the snapshot, delete the stale line 120 comment, use `TryGetRandomFreeCellExcludingPowerUps` in `StartMatch`, and call `ResetPowerUps()` in `ResetBoard()`.
- [src/Arena.Desktop/Controls/ArenaGridCanvas.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/Controls/ArenaGridCanvas.cs) *(todo)* — pickup icons, arming ring + 5×5 danger outline, entity buff rings, hover tooltip, match-reset cleanup.
- [src/Arena.Desktop/ViewModel/EventFeedViewModel.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/ViewModel/EventFeedViewModel.cs) *(todo)* — format/filter `PowerUpPicked` & `BuffExpired`; skip spawn/expire/cast events.
- `tests/Arena.Core.Tests/PowerUpTests.cs` *(new, todo)* — deterministic simulation, edge-case, and JSON tests.
- [tests/Arena.Desktop.Tests/EventFeedViewModelTests.cs](file:///D:/git/sexy_sexy_arena/tests/Arena.Desktop.Tests/EventFeedViewModelTests.cs) *(todo)* — formatting, filter, and skipped-event coverage.

*(Out of scope: 250 ms beam/slash/blast fade-out animations belong in `TransientVisualEffect`, the remaining unbuilt piece of [phase-4-telemetry-and-effects.md](file:///D:/git/sexy_sexy_arena/WPF%20plans/phase-4-telemetry-and-effects.md). Build 6.1 first, then wire `TransientVisualEffect` using the cast events **and** `EntityHitEvent.Source`.)*

---

## Step 1: Contracts (`src/Arena.Contracts/`)

1. **Create `PowerUp.cs`:**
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
       ReflectShield = 4,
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

   public readonly record struct ActiveBuff(PowerUpType Type, int TicksRemaining);

   public sealed record PowerUpSnapshot(
       int Id,
       PowerUpType Type,
       int X,
       int Y,
       int TicksRemaining,
       int ArmingTicksRemaining = 0);

   public static class PowerUpTypeExtensions
   {
       public static bool IsTimedBuff(this PowerUpType type) => type switch
       {
           PowerUpType.ReflectShield => true,
           PowerUpType.WhirlwindBlade => true,
           PowerUpType.PiercingLance => true,
           _ => false
       };
   }
   ```

2. **Update `Entity.cs` *(done)*:**
   - Alias `public const int BaseAttackPower = GameRules.BaseAttackPower;` and `public const int MaxHealth = GameRules.MaxHealth;`.
   - Use `MaxHealth` in `Respawn()` and `ResetEntityStats()`.
   - Add `public ActiveBuff? Buff { get; private set; }` (defaults to `null`).
   - Add helpers:
     - `Heal(int amount)` — no-op if `!IsAlive`, clamps to `MaxHealth`.
     - `ApplyBuff(PowerUpType type, int durationTicks)` — rejects `!type.IsTimedBuff()` and `durationTicks <= 0`; captures `var previous = Buff?.Type ?? PowerUpType.None;`, sets `Buff = new ActiveBuff(type, durationTicks);`, and returns `previous` for `PowerUpPicked.ReplacedBuff`.
     - `ClearBuff()` — resets `Buff = null;` and returns previous `PowerUpType`.
     - `TickBuff()` (`PowerUpType?`) — if `Buff is not { } buff`, returns `null`; if `buff.TicksRemaining <= 1`, clears `Buff = null` and returns `buff.Type`; otherwise sets `Buff = buff with { TicksRemaining = buff.TicksRemaining - 1 };` and returns `null`.
   - Call `ClearBuff()` in `Respawn()` and `ResetEntityStats()`.

3. **Update `Events.cs` *(done)*:**
   Follow the existing explicit-constructor pattern setting `Tick = tick;` (not positional records). Keep `[JsonDerivedType]` discriminators `"powerUpSpawned"` and `"powerUpPicked"`, and add `"powerUpExpired"`, `"buffExpired"`, `"piercingLanceFired"`, `"whirlwindSwung"`, and `"shockwaveDetonated"`:
   - `PowerUpSpawned`: `tick`, `powerUpId`, `type` (`PowerUpType`), `x` (`int`), `y` (`int`), `armingTicks = 0`
   - `PowerUpPicked`: `tick`, `powerUpId`, `type` (`PowerUpType`), `entityId`, `playerId`, `x` (`int`), `y` (`int`), `replacedBuff = PowerUpType.None`
   - `PowerUpExpired`: `tick`, `powerUpId`, `type` (`PowerUpType`), `x` (`int`), `y` (`int`) *(map despawn)*
   - `BuffExpired`: `tick`, `entityId`, `playerId`, `type` (`PowerUpType`) *(timed buff ended on bot)*
   - **Cast/shape events** (emitted **before** any resulting `EntityHitEvent`s, with no damage or victim data so `Mark0HealthEntitiesAsDead()` stays untouched):
     - `PiercingLanceFired`: `tick`, `entityId`, `playerId`, `originX` (`int`), `originY` (`int`), `endX` (`int`), `endY` (`int`) *(board-edge tile, hit or not)*
     - `WhirlwindSwung`: `tick`, `entityId`, `playerId`, `x` (`int`), `y` (`int`) *(3×3 around attacker)*
     - `ShockwaveDetonated`: `tick`, `entityId`, `playerId`, `x` (`int`), `y` (`int`), `radius` (`int`) *(queued pickup position)*
   - Add optional `DamageSource Source = DamageSource.Melee` parameter to `EntityHitEvent`.

4. **Update `GridSnapshot.cs` and `Grid.cs` *(2 one-line edits remaining)*:**

   In [GridSnapshot.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/GridSnapshot.cs#L28) — `EntitySnapshot.Buff` is already added. Change `PowerUps` from read-only expression property to an `init` property (leave `[JsonConstructor]` unchanged):
   ```csharp
   public IReadOnlyList<PowerUpSnapshot> PowerUps
   {
       get => _powerUps;
       init => _powerUps = (value ?? Array.Empty<PowerUpSnapshot>()).ToList().AsReadOnly();
   }
   ```
   *(Why: `Arena.cs` publishes pickups using `snapshot with { PowerUps = ... }`, which requires an `init` setter. Without it, `with` won't compile.)*

   In [Grid.cs:50-59](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/Grid.cs#L50-L59) — pass `entity.Buff` into `EntitySnapshot` inside `CreateSnapshot()` (signature unchanged):
   ```csharp
   entities.Add(new EntitySnapshot(
       entity.Id,
       entity.PlayerId,
       entity.Position.X,
       entity.Position.Y,
       entity.IsAlive,
       entity.Deaths,
       entity.Kills,
       entity.Health,
       entity.AttackPower,
       entity.Buff));
   ```
   *(Why: otherwise every bot appears unbuffed in every published snapshot and the Desktop UI / Phase 6.2 bots never see active buffs.)*

   *(Already done in [Grid.cs:117](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/Grid.cs#L117): `TryGetRandomFreeCell(Random rng, Func<int, int, bool> isAllowed, out int x, out int y)`.)*

---

## Step 2: Simulation Core (`ArenaObject` partial files)

`ArenaObject` is already split into 4 partial files:
- [Arena.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs) — tick loop (`Step`), `StartMatch`, `ResetBoard`, snapshot publish
- [Arena.Commands.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.Commands.cs) — lifecycle, movement, `RespawnEntity`, `AddEntity`, `RemoveEntity`
- [Arena.Combat.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.Combat.cs) — `Mark0HealthEntitiesAsDead`, `ApplyHit`, `ResolveAttack` / `Whirlwind` / `PiercingLance` / `Melee`
- [Arena.PowerUps.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.PowerUps.cs) — pickup state, spawning, collection, shockwave queue, expiry, reset

### Tick Phase Order (Quick Map)

| Phase | Inside `Step()` | What Runs | Why Here |
|---|---|---|---|
| **Match End** | `if (tick == _matchDurationTicks)` | Emit `MatchEnded`, `ResetBoard()` | Resets `tick = 0`, board, entities, and power-ups. **Must NOT fall through into Phase 5.** |
| **Phase 1** | `else` — Lifecycle | `ProcessLifeCycleCommand` | Joins/disconnects settle first (uses `TryGetRandomFreeCellExcludingPowerUps`). |
| **Phase 2** | `else` — Movement | Move valid uncontested bots → **`CollectPowerUps()`** | Bots stepping onto a pickup (or still standing on a newly armed `ShockwaveCore`) collect immediately *before* combat, so `RepairKit` / buffs take effect on the same tick. |
| **Phase 3** | `else` — Combat | `AttackCommand` loop (`ResolveAttack`) → **`ResolvePendingShockwaves()`** | All attacks resolve simultaneously; shockwaves queued in Phase 2 detonate right after melee/whirlwind/lance. |
| **Phase 4** | `else` — Death | `Mark0HealthEntitiesAsDead()` (+ **`entity.ClearBuff()`** in Pass 2) | Pass 1 awards kills while attackers are still alive; Pass 2 removes from grid, marks dead, and immediately strips active buffs. |
| **Phase 5** | `else` — End of tick | 1) Respawns → 2) **`TickBuff()` + `BuffExpired`** → 3) **`UpdatePowerUps()`** | Strictly inside `else`! Runs *after* combat so a buff picked up this tick runs 1 combat phase at `100` and publishes `99`. Expires pickups *before* spawning so new pickups never lose a tick. |
| **Publish** | After `if/else` | `_grid.CreateSnapshot() with { Tick, MatchId, PowerUps }` | Sends the final state of the tick to clients. |

### Already Done in Code (Reference Codeblocks)

#### `src/Arena.Core/Arena.PowerUps.cs` *(done — not yet called from `Arena.cs` / `Arena.Commands.cs`)*
```csharp
using Arena.Contracts;

namespace Arena.Core;

public partial class ArenaObject
{
    private readonly record struct PendingShockwave(int EntityId, int PlayerId, int X, int Y);

    private readonly List<PowerUpSnapshot> _powerUps = new();
    private readonly List<PendingShockwave> _pendingShockwaves = new();
    private int _nextPowerUpId;

    private bool HasPowerUpAt(int x, int y) => _powerUps.Any(p => p.X == x && p.Y == y);

    private static bool IsCentralOnly(PowerUpType type) => type is
        PowerUpType.PiercingLance or PowerUpType.ReflectShield or PowerUpType.ShockwaveCore;

    private PowerUpType RollPowerUpType() => _random.Next(100) switch
    {
        < 30 => PowerUpType.RepairKit,
        < 50 => PowerUpType.WhirlwindBlade,
        < 70 => PowerUpType.PiercingLance,
        < 90 => PowerUpType.ReflectShield,
        _ => PowerUpType.ShockwaveCore
    };

    private static bool IsInCentralZone(int x, int y) =>
        x is >= GameRules.CentralZoneMin and <= GameRules.CentralZoneMax
        && y is >= GameRules.CentralZoneMin and <= GameRules.CentralZoneMax;

    private bool TryGetRandomFreeCellExcludingPowerUps(out int x, out int y, bool centralOnly = false)
    {
        bool IsAllowed(int cx, int cy)
        {
            if (HasPowerUpAt(cx, cy))
            {
                return false;
            }

            return !centralOnly || IsInCentralZone(cx, cy);
        }

        return _grid.TryGetRandomFreeCell(_random, IsAllowed, out x, out y);
    }

    private void CollectPowerUps()
    {
        for (var i = _powerUps.Count - 1; i >= 0; i--)
        {
            var pickup = _powerUps[i];
            if (pickup.ArmingTicksRemaining > 0)
            {
                continue;
            }

            var entity = _grid.GetEntityAt(pickup.X, pickup.Y);
            if (entity is { IsAlive: true })
            {
                TryPickupPowerUp(pickup, entity);
            }
        }
    }

    private void TryPickupPowerUp(PowerUpSnapshot pickup, Entity entity)
    {
        if (pickup.ArmingTicksRemaining > 0 || !entity.IsAlive)
        {
            return;
        }

        _powerUps.Remove(pickup);

        var replaced = PowerUpType.None;
        switch (pickup.Type)
        {
            case PowerUpType.RepairKit:
                entity.Heal(GameRules.RepairKitHealAmount);
                break;
            case PowerUpType.ReflectShield:
            case PowerUpType.WhirlwindBlade:
            case PowerUpType.PiercingLance:
                replaced = entity.ApplyBuff(pickup.Type, GameRules.TimedBuffDurationTicks);
                break;
            case PowerUpType.ShockwaveCore:
                _pendingShockwaves.Add(new PendingShockwave(entity.Id, entity.PlayerId, entity.Position.X, entity.Position.Y));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(pickup), $"Unknown power-up type: {pickup.Type}");
        }

        Emit(new PowerUpPicked(tick, pickup.Id, pickup.Type, entity.Id, entity.PlayerId, pickup.X, pickup.Y, replaced));
    }

    private void ResolvePendingShockwaves()
    {
        foreach (var blast in _pendingShockwaves)
        {
            Emit(new ShockwaveDetonated(tick, blast.EntityId, blast.PlayerId, blast.X, blast.Y, GameRules.ShockwaveRadius));

            if (!_entities.TryGetValue(blast.EntityId, out var owner))
            {
                continue;
            }

            for (var dx = -GameRules.ShockwaveRadius; dx <= GameRules.ShockwaveRadius; dx++)
            {
                for (var dy = -GameRules.ShockwaveRadius; dy <= GameRules.ShockwaveRadius; dy++)
                {
                    var target = _grid.GetEntityAt(blast.X + dx, blast.Y + dy);
                    if (target is { IsAlive: true } && target.PlayerId != blast.PlayerId)
                    {
                        ApplyHit(owner, target, GameRules.ShockwaveDamage, DamageSource.Shockwave);
                    }
                }
            }
        }

        _pendingShockwaves.Clear();
    }

    private void UpdatePowerUps()
    {
        // Arm & expire pickups (before spawning)
        for (var i = _powerUps.Count - 1; i >= 0; i--)
        {
            var pickup = _powerUps[i];
            if (pickup.ArmingTicksRemaining > 0)
            {
                _powerUps[i] = pickup with { ArmingTicksRemaining = pickup.ArmingTicksRemaining - 1 };
                continue;
            }

            var remaining = pickup.TicksRemaining - 1;
            if (remaining <= 0)
            {
                _powerUps.RemoveAt(i);
                Emit(new PowerUpExpired(tick, pickup.Id, pickup.Type, pickup.X, pickup.Y));
            }
            else
            {
                _powerUps[i] = pickup with { TicksRemaining = remaining };
            }
        }

        // Spawn pickup
        if (tick % GameRules.PowerUpSpawnIntervalTicks == 0
            && _powerUps.Count < GameRules.MaxActivePowerUps)
        {
            var type = RollPowerUpType();
            if (TryGetRandomFreeCellExcludingPowerUps(out var px, out var py, centralOnly: IsCentralOnly(type)))
            {
                var armingTicks = type == PowerUpType.ShockwaveCore ? GameRules.ShockwaveArmingTicks : 0;
                var pickup = new PowerUpSnapshot(_nextPowerUpId++, type, px, py, GameRules.PowerUpTtlTicks, armingTicks);
                _powerUps.Add(pickup);
                Emit(new PowerUpSpawned(tick, pickup.Id, pickup.Type, px, py, armingTicks));
            }
        }
    }

    private void ResetPowerUps()
    {
        _powerUps.Clear();
        _pendingShockwaves.Clear();
        _nextPowerUpId = 0;
    }
}
```

#### `src/Arena.Core/Arena.Combat.cs` *(done except `entity.ClearBuff();` in Pass 2 below)*
```csharp
private void ApplyHit(Entity attacker, Entity target, int rawDamage, DamageSource source)
{
    if (!target.IsAlive)
    {
        return;
    }

    var triggersReflectShield = target.Buff?.Type == PowerUpType.ReflectShield
        && target.PlayerId != attacker.PlayerId
        && source != DamageSource.Reflect;

    var taken = triggersReflectShield ? (rawDamage + 1) / 2 : rawDamage;
    target.TakeDamage(taken);
    Emit(new EntityHitEvent(tick, attacker.Id, target.Id, taken, attacker.PlayerId, target.PlayerId, source));

    if (triggersReflectShield && source != DamageSource.Shockwave)
    {
        attacker.TakeDamage(rawDamage);
        Emit(new EntityHitEvent(tick, target.Id, attacker.Id, rawDamage, target.PlayerId, attacker.PlayerId, DamageSource.Reflect));
    }
}

private void ResolveAttack(Entity entity, Direction direction)
{
    switch (entity.Buff?.Type)
    {
        case PowerUpType.WhirlwindBlade:
            ResolveWhirlwind(entity);
            break;
        case PowerUpType.PiercingLance:
            ResolvePiercingLance(entity, direction);
            break;
        default:
            ResolveMelee(entity, direction);
            break;
    }
}

private void ResolveWhirlwind(Entity entity)
{
    Emit(new WhirlwindSwung(tick, entity.Id, entity.PlayerId, entity.Position.X, entity.Position.Y));

    for (var dx = -1; dx <= 1; dx++)
    {
        for (var dy = -1; dy <= 1; dy++)
        {
            if (dx == 0 && dy == 0)
            {
                continue;
            }

            var target = _grid.GetEntityAt(entity.Position.X + dx, entity.Position.Y + dy);
            if (target is { IsAlive: true } && target.PlayerId != entity.PlayerId)
            {
                ApplyHit(entity, target, entity.AttackPower, DamageSource.Whirlwind);
            }
        }
    }
}

private void ResolvePiercingLance(Entity entity, Direction direction)
{
    var (endX, endY) = (entity.Position.X, entity.Position.Y);
    while (true)
    {
        var (nx, ny) = DirectionExtensions.GetDestinationCoords(endX, endY, direction);
        if (!_grid.InBounds(nx, ny))
        {
            break;
        }

        (endX, endY) = (nx, ny);
    }

    if (endX == entity.Position.X && endY == entity.Position.Y)
    {
        return;
    }

    Emit(new PiercingLanceFired(tick, entity.Id, entity.PlayerId, entity.Position.X, entity.Position.Y, endX, endY));

    var (cx, cy) = (entity.Position.X, entity.Position.Y);
    while (cx != endX || cy != endY)
    {
        (cx, cy) = DirectionExtensions.GetDestinationCoords(cx, cy, direction);
        var target = _grid.GetEntityAt(cx, cy);
        if (target is { IsAlive: true } && target.PlayerId != entity.PlayerId)
        {
            ApplyHit(entity, target, entity.AttackPower, DamageSource.PiercingLance);
        }
    }
}

private void ResolveMelee(Entity entity, Direction direction)
{
    var (targetX, targetY) = DirectionExtensions.GetDestinationCoords(
        entity.Position.X, entity.Position.Y, direction);

    var target = _grid.GetEntityAt(targetX, targetY);
    if (target == null)
    {
        Emit(new ActionCancelled(tick, entity.Id, nameof(AttackCommand), "No target entity at the specified direction."));
        return;
    }

    ApplyHit(entity, target, entity.AttackPower, DamageSource.Melee);
}
```

#### `src/Arena.Core/Arena.Commands.cs:134` *(done)*
```csharp
case AttackCommand attackCommand:
    ResolveAttack(entity, attackCommand.Direction);
    break;
```

### Remaining Wiring Edits

1. **Clear buff on death — [Arena.Combat.cs:41-46](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.Combat.cs#L41-L46) (Pass 2 of `Mark0HealthEntitiesAsDead()`):**
   ```csharp
   // Pass 2: remove from grid, mark dead, and immediately strip any active buff
   foreach (var entity in dyingEntities)
   {
       _grid.Remove(entity);
       entity.MarkDead(tick);
       entity.ClearBuff();
   }
   ```
   *(Why: [Entity.MarkDead](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/Entity.cs#L67-L77) doesn't clear `Buff` itself. Without this, a dead bot carries a stale `ActiveBuff` during its 60-tick respawn timer until `Respawn()` runs. Alternatively, calling `ClearBuff()` inside `Entity.MarkDead()` achieves the same invariant.)*

2. **Avoid spawning bots on top of pickups — 3 call sites:**
   Replace `_grid.TryGetRandomFreeCell(_random, out var x, out var y)` with `TryGetRandomFreeCellExcludingPowerUps(out var x, out var y)` in:
   - [Arena.cs:129](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L129) (`StartMatch`)
   - [Arena.Commands.cs:148](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.Commands.cs#L148) (`RespawnEntity`)
   - [Arena.Commands.cs:161](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.Commands.cs#L161) (`AddEntity`)
   *(Why: enforces the empty-tile invariant so a joining/respawning bot never spawns directly onto an uncollected pickup.)*

3. **Wire `Step()` — [Arena.cs:67-122](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L67-L122):**

   - **Phase 2** — right after the `foreach (var command in validMovementCommands)` loop ([Arena.cs:99](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L99)):
     ```csharp
     CollectPowerUps();
     ```
   - **Phase 3** — right after the `foreach (var command in commands.Actions.Values.OfType<AttackCommand>())` loop ([Arena.cs:105](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L105)):
     ```csharp
     ResolvePendingShockwaves();
     ```
   - **Phase 5** — inside the existing `// Respawns and power-ups` block ([Arena.cs:110-118](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L110-L118)), **before the closing `}` of `else`**:
     ```csharp
     // 1. Respawn eligible dead entities (already in Arena.cs lines 111-117)
     foreach (var entity in _entities.Values.Where(e => !e.IsAlive).ToList())
     {
         if (entity.CanRespawn(tick, GameRules.RespawnTicks))
         {
             RespawnEntity(entity);
         }
     }

     // 2. Tick timed buffs on alive entities (add below respawns)
     foreach (var entity in _entities.Values)
     {
         if (entity.IsAlive && entity.TickBuff() is { } expiredType)
         {
             Emit(new BuffExpired(tick, entity.Id, entity.PlayerId, expiredType));
         }
     }

     // 3. Arm countdowns, expire TTLs, then spawn new pickups
     UpdatePowerUps();
     ```
     > **Why "strictly inside `else`"?** Right below the closing `}` of `else` there is a stale comment on [Arena.cs:120](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L120): `// After 100 ticks, put power-ups on the grid`. Delete it and **do not** put `UpdatePowerUps()` there — on the `MatchEnded` tick, `ResetBoard()` sets `tick = 0` first, so `0 % 40 == 0` would immediately spawn a bogus pickup onto the freshly reset board.

   - **Publish** — replace line 122 ([Arena.cs:122](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L122)):
     ```csharp
     var powerUpSnapshots = _powerUps.Count == 0
         ? Array.Empty<PowerUpSnapshot>()
         : _powerUps.ToArray();

     return (_grid.CreateSnapshot() with
     {
         Tick = tick,
         MatchId = _matchId,
         PowerUps = powerUpSnapshots
     }, _tickEvents.ToArray());
     ```

4. **Clear power-ups on match reset — `ResetBoard()` ([Arena.cs:140-148](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L140-L148)):**
   ```csharp
   public void ResetBoard()
   {
       tick = 0;
       ResetPowerUps();
       _grid.Reset();
       foreach (var entity in _entities.Values)
       {
           entity.ResetEntityStats();
       }
   }
   ```
   *(Why: wipes leftover pickups, queued shockwaves, and resets `_nextPowerUpId = 0` between matches.)*
 
---

## Step 3: Desktop UI (`src/Arena.Desktop/`)

1. **`Controls/ArenaGridCanvas.cs`:**
   - Render order inside `OnRender`: background/grid → pickups → entities (+ health bars, owner/selection borders, draining buff rings) → **on top:** arming `ShockwaveCore` pulsing ring + faint `5×5` danger outline (driven by `ArmingTicksRemaining`, no extra timer needed).
   - Draw distinct icons:
     - `RepairKit`: green (`#22C55E`) cross
     - `WhirlwindBlade`: amber (`#F97316`) crossed blades / diamond
     - `PiercingLance`: violet (`#A855F7`) directional spear / chevron
     - `ReflectShield`: cyan (`#06B6D4`) shield hexagon
     - `ShockwaveCore`: red (`#EF4444`) concentric rings (pulsing via `ArmingTicksRemaining / (double)GameRules.ShockwaveArmingTicks` with faint `(2 * GameRules.ShockwaveRadius + 1)×(2 * GameRules.ShockwaveRadius + 1)` danger outline while `ArmingTicksRemaining > 0`)
   - Draw a thick, type-colored draining ring around entities with `Buff is { } buff` proportional to `buff.TicksRemaining / (double)GameRules.TimedBuffDurationTicks`.
   - Do not cache pickups (draw `Snapshot.PowerUps` directly each frame). In the `Snapshot` property-changed callback, if `MatchId` changed or `Tick` went down, close `_hoverTip` and reset `_hoverTile = (-1, -1)` (no `ArenaViewModel` wiring needed).
   - Update `OnMouseMove` tooltip to show pickup info (type + arming/TTL remaining) on empty pickup tiles, entity info (including active buff remaining) on entity tiles, and combined entity + arming `ShockwaveCore` info when both share a tile.

2. **`ViewModel/EventFeedViewModel.cs`:**
   - Format `PowerUpPicked` (include `ReplacedBuff` if overwritten) and `BuffExpired` as `EventFeedCategory.Info` with `IsMine = playerId == localPlayerId`.
   - Skip `PowerUpSpawned`, `PowerUpExpired`, `PiercingLanceFired`, `WhirlwindSwung`, and `ShockwaveDetonated` (return `null` in `FormatEvent`, matching `EntityHitEvent`) so spawns/despawns/cast FX events don't crowd out the 300-item feed or fall through to `"-"`.

---

## Step 4: Tests

- **`tests/Arena.Core.Tests/PowerUpTests.cs`:**
  - **Spawn, cap, zone & TTL:** spawns at tick 40 (not 39); hits cap 5 at tick 200; expires #1 and spawns #6 at tick 240; central buffs always in `[8..23]`; no overlaps; `ResetBoard()` resets pickups, pending blasts, buffs, and IDs.
  - **Pickup & `RepairKit`:** contested move leaves pickup uncollected; `RepairKit` heals `+50` (cap `100`), consumed even at 100 HP, leaves buff slot untouched, saves bot from lethal Phase 3 combat on the same tick.
  - **Buff duration:** pickup at tick `T` initializes `100`, runs combat on `T`, publishes `99`, lasts exact `100` combat phases, emits `BuffExpired`; death clears buff immediately.
  - **`WhirlwindBlade`:** hits all 8 surrounding enemies once; skips allies; ignores facing; emits `WhirlwindSwung` before its hits (and still emits it on 0 hits with no `ActionCancelled`).
  - **`PiercingLance`:** hits every enemy along cardinal line to board edge; skips empty & allied tiles; order-independent across command insertion orders; emits `PiercingLanceFired` before its hits with `(EndX, EndY)` at the board edge even on 0 hits (no `ActionCancelled`); skips firing when on the board edge facing outward (`end == origin`).
  - **`ReflectShield`:** takes `5` and reflects `10` on base `10` hit; multi-reflect stacks per shielded target (`30` total dmg vs 3 `ReflectShield` enemies in one swing); non-recursive vs another `ReflectShield`; ignores friendly hits; kill credit dedupes when reflect + melee both hit on lethal tick.
  - **`ShockwaveCore`:** unpickupable while arming; if a bot remains on `(p.X, p.Y)` after arming hits `0` in tick `T` Phase 5, it auto-collects in Phase 2 of `tick + 1` (emitting `PowerUpPicked` on `tick + 1`) and detonates in Phase 3 of `tick + 1`; stepping off in Phase 2 of `tick + 1` leaves it uncollected; emits `ShockwaveDetonated` (using queued pickup position and `Radius = 2`) before its hits, including in an empty 5×5 area; deals `40` dmg to enemies in `5×5` only; no reflect triggered.
  - **Cast events & kill credit:** cast events carry no damage/victim data and leave `Mark0HealthEntitiesAsDead()` kill credit unchanged.
  - **Friendly fire kept:** regular melee between allies still deals damage with `Kills == 0` on kill.
  - **Determinism & JSON:** identical seed + commands match exactly; enums serialize as strings; `ActiveBuff?` serializes as `null` when unbuffed and `{ type, ticksRemaining }` when active; new cast events round-trip with their `[JsonDerivedType]` discriminators; old 9-arg `EntitySnapshot` / 3-arg `GridSnapshot` JSON deserializes with defaults (`Buff = null`).
- **`tests/Arena.Desktop.Tests/EventFeedViewModelTests.cs`:** verify formatting and `All` / `Mine` filtering for the new events, and confirm the three cast events are skipped (`null`, not `"-"`).

---

## Rough Time Estimate

| Part | Effort |
|---|---|
| **Contracts & Events** | ~30–45 min |
| **Simulation Core** | ~1.5–2 hours |
| **Unit Tests** | ~1 hour |
| **Desktop UI** | ~30–45 min |
| **Manual Playtest & Tuning** | ~30 min |
| **Total** | **~4–5 hours** (~3–3.5 hours backend + tests) |
