# TODO

## Phase 1: Simulation core


### Simulation behavior

- **Simultaneous movement.** Resolve all move intents together. Block conflicting destinations, swaps, and moves into entities that do not successfully move. Preserve the rule that the last action for an entity wins.

<!-- - **Power-ups.** Spawn a power-up on an empty tile every 100 ticks, pick it up when an entity moves onto it, implement capped healing, and implement a 40-tick damage boost with expiration. -->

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