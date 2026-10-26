# TODO

## Phase 1: Simulation core

Done when every rule in the README has a passing test. `Arena.Step(commands) → (snapshot, events)` exists and builds, but most rules are only partly implemented and there are no tests yet.

### Bugs in current code


- **Entity IDs can collide.** New IDs are `_entities.Count`, which repeats after a disconnect. Use a monotonic counter.

### Simulation behavior

- **Simultaneous movement.** Resolve all move intents together against pre-move positions. If two or more entities target the same tile, none move. Block swaps. Block moves into entities that do not move successfully (decide whether chains into vacated tiles are allowed and write it down). Last action for an entity wins (already handled by `TickCommands.Collapse`).
- **Simultaneous combat.** Apply all attacks against post-movement positions before any death is decided. Emit one death event per victim listing every attacker that landed a hit that tick, instead of one event per attacker. Credit each of those attackers with a kill.
- **Deaths phase owns death events.** Combat currently emits `EntityDeathEvent` and records kills; move that into the deaths phase so events come out in phase order.
- **Respawns.** Emit a `Respawn` event with the new position (currently only `Console.WriteLine`). Confirm respawn lands exactly 60 ticks after death.
- **Power-ups.** Not started. Add a power-up type (heal, damage boost) and track power-up tiles on the grid separately from entities. Every 100 ticks spawn one on an empty tile and emit `PowerUpSpawned`. An entity picks it up by moving onto it and `PowerUpPicked` is emitted. Heal restores 25 HP, capped at 100. Damage boost doubles damage for 40 ticks, then expires.
- **Match lifecycle.** Emit `MatchStarted(MatchId, Seed)` at the start. End after 6,000 ticks, pick the winner with `GetWinner` (kills, then fewest deaths, then ID), emit `MatchEnded`, and reset for the next match.
- **Snapshot contents.** Add the tick number and power-ups to `GridSnapshot`.

### Cleanup

- **Events match the README.** Pick one of `EntityDeathEvent` and `Kill` and delete the other. Give `PowerUpPicked`, `Kill`, `Respawn`, `PowerUpSpawned`, and `MatchEnded` constructors and `int` IDs (they use `string` IDs now). Grid coordinates should be `int`, not `float`. Put `Events.cs`, `Direction.cs`, and `TickCommands.cs` in the `Arena.Contracts` namespace.
- **No console output in the core.** Remove the `Console.WriteLine` calls from `Arena`; anything worth logging should be an event.
- **Unused `TickCommands.Tick`.** Check it against the arena's tick or remove it.
- **Break `Arena` into separate files.** For example, one per phase (movement, combat, deaths, spawns). Consider moving the mutable `Grid` and `Entity` from `Arena.Contracts` into `Arena.Core` so Contracts only holds commands, events, and snapshots.

### Tests

`tests/Arena.Core.Tests/UnitTest1.cs` is empty. Replace it with discoverable unit tests, all using a seeded `Arena`, covering:

- moves update position and free the old cell
- simultaneous movement conflicts, swaps, chains, and last-command-wins behavior
- out-of-bounds moves are cancelled
- mutual attacks and multiple attackers receiving kill credit
- dead entities not acting or occupying cells
- safe attacks against empty and out-of-bounds tiles
- respawn exactly 60 ticks after each entity dies
- power-up spawning every 100 ticks, pickup on move, capped healing, and boost expiration
- duplicate joins and disconnects
- match completion and winner tiebreaking
- deterministic results for the same seed and commands (compare snapshots and events)

## Later phases

- **Rejoin window (Phase 4).** Disconnect currently removes the entity immediately. Keep it for 10 seconds so the player can rejoin as the same entity, and emit `EntityRemoved` only when the window expires.
