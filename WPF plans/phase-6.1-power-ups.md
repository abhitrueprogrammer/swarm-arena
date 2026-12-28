# Phase 6.1: Power-Ups (`Arena.Contracts` / `Arena.Core` / `Arena.Desktop`)

Implements deterministic, tick-driven power-ups on the 32×32 arena, replacing the placeholder comment in [Arena.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L125) and the stale unused event records in [Events.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Contracts/Events.cs#L96-L120).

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

## Files to Create / Update

- `src/Arena.Contracts/GameRules.cs` *(done)* — centralized timing, grid, entity, and power-up constants shared across `Arena.Contracts`, `Arena.Core`, `Arena.Desktop`, `Arena.Server`, and tests.
- `src/Arena.Contracts/PowerUp.cs` *(done)* — `PowerUpType`, `DamageSource`, `ActiveBuff`, `PowerUpSnapshot`, `PowerUpTypeExtensions.IsTimedBuff()`.
- `src/Arena.Contracts/Entity.cs` *(done)* — constants aliased to `GameRules.*`, `ActiveBuff? Buff` property and helpers, reset hooks.
- `src/Arena.Contracts/Events.cs` *(done)* — replaced stale `PowerUpSpawned` / `PowerUpPicked`; added `PowerUpExpired`, `BuffExpired`, `PiercingLanceFired`, `WhirlwindSwung`, `ShockwaveDetonated`, and `EntityHitEvent.Source`.
- `src/Arena.Contracts/GridSnapshot.cs` — optional `ActiveBuff? Buff` on `EntitySnapshot` and `PowerUps` `init` property on `GridSnapshot`.
- `src/Arena.Contracts/Grid.cs` — pass `entity.Buff` in `CreateSnapshot()` (signature unchanged).
- `src/Arena.Core/Arena.cs` — mark `ArenaObject` as `partial`, call power-up hooks from `Step()` / `ResetBoard()`, use `TryGetRandomFreeCellExcludingPowerUps(...)`, update `ApplyHit` / `ResolveAttack`, and call `entity.ClearBuff()` in Phase 4.
- `src/Arena.Core/Arena.PowerUps.cs` *(new)* — `partial class ArenaObject` containing `_powerUps`, `_pendingShockwaves`, `_nextPowerUpId`, `RollPowerUpType`, `IsCentralOnly`, `HasPowerUpAt`, `TryGetRandomFreeCellExcludingPowerUps`, `TryPickupPowerUp`, `CollectPowerUps`, `ResolvePendingShockwaves`, `UpdatePowerUps`, and `ResetPowerUps`.
- `src/Arena.Desktop/Controls/ArenaGridCanvas.cs` — pickup icons, arming ring, entity buff rings, hover tooltip, match-reset cleanup.
- `src/Arena.Desktop/ViewModel/EventFeedViewModel.cs` — format/filter power-up events.
- `tests/Arena.Core.Tests/PowerUpTests.cs` *(new)* — deterministic simulation, edge-case, and JSON tests.
- `tests/Arena.Desktop.Tests/EventFeedViewModelTests.cs` — formatting and filter coverage for the new events.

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

4. **Update `GridSnapshot.cs` and `Grid.cs`:**

   In `EntitySnapshot`:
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
       ActiveBuff? Buff = null);
   ```

   In `GridSnapshot` (leave `[JsonConstructor]` unchanged):
   ```csharp
   public IReadOnlyList<PowerUpSnapshot> PowerUps { get; init; } = Array.Empty<PowerUpSnapshot>();
   ```
   *(Optional defensive copy:)*
   ```csharp
   private readonly IReadOnlyList<PowerUpSnapshot> _powerUps = Array.Empty<PowerUpSnapshot>();

   public IReadOnlyList<PowerUpSnapshot> PowerUps
   {
       get => _powerUps;
       init => _powerUps = (value ?? Array.Empty<PowerUpSnapshot>()).ToList().AsReadOnly();
   }
   ```

   In `Grid.CreateSnapshot()` (signature unchanged):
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

---

## Step 2: Simulation Core (`src/Arena.Core/Arena.cs` + `src/Arena.Core/Arena.PowerUps.cs`)

Mark `public partial class ArenaObject` in `Arena.cs` and keep power-up state/helpers isolated in `Arena.PowerUps.cs`.

### `src/Arena.Core/Arena.PowerUps.cs`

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

    private bool TryGetRandomFreeCellExcludingPowerUps(out int x, out int y, bool centralOnly = false)
    {
        var minX = centralOnly ? GameRules.CentralZoneMin : 0;
        var maxX = centralOnly ? GameRules.CentralZoneMax : _grid.Width - 1;
        var minY = centralOnly ? GameRules.CentralZoneMin : 0;
        var maxY = centralOnly ? GameRules.CentralZoneMax : _grid.Height - 1;

        for (var attempt = 0; attempt < 64; attempt++)
        {
            var cx = _random.Next(minX, maxX + 1);
            var cy = _random.Next(minY, maxY + 1);
            if (_grid.IsFree(cx, cy) && !HasPowerUpAt(cx, cy))
            {
                x = cx;
                y = cy;
                return true;
            }
        }

        for (var cx = minX; cx <= maxX; cx++)
        {
            for (var cy = minY; cy <= maxY; cy++)
            {
                if (_grid.IsFree(cx, cy) && !HasPowerUpAt(cx, cy))
                {
                    x = cx;
                    y = cy;
                    return true;
                }
            }
        }

        x = y = -1;
        return false;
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

            foreach (var target in _entities.Values)
            {
                if (!target.IsAlive || target.PlayerId == blast.PlayerId)
                {
                    continue;
                }

                if (Math.Abs(target.Position.X - blast.X) <= GameRules.ShockwaveRadius
                    && Math.Abs(target.Position.Y - blast.Y) <= GameRules.ShockwaveRadius)
                {
                    ApplyHit(owner, target, GameRules.ShockwaveDamage, DamageSource.Shockwave);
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

### `src/Arena.Core/Arena.cs`

1. **Free-cell calls:** use `TryGetRandomFreeCellExcludingPowerUps(out var x, out var y)` in `AddEntity`, `RespawnEntity`, and `StartMatch`.

2. **Phase 2 (right after movement loop):**
   ```csharp
   CollectPowerUps();
   ```

3. **Phase 3 (Combat):**
   ```csharp
   private void ApplyHit(Entity attacker, Entity target, int rawDamage, DamageSource source)
   {
       if (!target.IsAlive)
       {
           return;
       }

       if (target.Buff?.Type == PowerUpType.ReflectShield
           && target.PlayerId != attacker.PlayerId
           && source != DamageSource.Reflect)
       {
           var taken = (rawDamage + 1) / 2;
           target.TakeDamage(taken);
           Emit(new EntityHitEvent(tick, attacker.Id, target.Id, taken, attacker.PlayerId, target.PlayerId, source));

           if (source != DamageSource.Shockwave)
           {
               attacker.TakeDamage(rawDamage);
               Emit(new EntityHitEvent(tick, target.Id, attacker.Id, rawDamage, target.PlayerId, attacker.PlayerId, DamageSource.Reflect));
           }

           return;
       }

       target.TakeDamage(rawDamage);
       Emit(new EntityHitEvent(tick, attacker.Id, target.Id, rawDamage, attacker.PlayerId, target.PlayerId, source));
   }

   private void ResolveAttack(Entity entity, Direction direction)
   {
       switch (entity.Buff?.Type)
       {
           case PowerUpType.WhirlwindBlade:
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
               break;

           case PowerUpType.PiercingLance:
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
               break;

           default:
               var (targetX, targetY) = DirectionExtensions.GetDestinationCoords(
                   entity.Position.X, entity.Position.Y, direction);
               var meleeTarget = _grid.GetEntityAt(targetX, targetY);
               if (meleeTarget == null)
               {
                   Emit(new ActionCancelled(tick, entity.Id, nameof(AttackCommand), "No target entity at the specified direction."));
                   return;
               }

               ApplyHit(entity, meleeTarget, entity.AttackPower, DamageSource.Melee);
               break;
       }
   }
   ```
   Call `ResolveAttack(entity, attackCommand.Direction);` in `case AttackCommand attackCommand:`, then call `ResolvePendingShockwaves();` right after the `AttackCommand` loop.

4. **Phase 4 (Pass 2 of `Mark0HealthEntitiesAsDead()`):**
   ```csharp
   foreach (var entity in dyingEntities)
   {
       _grid.Remove(entity);
       entity.MarkDead(tick);
       entity.ClearBuff();
   }
   ```

5. **Phase 5 (strictly inside `else`):**
   ```csharp
   // 1. Respawn eligible dead entities
   foreach (var entity in _entities.Values.Where(e => !e.IsAlive).ToList())
   {
       if (entity.CanRespawn(tick, GameRules.RespawnTicks))
       {
           RespawnEntity(entity);
       }
   }

   // 2. Tick buffs on alive entities
   foreach (var entity in _entities.Values)
   {
       if (entity.IsAlive && entity.TickBuff() is { } expiredType)
       {
           Emit(new BuffExpired(tick, entity.Id, entity.PlayerId, expiredType));
       }
   }

   // 3. Arm, expire & spawn pickups
   UpdatePowerUps();
   ```

6. **Publish & Reset:**
   ```csharp
   // Publish (end of Step)
   var powerUpSnapshots = _powerUps.Count == 0
       ? Array.Empty<PowerUpSnapshot>()
       : _powerUps.ToArray();

   return (_grid.CreateSnapshot() with
   {
       Tick = tick,
       MatchId = _matchId,
       PowerUps = powerUpSnapshots
   }, _tickEvents.ToArray());

   // ResetBoard()
   tick = 0;
   ResetPowerUps();
   _grid.Reset();
   foreach (var entity in _entities.Values)
   {
       entity.ResetEntityStats();
   }
   ```
 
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
