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
   - **Match-Ended Banner**: when `MatchEnded` (`WinnerID`, `MatchId`, `Tick`) arrives, display a dismissible/auto-fading banner (`Match #MatchId ended — Winner: Player WinnerID`).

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
   - Category filter tabs/chips: `All`, `Mine` (involves `LocalPlayerId` or owned `EntityId`), `Kills & Matches`, `Warnings / Cancelled` (ICollectionView).
   - Auto-scroll toggle + `Clear` button.

3. **Transient Visual Effects in `ArenaGridCanvas`**
   - `TransientVisualEffect` stores `Kind` (`HitFlash`, `DeathBurst`, `SpawnPulse`, `LanceBeam`, `Sweep`, `Blast`, `ShieldReflect`), `X`, `Y`, `TargetX`, `TargetY`, `Radius`, `CreatedUtc`, `DurationMs` (`250–1500 ms`).
   - Generate effects from drained tick events (cap active FX list at 100 to prevent unbounded growth if minimized):
     - **Cast/shape events** (draw attack shape once, even on 0 hits — no deduping needed):
       - `PiercingLanceFired` → `LanceBeam` from `(OriginX, OriginY)` to `(EndX, EndY)` (full ray to board edge).
       - `WhirlwindSwung` → `Sweep` centered on `(X, Y)` (3×3).
       - `ShockwaveDetonated` → `Blast` centered on `(X, Y)` with `Radius` (5×5).
     - **`EntityHitEvent`** (victim reaction, routed by `Source`):
       - `Melee` → red flash on `VictimId` tile (lookup coordinates from previous/current snapshot) + directional strike line from attacker to victim (`~250 ms`).
       - `Reflect` → `ShieldReflect`: cyan shield flash on `AttackerId` (shield owner) + cyan line back to `VictimId` (do not infer from snapshot, since the buff may have expired or been cleared by death that tick).
       - `Whirlwind`, `PiercingLance`, `Shockwave` → victim flash only (no strike line; shape already drawn by the cast event).
     - `EntityDeathEvent` → expanding ring / faint skull/X marker at last known victim coordinates (`~1200 ms`).
     - `EntityJoined` / `EntityRespawned` → cyan/green spawn pulse at `(X, Y)` (`~400 ms`).
   - Animate fade-out via a lightweight `DispatcherTimer` (30–60 Hz, enabled only while `_activeEffects.Count > 0`) calling `InvalidateVisual()`, pruning expired effects before rendering.

4. **Unit Tests in `tests/Arena.Desktop.Tests/`**
   - `LeaderboardViewModelTests`: grouping/sorting matches `ArenaObject.GetWinner()` tie-breakers; `OnLeaderboard` updates Global Top 5.
   - `EventFeedViewModelTests`: ring buffer never exceeds 300 entries; `Mine`, `Kills & Matches`, and `Warnings` filters match expected events.

5. **Match-End Countdown Timer**
   - Compute remaining time directly from `GridSnapshot.Tick` in each tick response (no extra client `DispatcherTimer` needed; matches the server clock and handles reconnects automatically):
     - Constants matching server defaults: `MatchDurationTicks = 6000` (`src/Arena.Core/Arena.cs`) and `TicksPerSecond = 20.0` (matching `OwnedEntityState.UpdateRespawnCounter`).
     - `remainingTicks = Math.Max(0, MatchDurationTicks - grid.Tick)`
     - `remainingSeconds = remainingTicks / TicksPerSecond` (formatted as `mm:ss`, e.g., `05:00` → `00:00`).
   - Update on every drained tick where `grid is not null`, and reset/clear on `MatchEnded` and logout (`ClearForLogout()` / `ResetArenaState()`).
   - Display in `LeaderboardView.xaml` (e.g., in the `Current Match` header) and/or the `MainWindow.xaml` top bar next to `Arena.MatchId`.
   - Note: `MatchStarted` and `GridSnapshot` do not currently include `matchDurationTicks`, so the client defaults to `6000`; expose it from the server later if non-default match durations are used.
   - Add unit tests verifying tick-driven countdown math (`Tick = 0` → `05:00`, mid-match, clamped at `00:00` when `Tick >= MatchDurationTicks`) and reset on `MatchEnded` / logout.

## Verification
- `dotnet test tests/Arena.Desktop.Tests` passes leaderboard, event feed, and countdown timer tests.
- Run full match or short-tick test match against `Arena.Server` + `Arena.Bot.Worker`: verify Global Top 5 updates every 2s, Match Standings update live, the match-end countdown tracks `GridSnapshot.Tick` down to `00:00` and resets on the next match, hit/kill/spawn/cancelled events appear with filters working, transient FX fade cleanly, and memory stays flat across a full 6000-tick match + reset.
