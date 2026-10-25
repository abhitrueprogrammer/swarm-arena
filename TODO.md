# TODO

## Phase 1: Simulation core


### Simulation behavior

- **Simultaneous movement.** Resolve all move intents together. Block conflicting destinations, swaps, and moves into entities that do not successfully move. Preserve the rule that the last action for an entity wins.

- **Dead entity handling.** Dead entities must not occupy grid cells or process movement and attack commands.
- **Safe attacks.** Attacking an empty or out-of-bounds tile should be a no-op rather than throwing.
- **Simultaneous combat.** Resolve all attacks against post-movement positions before applying deaths. Support mutual attacks and multiple attackers receiving final-blow credit.
- **Combat values.** Set the base attack damage to the specified 25 and apply any future damage modifiers through entity behavior rather than direct mutation.
<!-- - **Power-ups.** Spawn a power-up on an empty tile every 100 ticks, pick it up when an entity moves onto it, implement capped healing, and implement a 40-tick damage boost with expiration. -->
- **Lifecycle commands.** Lifecycle commands are processed in their own phase, but joining a new entity is not yet supported because `ProcessCommand` requires the entity to already be registered. Add a proper join path, reject duplicate joins, and make disconnect idempotent and safe for dead or absent entities.
- **Match lifecycle.** End matches after 6,000 ticks, publish the winner using the kills/deaths/ID tiebreak, and reset or create the next match.

### Tests

Add discoverable unit tests covering:

- simultaneous movement conflicts, swaps, chains, and last-command-wins behavior
- mutual attacks and multiple attackers receiving kill credit
- dead entities not acting or occupying cells
- safe attacks against empty and out-of-bounds tiles
- respawn exactly 60 ticks after each entity dies
- power-up spawning, capped healing, and boost expiration
- match completion and winner tiebreaking
- deterministic results for the same seed and commands

## break arena into differnt file