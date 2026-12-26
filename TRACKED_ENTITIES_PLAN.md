# Tracked Entities Plan (`Arena.Desktop` — Single Client-Side Source of Truth)

Centralizes the **snapshot + events reconciliation** into `ArenaViewModel` so `LeaderboardViewModel`, `SelectedEntity` (bottom bar), `EntityRosterViewModel`, and future Phase 4 visual effects (`HitFlash` / `DeathBurst`) all read from one dictionary instead of duplicating dead-entity logic or adding a `Standings` field to `GridSnapshot`.

**Server/contracts untouched:** `Arena.Core`, `Arena.Contracts`, and `Arena.Server` need no changes for this plan.

---

## Step 1: Add `TrackedEntity` Model

### Create `src/Arena.Desktop/Models/TrackedEntity.cs`
Immutable snapshot-like record representing any known entity (living **or** dead) on the client:

```csharp
namespace Arena.Desktop.Models;

public sealed record TrackedEntity(
    int Id,
    int PlayerId,
    int X,
    int Y,
    bool IsAlive,
    int Deaths,
    int Kills,
    int Health,
    int AttackPower,
    int? DiedAtTick = null);
```

---

## Step 2: Move Reconciliation Into `ArenaViewModel`

**File:** `src/Arena.Desktop/ViewModel/ArenaViewModel.cs`

Move event + snapshot reconciliation out of `EntityRosterViewModel.OnTickReceived` (L63–L148) into `ArenaViewModel` so every UI consumer shares one authoritative entity table. *(One server quirk to preserve: on `MatchEnded`, keep entries and just reset their stats—`ArenaObject.ResetBoard()` retains `_entities` and starts the next match without re-emitting `EntityJoined`.)*

