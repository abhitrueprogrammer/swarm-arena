# Phase 4: Leaderboard, Standings, Event Feed & Visual Effects

## Files to Create/Update in `src/Arena.Desktop/`
- `Models/MatchStandingsRow.cs`
- `Models/EventFeedItem.cs`
- `Models/TransientVisualEffect.cs`
- `ViewModels/LeaderboardViewModel.cs` & `Views/Controls/LeaderboardView.xaml`
- `ViewModels/EventFeedViewModel.cs` & `Views/Controls/EventFeedView.xaml`
- Update `Controls/ArenaGridCanvas.cs` + `ViewModels/ArenaViewModel.cs`

## Implementation Steps

1. **`LeaderboardViewModel` + `LeaderboardView.xaml`**
   - **Global Top 5**: bound to `OnLeaderboard(LeaderboardEntry[] top5)` (pushed every 2s by `LeaderboardBroadcaster`). Display rank `1..5`, `PlayerId`, `Kills` (note `LeaderboardEntry.Kills` is `double`).
   - **Current Match Standings**: computed on UI tick update from `GridSnapshot.Entities` grouped by `PlayerId`:
     - `Kills = g.Sum(e => e.Kills)`
     - `Deaths = g.Sum(e => e.Deaths)`
     - `AliveCount = g.Count(e => e.IsAlive)`
     - Sort descending by `Kills`, then ascending by `Deaths`, then `PlayerId` (matches `ArenaObject.GetWinner()`).
     - Highlight `PlayerId == LocalPlayerId`.
   - **Match-Ended Banner**: when `MatchEnded` (`WinnerID`, `MatchId`, `Tick`) arrives, display a dismissible/auto-fading banner (`Match #MatchId ended at tick Tick — Winner: Player WinnerID`).

2. **`EventFeedViewModel` + `EventFeedView.xaml`**
   - Ring-buffered `ObservableCollection<EventFeedItem>` capped at `const int MaxFeedItems = 300` (removing oldest when exceeded).
   - Format exact `Arena.Contracts` events:
     - `MatchStarted(MatchId, Seed)`
     - `MatchEnded(Tick, WinnerID, MatchId)`
     - `EntityJoined(Tick, EntityId, PlayerId, X, Y)`
     - `EntityRemoved(Tick, EntityId)`
     - `EntityHitEvent(Tick, AttackerId, VictimId, Damage, AttackerPlayerId, VictimPlayerId)`
     - `EntityDeathEvent(Tick, VictimID, KillerIDs, VictimPlayerId, KillerPlayerIds)`
     - `EntityRespawned(Tick, EntityId, X, Y)`
     - `ActionCancelled(Tick, EntityId, CommandType, Reason)`
     - `ReceiveMessage(string message)` and `BotRunnerService` strategy fault messages.
   - Category filter tabs/chips: `All`, `Mine` (involves `LocalPlayerId` or owned `EntityId`), `Kills & Matches`, `Warnings / Cancelled`.
   - Auto-scroll toggle + `Clear` button.

3. **Transient Visual Effects in `ArenaGridCanvas`**
   - `TransientVisualEffect` stores `Kind` (`HitFlash`, `DeathBurst`, `SpawnPulse`), `X`, `Y`, `TargetX`, `TargetY`, `CreatedUtc`, `DurationMs` (`250–1500 ms`).
   - Generate effects from drained tick events (cap active FX list at 100 to prevent unbounded growth if minimized):
     - `EntityHitEvent` → red flash on `VictimId` tile (lookup coordinates from previous/current snapshot) + directional strike line from attacker to victim (`~250 ms`).
     - `EntityDeathEvent` → expanding ring / faint skull/X marker at last known victim coordinates (`~1200 ms`).
     - `EntityJoined` / `EntityRespawned` → cyan/green spawn pulse at `(X, Y)` (`~400 ms`).
   - Animate fade-out via a lightweight `DispatcherTimer` (30–60 Hz, enabled only while `_activeEffects.Count > 0`) calling `InvalidateVisual()`, pruning expired effects before rendering.

4. **Unit Tests in `tests/Arena.Desktop.Tests/`**
   - `LeaderboardViewModelTests`: grouping/sorting matches `ArenaObject.GetWinner()` tie-breakers; `OnLeaderboard` updates Global Top 5.
   - `EventFeedViewModelTests`: ring buffer never exceeds 300 entries; `Mine`, `Kills & Matches`, and `Warnings` filters match expected events.

## Verification
- `dotnet test tests/Arena.Desktop.Tests` passes leaderboard and event feed tests.
- Run full match or short-tick test match against `Arena.Server` + `Arena.Bot.Worker`: verify Global Top 5 updates every 2s, Match Standings update live, hit/kill/spawn/cancelled events appear with filters working, transient FX fade cleanly, and memory stays flat across a full 6000-tick match + reset.
