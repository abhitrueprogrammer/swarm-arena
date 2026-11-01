<!-- 1. Power-ups are completely missing
The Phase 1 rules require:

Spawn every 100 ticks
Spawn only on an empty tile
Heal power-up restores 25 HP, capped at 100
Damage boost doubles damage
Boost expires after 40 ticks
Pickup occurs when moving onto the tile
PowerUpSpawned and PowerUpPicked events
None of this is implemented. It is explicitly still open in TODO.md:7. -->

<!-- This alone means Phase 1 is not complete. -->

3. Grid.Reset() leaves the grid unusable
Grid.Reset() clears the cells and free-cell list, but never repopulates the free cells.

After the first match:

All cells appear unavailable.
New players cannot join.
Dead players cannot respawn.
Future power-ups cannot spawn.
This makes the required automatic match restart impossible.

7. There are no meaningful Phase 1 tests
UnitTest1.cs is empty.

The README says Phase 1 is complete when the rules have passing tests. Currently there are no tests proving:

Movement conflicts
Swap blocking
Simultaneous attacks
Death resolution
Kill attribution
Respawn timing
Power-up behavior
Match boundary behavior
Reset behavior
Deterministic seeded results
This is a formal completion blocker, not just missing test quality.

