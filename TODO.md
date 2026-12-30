

# Persistence Restart Cleanup (`Arena.Server`)

Aborted/interrupted matches do not count toward match stats or `leaderboard:global`; `MatchParticipant` (completed matches only) is the single source of truth, and Redis `leaderboard:global` is rebuilt from it on startup.

- [x] In [PersistenceWorker.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs) & [Program.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Program.cs):
  - Fail fast with a clear critical log in [Program.cs](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Program.cs#L33-L46) if Redis is unreachable on startup (`RedisConnectionException` caught, logged, and rethrown).
  - In `RehydrateRedisAsync` ([lines 58-102](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L58-L102)):
    - Query stale `MatchRecord` rows with `Status == MatchStatus.InProgress && ServerRunId != _serverRunId`.
    - Inside a single transaction: delete their orphaned `KillEventRecord` rows (`ExecuteDeleteAsync`), mark them `MatchStatus.Aborted` with `EndedAt = DateTimeOffset.UtcNow`, call `SaveChangesAsync`, commit, and log the aborted count.
    - Rebuild `leaderboard:global` solely from `MatchParticipant` (kills from aborted matches roll back on restart).
  - Remove the unused `leaderboard:match:{matchId}` Redis key (startup rebuild, live increment, and `MatchEnded` delete).
  - In `MatchStarted` ([lines 112-145](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L112-L145)):
    - Reset `_matchStats.Clear()`, `_currentDbMatchId = null`, and `_pendingKills.Clear()` before writing to the DB.
    - Rethrow cancellation; on other insert failures, log a warning and leave `_currentDbMatchId = null` so the match runs unranked.
  - In `EntityDeathEvent` ([lines 151-196](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L151-L196)):
    - Wrap `SortedSetIncrementAsync("leaderboard:global", ...)` in `try/catch` (and log errors) so a transient Redis hiccup doesn't abort the rest of the batch.
  - In `MatchEnded` ([lines 198-230](file:///D:/git/sexy_sexy_arena/src/Arena.Server/Services/PersistenceWorker.cs#L198-L230)):
    - Wrap `ExecuteDeleteAsync` on `KillEventRecord` and `SaveChangesAsync(ct)` in a single transaction (`BeginTransactionAsync`) before resetting `_pendingKills`, `_matchStats`, and `_currentDbMatchId`.
- [x] Verify: `dotnet test tests\Arena.Server.Tests\Arena.Server.Tests.csproj`
- [x] Add a `PersistenceWorker` restart test ([PersistenceWorkerTests.cs](file:///D:/git/sexy_sexy_arena/tests/Arena.Server.Tests/PersistenceWorkerTests.cs)) verifying stale `InProgress` matches become `Aborted`, their `KillEventRecord` rows are deleted, and `leaderboard:global` reflects `MatchParticipant` only; runs `RehydrateRedisAsync` twice to verify nothing double-counts.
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