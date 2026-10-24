Here's what's still missing or not yet matching the spec, leaving Events aside.

## Missing features

- **One action per tick, last wins.** `Step` processes every command it receives. Before the phases run, you need to collapse the list to the last command per `EntityId`.
- **Simultaneous movement.** Moves are currently applied one at a time, so the outcome depends on list order. For example, A can't move into a tile B is leaving if A is processed first. The spec needs three passes: compute all intended destinations, cancel any destination targeted by two or more bots, cancel A↔B swaps, then apply the rest (see the sketch below).
- **Per-entity respawn timer.** `tick % 60 == 0` respawns everyone at the global 60-tick mark, so a bot that died on tick 59 comes back after 1 tick. Store a `DiedAtTick` on each entity and respawn when `tick - DiedAtTick >= 60`.
- **Power-ups.** None of this exists yet. You need to spawn one on an empty tile every 100 ticks, pick it up when a bot moves onto it, apply heal (+25, capped at 100) or damage boost (2× for 40 ticks, which needs a `BoostExpiresAtTick`), and expire the boost.
- **Match lifecycle.** You need to end the match at 6,000 ticks, determine the winner (your `GetWinner` already has the right tiebreak), and reset kills, deaths, and positions for a new match.
- **Immutable snapshot.** `Step` returns the live, mutable `Grid`. The plan calls for an immutable snapshot, such as a record holding the tick and an array of entity states, so later phases can read it safely from other threads.

## Bugs against the rules

- **Deaths are counted every tick.** `Mark0HealthEntitiesAsDead` matches every entity with 0 HP, including ones already dead, so `Deaths++` runs each tick until respawn. Filter with `e.IsAlive && e.Health <= 0`.
- **Dead bots stay on the grid.** They still block movement and can still be attacked. Remove them from the grid when they die. Also make sure `RespawnEntity` doesn't leave a stale cell behind.
- **Dead bots can act.** Skip move and attack commands from entities where `!IsAlive`.
- **Attacking empty space crashes `Step`.** `AttackAction` throws on a null target, and the attack case doesn't catch it. Attacking an empty tile or an out-of-bounds tile should just do nothing.
- **Kill credit can go to the wrong attacker.** An attack on a target that's already at 0 HP still subtracts health and counts as a kill. It's probably fine within the same tick, since that matches the rule that each attacker on the final blow gets credit. However, it relies on `IsAlive` only flipping later, so it's fragile. It's cleaner to collect damage per target during combat, then decide deaths and credit in the Deaths phase.
- **Damage amount isn't verified.** Check that `AttackPower` is 25, and that it doubles while a damage boost is active.
- **`Join` can't work.** `ProcessCommand` looks up the entity in `_entities` first and throws if it isn't found, so `Join` can never add a new bot. `Step` also doesn't process Join or Disconnect at all. Handle these before movement, or through a separate path.

## Tests (the definition of done)

The plan requires a passing test for each rule. The minimum set covers:

- two bots targeting the same tile, where neither moves
- a swap that gets blocked
- a chain move, where A moves into B's old tile while B moves away
- mutual attacks, where both bots take damage
- a double kill credit
- respawn happening exactly 60 ticks after death
- power-up spawning every 100 ticks
- heal being capped at 100
- boost expiring after 40 ticks
- last command winning
- a deterministic result for a given seed

Here's a sketch of the simultaneous movement pass:

```csharp
var intents = moves
    .Select(m => (Entity: Get(m.EntityId), Dest: DirectionExtensions.GetDestinationCoords(...)))
    .Where(i => i.Entity.IsAlive && InBounds(i.Dest))
    .ToList();

var contested = intents.GroupBy(i => i.Dest).Where(g => g.Count() > 1)
                       .SelectMany(g => g).Select(i => i.Entity).ToHashSet();

var swaps = intents.Where(a => intents.Any(b => b.Entity != a.Entity
                       && b.Dest == (a.Entity.X, a.Entity.Y)
                       && a.Dest == (b.Entity.X, b.Entity.Y)))
                   .Select(i => i.Entity).ToHashSet();

// apply remaining moves; a destination is free if it's empty, or its occupant is also moving away successfully
```

The last comment hides one subtlety: bots stuck behind a blocked bot. If B can't move, A can't move into B's tile either, so resolve this iteratively until nothing changes.