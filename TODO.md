

# Persistence Restart Cleanup (`Arena.Server`)

Aborted/interrupted matches do not count toward match stats or `leaderboard:global`; `MatchParticipant` (completed matches only) is the single source of truth, and Redis `leaderboard:global` is rebuilt from it on startup.

- [ ] In [PersistenceWorker.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs):
  - In `RehydrateRedisAsync` ([lines 58-102](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L58-L102)):
    - Query stale `MatchRecord` rows with `Status == MatchStatus.InProgress`.
    - Delete their orphaned `KillEventRecord` rows (`ExecuteDeleteAsync`).
    - Mark them `MatchStatus.Aborted` with `EndedAt = DateTimeOffset.UtcNow`, call `SaveChangesAsync`, and log the aborted count.
    - Rebuild `leaderboard:global` solely from `MatchParticipant` (kills from aborted matches roll back on restart).
  - Remove the unused `leaderboard:match:{matchId}` Redis key:
    - Startup rebuild block in `RehydrateRedisAsync` ([lines 78-101](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L78-L101)).
    - Live `SortedSetIncrementAsync` in `EntityDeathEvent` ([line 171](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L171)).
    - `KeyDeleteAsync` in `MatchEnded` ([line 208](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L208)).
  - Wrap `RehydrateRedisAsync(stoppingToken)` ([line 20](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L20)) in error handling / retry so a startup Redis or SQLite hiccup doesn't exit `PersistenceWorker`.
  - In `MatchEnded` ([lines 202-204](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L202-L204)), run `SaveChangesAsync(ct)` *before* `ExecuteDeleteAsync` on `KillEventRecord` (or wrap both in a transaction) so a failed save doesn't wipe kill events while leaving the match `InProgress`.
  - Handle `MatchStarted` persistence failure ([line 34](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L34)) so `_currentDbMatchId` doesn't silently stay `null` for the rest of the match.
- [ ] Verify: `dotnet test tests\Arena.Server.Tests\Arena.Server.Tests.csproj`
- [ ] Optional: add a `PersistenceWorker` restart test verifying stale `InProgress` matches become `Aborted`, their `KillEventRecord` rows are deleted, and `leaderboard:global` reflects `MatchParticipant` only.
- [ ] Optional: delete any leftover `leaderboard:match:*` keys from existing Redis instances if any are still running.

---

# Reliability Follow-ups (`Arena.Server` & `Arena.Desktop`)

- [ ] **Guard `LeaderboardBroadcaster` loop** ([LeaderboardBroadcaster.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/LeaderboardBroadcaster.cs#L11-L23)):
  - Wrap the Redis `SortedSetRangeByRankWithScoresAsync` + broadcast inside `try/catch` (and log errors) so a transient Redis hiccup doesn't stop the 2 s broadcast loop until restart.
- [ ] **Optional: guard `ArenaWorker` tick loop** ([ArenaWorker.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/ArenaWorker.cs#L26-L49)):
  - Wrap tick execution in `try/catch` so an unexpected exception doesn't stop the 20 Hz simulation loop.
- [ ] **Fix `_pendingSpawns` mismatch on cancelled joins** ([EntityRosterViewModel.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/ViewModel/EntityRosterViewModel.cs#L91)):
  - Hitting `MaxEntitiesPerPlayer` in [Arena.Commands.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.Commands.cs#L62) emits `ActionCancelled` with `CommandType: "JoinCommand"`, not `"Join"`, so `_pendingSpawns` never decrements on that path.
  - `"Join"` failures in [Arena.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.cs#L144) and [Arena.Commands.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Core/Arena.Commands.cs#L163) carry no `PlayerId`, so another player's failed join also decrements the local `_pendingSpawns`.
- [ ] **Flush tick coalescer on logout** ([ArenaViewModel.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/ViewModel/ArenaViewModel.cs#L98-L103)):
  - Call `_coalescer.TryConsume(out _, out _, out _)` in `ClearTrackedEntities()` so an already-queued `Render`-priority `DrainPendingTicks` callback can't repopulate `LatestSnapshot`, `_trackedEntities`, `MatchId`, standings, or feed with stale pre-logout data after `ResetArenaState()`.
- [ ] **Optional: expand `Arena.Server.Tests`**:
  - Currently only covers `PlayerConnectionTrackerTests` (5 tests); add tests for `PersistenceWorker`, `LeaderboardBroadcaster`, and `ArenaBroadcaster`.
- [ ] **Bound `eventChannel` in `Arena.Bot.Worker`** ([Worker.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Bot.Worker/Worker.cs#L22-L30)):
  - `snapshotChannel` is bounded (`1`, `DropOldest`), while `eventChannel` is unbounded. Cap it (e.g., `500` batches with `DropOldest` — ~25 s at 20 Hz) to bound memory if the worker stalls.
- [ ] **Clamp respawn countdown upper bound** ([OwnedEntityState.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Desktop/Models/OwnedEntityState.cs#L56-L61)):
  - Change `Math.Max(0, ...)` to `Math.Clamp(..., 0, GameRules.RespawnTicks / GameRules.TicksPerSecond)` so a `Tick = 0` rollover/placeholder snapshot while `DiedAtTick` is still set can't spike the countdown above `3.0s`.