# TODO

## Phase 1: Simulation core

`Arena.Step` and the basic grid/entity lifecycle are in place. The remaining work is:

- [ ] Replace the current sequential movement with true simultaneous resolution, including swaps and chains.
- [ ] Make combat simultaneous and resolve all deaths afterward.
- [ ] Emit one `Kill` event per victim with all contributing attackers, and credit every attacker.
- [ ] Add power-ups: spawning every 100 ticks, pickup, capped healing, damage boost, and boost expiry.
- [ ] Add tick and power-up data to `GridSnapshot`.
- [ ] Complete match lifecycle events: `MatchStarted`, `MatchEnded`, match reset, and the 6,000-tick boundary.
- [ ] Use the README event contract consistently. Remove `EntityDeathEvent`/`WinnerDeclared` if `Kill`/`MatchEnded` are the chosen events, and fix remaining string/float event fields.
- [ ] Remove console output from `Arena`.
- [ ] Put `Direction` and `TickCommands` in `Arena.Contracts`; validate or remove `TickCommands.Tick`.
- [ ] Make respawn publish the README's `Respawn` event and verify the exact 60-tick timing.
- [ ] Replace the empty test file with seeded tests for movement, combat, deaths, respawns, power-ups, lifecycle commands, match completion, and deterministic results.

## Later phases

- **Phase 4:** Add the 10-second rejoin window. A disconnect should keep the entity available for rejoining and emit `EntityRemoved` only when the window expires.