### Fields, event & public API to update
Change `ArenaViewModel.TickReceived` to pass the updated tracked dictionary (leave `IArenaConnectionService.TickReceived` untouched so `BotRunnerService` isn't affected):

```csharp
public event Action<GridSnapshot?, IReadOnlyList<Event>, IReadOnlyDictionary<int, TrackedEntity>>? TickReceived;
```

Keep the backing dictionary private (add a public `IReadOnlyDictionary<int, TrackedEntity>` property later only if something outside `TickReceived` actually needs it):

```csharp
private readonly Dictionary<int, TrackedEntity> _trackedEntities = new();

public void ClearTrackedEntities()
{
    _trackedEntities.Clear();
    SelectedEntity = null;
}
```

### Helper to add: `ReconcileTrackedEntities(GridSnapshot? grid, IReadOnlyList<Event> events)`
Always apply **`events` first**, then **`grid.Entities` second** (because `grid` is always the latest snapshot from `TickStateCoalescer`, so living bots in `grid` are authoritative even if a death + respawn happened in the same coalesced batch):

```csharp
private void ReconcileTrackedEntities(GridSnapshot? grid, IReadOnlyList<Event> events)
{
    foreach (var ev in events)
    {
        switch (ev)
        {
            case EntityJoined e:
                if (!_trackedEntities.ContainsKey(e.EntityId))
                {
                    _trackedEntities[e.EntityId] = new TrackedEntity(
                        e.EntityId, e.PlayerId, (int)e.X, (int)e.Y,
                        IsAlive: true, Deaths: 0, Kills: 0, Health: 100, AttackPower: 10);
                }
                break;

            case EntityDeathEvent e:
                if (_trackedEntities.TryGetValue(e.VictimId, out var victim))
                {
                    _trackedEntities[e.VictimId] = victim with
                    {
                        IsAlive = false,
                        Health = 0,
                        DiedAtTick = e.Tick,
                        Deaths = victim.Deaths + 1
                    };
                }
                break;

            case EntityRespawned e:
                if (_trackedEntities.TryGetValue(e.EntityId, out var respawned))
                {
                    _trackedEntities[e.EntityId] = respawned with
                    {
                        X = (int)e.X,
                        Y = (int)e.Y,
                        IsAlive = true,
                        DiedAtTick = null
                    };
                }
                break;

            case EntityRemoved e:
                _trackedEntities.Remove(e.EntityId);
                break;

            case MatchEnded:
                foreach (var (id, entity) in _trackedEntities.ToList())
                {
                    _trackedEntities[id] = entity with
                    {
                        IsAlive = true,
                        Health = 100,
                        DiedAtTick = null,
                        Kills = 0,
                        Deaths = 0
                    };
                }
                break;
        }
    }

    if (grid is not null)
    {
        foreach (var e in grid.Entities)
        {
            _trackedEntities[e.Id] = new TrackedEntity(
                e.Id, e.PlayerId, e.X, e.Y,
                IsAlive: true, e.Deaths, e.Kills, e.Health, e.AttackPower,
                DiedAtTick: null);
        }
    }
}
```

### Update `DrainPendingTicks()` (order matters!)
Call `ReconcileTrackedEntities` **before** updating `LatestSnapshot` (since `OnLatestSnapshotChanged` triggers `RefreshSelectedEntity()`) and **before** `TickReceived?.Invoke(grid, events, _trackedEntities)`:

```csharp
internal void DrainPendingTicks()
{
    if (_coalescer.TryConsume(out var grid, out var events, out var droppedEvents))
    {
        ReconcileTrackedEntities(grid, events);

        if (grid is not null)
        {
            LatestSnapshot = grid;
        }

        if (events.Count > 0)
        {
            foreach (var e in events)
            {
                HandleEvent(e);
            }
        }

        RefreshSelectedEntity();
        TickReceived?.Invoke(grid, events, _trackedEntities);
    }
}
```

### Simplify `RefreshSelectedEntity()` & `SelectedEntity` type (L26, L78–L96)
Change `SelectedEntity` from `EntitySnapshot?` to `TrackedEntity?`:
```csharp
[ObservableProperty]
TrackedEntity? selectedEntity;
```
And replace the old missing-entity fallback hack with a direct lookup:

```csharp
private void RefreshSelectedEntity()
{
    SelectedEntity = SelectedEntityId is int id && _trackedEntities.TryGetValue(id, out var found)
        ? found
        : null;
}
```
*(Zero XAML changes needed for the bottom status bar in `MainWindow.xaml` — its bindings `Id`, `PlayerId`, `Health`, `AttackPower`, `X`, `Y`, `Kills`, `Deaths`, and `IsAlive` already match `TrackedEntity`. Bonus fix: clicking a dead bot from the roster now shows its dead state immediately instead of staying blank.)*

---

## Step 3: Clear Cache on Logout

**File:** `src/Arena.Desktop/ViewModel/MainWindowViewModel.cs`

In `ResetArenaState()` (L74–L81), add:
```csharp
Arena.ClearTrackedEntities();
```

---

## Step 4: Finish `LeaderboardViewModel`

**File:** `src/Arena.Desktop/ViewModel/LeaderboardViewModel.cs`

Changes needed:
1. Move `LeaderboardRankedEntry` inside `namespace Arena.Desktop.ViewModel;`, replace the draft `Standings` record (which had `int IsLocalPlayer`) with `MatchStandingsRow` matching `LeaderboardView.xaml`, and mark the class **`public`** (`public partial class LeaderboardViewModel : ObservableObject`):
   ```csharp
   public sealed record MatchStandingsRow(
       int PlayerId,
       int Kills,
       int Deaths,
       int AliveCount,
       bool IsLocalPlayer);
   ```
2. Add `using Arena.Desktop.Models;` (for `TrackedEntity` in `OnTickReceived`), `using CommunityToolkit.Mvvm.Input;`, and `using System.Windows;`.
3. Store `private readonly ArenaViewModel _arena;` so you can read `_arena.LocalPlayerId`.
4. Add `Standings` property (bound by `LeaderboardView.xaml`):
   ```csharp
   [ObservableProperty]
   private MatchStandingsRow[] standings = Array.Empty<MatchStandingsRow>();
   ```
5. Add `DismissBannerCommand` (bound by the `✕` button in `LeaderboardView.xaml`):
   ```csharp
   [RelayCommand]
   private void DismissBanner() => IsBannerVisible = false;
   ```
6. Update `OnTickReceived` to `(GridSnapshot? grid, IReadOnlyList<Event> events, IReadOnlyDictionary<int, TrackedEntity> trackedEntities)` and compute `Standings` from `trackedEntities.Values` (project with `.ToArray()` instead of caching the dictionary reference across ticks):
   ```csharp
   var localPlayerId = _arena.LocalPlayerId;
   Standings = trackedEntities.Values
       .GroupBy(e => e.PlayerId)
       .Select(g => new MatchStandingsRow(
           PlayerId: g.Key,
           Kills: g.Sum(e => e.Kills),
           Deaths: g.Sum(e => e.Deaths),
           AliveCount: g.Count(e => e.IsAlive),
           IsLocalPlayer: g.Key == localPlayerId))
       .OrderByDescending(r => r.Kills)
       .ThenBy(r => r.Deaths)
       .ThenBy(r => r.PlayerId)
       .ToArray();
   ```
7. Marshal `OnLeaderboardUpdated` onto the UI thread via `Application.Current?.Dispatcher.BeginInvoke(...)` (matching `MainWindowViewModel` / `EntityRosterViewModel`), since `arenaService.LeaderboardReceived` fires on SignalR's background thread.
8. Add `ClearForLogout()` (clears `Standings`, `GlobalTop`, `BannerText`, `IsBannerVisible = false`) and call it from `MainWindowViewModel.LogoutAsync()`.
9. *(Reminder)* Ensure `LeaderboardEntry.Kills` is `int` in `src/Arena.Contracts/LeaderboardEntry.cs` and `(int)Math.Round(e.Score)` in `src/Arena.Server/Services/LeaderboardBroadcaster.cs` (or cast `(int)e.Score` in `LeaderboardViewModel`).

---

## Step 5: Wire `LeaderboardView` Into DI & `MainWindow`

1. **`src/Arena.Desktop/App.xaml.cs`** — register singleton in `ConfigureServices`:
   ```csharp
   services.AddSingleton<LeaderboardViewModel>();
   ```
2. **`src/Arena.Desktop/ViewModel/MainWindowViewModel.cs`** — inject `LeaderboardViewModel leaderboard`, expose:
   ```csharp
   public LeaderboardViewModel Leaderboard { get; }
   ```
   and call `Leaderboard.ClearForLogout();` inside `LogoutAsync()`.
3. **`src/Arena.Desktop/MainWindow.xaml`** — place in the top-right cell (`Grid.Column="3"`, `Grid.Row="0"`):
   ```xml
   <viewControls:LeaderboardView Grid.Row="0" DataContext="{Binding Leaderboard}" />
   ```

---

## Step 6: Simplify `EntityRosterViewModel` *(Optional — Can Do Now or Later)*

**File:** `src/Arena.Desktop/ViewModel/EntityRosterViewModel.cs`

Once Steps 1–5 are in, `EntityRosterViewModel.OnTickReceived` (L63–L148) no longer needs to reconcile death/respawn/match-end/stats itself.

### What stays in `EntityRosterViewModel` (roster-only concerns)
- `_pendingSpawns` decrement on `EntityJoined` and `ActionCancelled` (`CommandType == "Join"`)
- `ControlMode`, `StrategyId`, `LastFaultMessage`, `RespawnSecondsRemaining`
- Calling `_botRunnerService.SetStrategy(id, DefaultStrategyId)` when a new owned entity appears
- Calling `_botRunnerService.PauseEntity(id)` when an owned entity disappears (`EntityRemoved`)

### What gets removed from `EntityRosterViewModel`
- Its `EntityDeathEvent`, `EntityRespawned`, `MatchEnded` switch cases
- Its `grid.Entities.Where(...)` stats-copy loop
- Update `OnTickReceived` signature to `(GridSnapshot? grid, IReadOnlyList<Event> events, IReadOnlyDictionary<int, TrackedEntity> trackedEntities)` (add `using Arena.Desktop.Models;` if not already present)
- Instead, sync `OwnedEntities` from `trackedEntities.Values.Where(e => e.PlayerId == localPlayerId)`:
  - Add missing owned entities (+ `_botRunnerService.SetStrategy(...)`)
  - Copy `X, Y, Health, AttackPower, Kills, Deaths, IsAlive, DiedAtTick`
  - Remove `OwnedEntities` whose `EntityId` is no longer in `trackedEntities` (+ `_botRunnerService.PauseEntity(...)`)
  - If `grid is not null`, call `o.UpdateRespawnCounter(grid.Tick)` for any `!o.IsAlive`

### Existing test to note if you do Step 6
`tests/Arena.Desktop.Tests/EntityRosterViewModelTests.cs` (L863) currently asserts:
```csharp
Assert.Equal(0, entity.Deaths); // Do not manually increment; snapshot is source of truth.
```
Because `ArenaViewModel.ReconcileTrackedEntities` increments `Deaths` immediately on `EntityDeathEvent` (so the leaderboard doesn't drop for 3 seconds), update that assertion to `Assert.Equal(1, entity.Deaths)` if you refactor `EntityRosterViewModel` to copy `Deaths` from `TrackedEntities`. (If you skip Step 6 for now, that test stays green as-is.)

---

## Step 7: Tests to Add

1. **`tests/Arena.Desktop.Tests/ArenaViewModelTests.cs`** (new)
   - `EntityDeathEvent` keeps the entity in the `trackedEntities` passed to `TickReceived` with `IsAlive = false`, `Health = 0`, `DiedAtTick`, incremented `Deaths`, and preserved `(X, Y)`.
   - Selecting a bot *after* it died still populates `SelectedEntity` with `IsAlive = false`.
   - `EntityRespawned` + next snapshot restores `IsAlive = true` and overwrites stats authoritatively.
   - `EntityRemoved` removes it from `trackedEntities` and clears `SelectedEntity` if selected.
   - `MatchEnded` resets `Kills`/`Deaths`/`IsAlive`/`DiedAtTick` while keeping entries in `trackedEntities`.
   - `ClearTrackedEntities()` empties the dictionary and nulls `SelectedEntity`.
2. **`tests/Arena.Desktop.Tests/LeaderboardViewModelTests.cs`** (new)
   - Dead bot stays counted in `Standings` (`Kills`, `Deaths`, `AliveCount = 0`) during the respawn window.
   - Sorting matches `ArenaObject.GetWinner()` (`Kills` desc → `Deaths` asc → `PlayerId` asc).
   - `IsLocalPlayer` is `true` only for `Arena.LocalPlayerId`.
   - `OnLeaderboardUpdated` populates `GlobalTop` with 1-based `Rank`.
   - `MatchEnded` shows banner with `MatchId` and `WinnerId` (or `"No winner"` when `WinnerId == 0`); `DismissBannerCommand` hides it.
   - `ClearForLogout()` clears `Standings`, `GlobalTop`, and banner.

---

## Future Reuse Note (Phase 4 FX)
- `HitFlash` and `DeathBurst` in `ArenaGridCanvas` can look up last-known `(X, Y)` directly from the `trackedEntities` passed by `TickReceived` since `EntityHitEvent` and `EntityDeathEvent` only carry IDs.
- Because `EntityDeathEvent` leaves the entity in `trackedEntities` with its death tile, `DeathBurst` gets the exact coordinates automatically.
