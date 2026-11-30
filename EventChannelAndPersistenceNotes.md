# Event Channel & Persistence Worker: Architecture Findings and Fixes

This document summarizes what the **event channel** and **persistence worker** are in `ROADMAP.md` (Phase 4), the issues identified in the current `Arena.Server` / `Arena.Core` codebase, and the recommended fixes.

---

## 1. What "Event Channel" and "Persistence Worker" Mean

In `ROADMAP.md`, the simulation (`ArenaWorker`) runs on a single thread at **20 Hz** (one tick every 50 ms). The core rule is that **the simulation thread never waits on locks or I/O** (database queries, Redis calls, network sends).

* **Event Channel (`Channel<Event>`):**
  An in-memory, lossless, FIFO `System.Threading.Channels.Channel` fed by `ArenaWorker` after every `arenaState.Step(...)`. Every `Event` produced during a tick (`MatchStarted`, `EntityJoined`, `EntityDeathEvent`, `MatchEnded`, etc.) is pushed into it in exact tick and phase order.
* **Persistence Worker (`PersistenceWorker : BackgroundService`):**
  A dedicated background service that reads events from the event channel (`await foreach`) on its own thread and writes them to external storage:
  * **Redis (live leaderboard):** On `EntityDeathEvent`, increment player scores in sorted sets (`leaderboard:global`, `leaderboard:match:{id}`) so a 2-second top-5 broadcast can query them quickly.
  * **Database / PostgreSQL (history):** Record `matches` on `MatchStarted` / `MatchEnded`, batch-insert `kill_events` periodically (and on match end) instead of hitting the DB per kill, and write `match_participants` when a match ends.

---

## 2. Issues & Findings in the Current Codebase

### Issue 1: `publicationChannel` (`Capacity = 1, DropOldest`) can drop player events
* **Where:** `src/Arena.Server/Program.cs`, `src/Arena.Server/Services/ArenaPublication.cs`, `src/Arena.Server/Services/ArenaBroadcaster.cs`
* **What happens now:**
  `publicationChannel` is a bounded channel of size `1` with `BoundedChannelFullMode.DropOldest`, and `ArenaPublication` bundles both `GridSnapshot` and `IReadOnlyList<Event>` together.
* **Why it's a problem:**
  If `ArenaBroadcaster` takes longer than 50 ms on a SignalR broadcast, `ArenaWorker` overwrites the unread `ArenaPublication`:
  * Dropping an old **`GridSnapshot`** is **safe and desirable** because the next snapshot contains the full board state.
  * Dropping **`Events`** is **unsafe**: in `src/Arena.Bot.Worker/Worker.cs`, the bot client relies on `EntityJoined` inside `OnTick` to call `orchestrator.AssignStrategy(...)` and on `MatchEnded` to print match outcomes. Missing an `EntityJoined` leaves that entity with no strategy (`"No strategy assigned for entity ..."` in `EntityOrchestrator.cs`).

### Issue 2: A `Channel<T>` cannot be shared by two consumers
* **What happens if shared:**
  `System.Threading.Channels.Channel<T>` is a queue, not a pub/sub topic. If both `ArenaBroadcaster` and `PersistenceWorker` read from the same `ChannelReader<Event>`, whichever reads an event first removes it, and the other service never sees it.
* **Implication:**
  `ArenaBroadcaster` and `PersistenceWorker` must each have their own lossless event channel fed by `ArenaWorker`.

### Issue 3: DI container collision with two channels of the same type
* **Where:** `src/Arena.Server/Program.cs`
* **What happens:**
  Currently `Program.cs` registers `publicationChannel.Writer` and `.Reader` directly via `AddSingleton(...)`. If you register two `ChannelWriter<Event>` / `ChannelReader<Event>` instances without distinguishing them, the second registration overwrites the first.
* **Fix:** Use .NET keyed services (`AddKeyedSingleton` + `[FromKeyedServices("...")]`) or wrap each channel in a small dedicated type.

### Issue 4: Match lifecycle and event contract gaps in `Arena.Core` / `Arena.Contracts`
Found while inspecting `src/Arena.Core/Arena.cs` and `src/Arena.Contracts/Events.cs`:
1. **`_matchId` increments twice per match (and skips IDs):**
   * Constructor calls `Emit(new MatchStarted(_seed, ++_matchId))` (`_matchId` becomes `1`, and that event is discarded when `tick == 1` calls `_tickEvents.Clear()`).
   * `Step` at `tick == 1` calls `Emit(new MatchStarted(_seed, ++_matchId))` (`_matchId` becomes `2`).
   * `Step` at `tick == _matchDurationTicks` emits `MatchEnded(..., _matchId)` (`2`), then `ResetBoard()` runs `_matchId++` (`3`), and the next match's `tick == 1` runs `++_matchId` (`4`).
   * Result: `MatchStarted` and `MatchEnded` drift/skip match IDs (`2 -> 4 -> 6`), and the initial constructor `MatchStarted` is lost.
2. **`MatchEnded` is skipped when there are no entities:**
   * In `Arena.cs`, `MatchEnded` is only emitted if `GetWinner()` has a value. If a match finishes with 0 entities, `ResetBoard()` still resets `tick = 0` and bumps `_matchId`, leaving a started match without a `MatchEnded` event.
3. **`EntityDeathEvent` has `EntityId`s, not `PlayerId`s:**
   * `EntityDeathEvent` carries `VictimID` and `KillerIDs` (entity IDs), whereas leaderboards and `match_participants` in `ROADMAP.md` are keyed by `PlayerId` (each player can control up to 10 entities).
   * `PersistenceWorker` will either need to track `entityId -> playerId` via `EntityJoined` / `EntityRemoved`, or `EntityDeathEvent` / `MatchEnded` should carry `PlayerId`s directly.
4. **Duplicate/unused event types in `Events.cs`:**
   * `Events.cs` defines both `Kill` / `Respawn` and `EntityDeathEvent` / `EntityRespawned`. `Arena.cs` currently emits `EntityDeathEvent` and `EntityRespawned`. Keeping one canonical set avoids confusion in the persistence worker.

### Issue 5: `AppDbContext` lifetime inside a `BackgroundService`
* **Where:** `src/Arena.Server/db/Data.cs`
* **What to watch:**
  `AddDbContext<AppDbContext>(...)` registers `AppDbContext` as **scoped**, while a `BackgroundService` (`PersistenceWorker`) is a **singleton**. Injecting `AppDbContext` directly into `PersistenceWorker` throws a DI scope validation error at startup. Inject `IServiceScopeFactory` and create a scope per flush/batch.

---

## 3. Recommended Design & Fixes

### Target Channel Topology

```text
ArenaWorker (20 Hz single-threaded simulation)
  ├──► gridChannel (Bounded(1), DropOldest)          ──► ArenaBroadcaster
  ├──► broadcastEventChannel (Unbounded, keyed)       ──► ArenaBroadcaster  ──► SignalR OnTick(grid, events)
  ├──► persistenceEventChannel (Unbounded, keyed)     ──► PersistenceWorker ──► Redis + DB
  └──► ArenaStateStore (Lock-protected latest copy)   ──► StateController (/api/state)
```

### Why keep `OnTick(GridSnapshot, IReadOnlyList<Event>)` instead of splitting SignalR methods right now?
* **No bot race condition:** In `Arena.Bot.Worker/Worker.cs`, `OnTick` handles `EntityJoined` (assigning strategies) and immediately runs `orchestrator.NextDecisions(grid, events)` in the same callback. Splitting `EntityJoined` into a separate SignalR message (`OnJoined`) could allow `OnTick` to arrive first and fail strategy lookup.
* **No breaking contract changes:** `IArenaClient` and `Arena.Bot.Worker` continue working unchanged while still guaranteeing zero dropped events.
* Dedicated SignalR methods (such as `OnLeaderboard` every 2 seconds, or `OnDeath` / `OnMatchEnded` for a UI) can be added incrementally without changing tick delivery.

---

### Concrete Code Changes

#### 1. `src/Arena.Server/Program.cs`
Replace `publicationChannel` with `gridChannel`, `broadcastEventChannel`, and `persistenceEventChannel`:

```csharp
var gridChannel = Channel.CreateBounded<GridSnapshot>(
    new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropOldest,
        SingleWriter = true,
        SingleReader = true
    });

var broadcastEventChannel = Channel.CreateUnbounded<Event>(
    new UnboundedChannelOptions { SingleWriter = true, SingleReader = true });

var persistenceEventChannel = Channel.CreateUnbounded<Event>(
    new UnboundedChannelOptions { SingleWriter = true, SingleReader = true });

builder.Services.AddSingleton(gridChannel.Writer);
builder.Services.AddSingleton(gridChannel.Reader);
builder.Services.AddKeyedSingleton("broadcast", broadcastEventChannel.Writer);
builder.Services.AddKeyedSingleton("broadcast", broadcastEventChannel.Reader);
builder.Services.AddKeyedSingleton("persistence", persistenceEventChannel.Writer);
builder.Services.AddKeyedSingleton("persistence", persistenceEventChannel.Reader);

// Once PersistenceWorker is created:
builder.Services.AddHostedService<PersistenceWorker>();
```

#### 2. `src/Arena.Server/Services/ArenaWorker.cs`
Write events to **both** lossless event channels **before** writing the grid to `gridChannel`, so when `ArenaBroadcaster` wakes up on a grid, all events up through that tick are already queued:

```csharp
public sealed class ArenaWorker(
    ChannelReader<Command> commandReader,
    ArenaObject arenaState,
    ChannelWriter<GridSnapshot> gridWriter,
    [FromKeyedServices("broadcast")] ChannelWriter<Event> broadcastEventWriter,
    [FromKeyedServices("persistence")] ChannelWriter<Event> persistenceEventWriter,
    ArenaStateStore arenaStore
) : BackgroundService
{
    // Inside the tick loop after: var res = arenaState.Step(collapsedCommands);
    foreach (var ev in res.Events)
    {
        broadcastEventWriter.TryWrite(ev);
        persistenceEventWriter.TryWrite(ev);
    }

    gridWriter.TryWrite(res.Grid);
    arenaStore.Set(new ArenaPublication(res.Grid, res.Events));
}
```

#### 3. `src/Arena.Server/Services/ArenaBroadcaster.cs`
Wait for the latest grid, drain all pending events since the previous broadcast, and send `OnTick(grid, events)`:

```csharp
public class ArenaBroadcaster(
    ChannelReader<GridSnapshot> gridReader,
    [FromKeyedServices("broadcast")] ChannelReader<Event> eventReader,
    IHubContext<ArenaHub, IArenaClient> hubContext
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var grid in gridReader.ReadAllAsync(stoppingToken))
        {
            var events = new List<Event>();
            while (eventReader.TryRead(out var ev))
            {
                events.Add(ev);
            }

            await hubContext.Clients.All.OnTick(grid, events);
        }
    }
}
```

#### 4. `PersistenceWorker` skeleton (`src/Arena.Server/Services/PersistenceWorker.cs`)
Consume `persistenceEventChannel` off the simulation thread and use `IServiceScopeFactory` when accessing scoped EF Core services (`AppDbContext`):

```csharp
public sealed class PersistenceWorker(
    [FromKeyedServices("persistence")] ChannelReader<Event> eventReader,
    IServiceScopeFactory scopeFactory,
    ILogger<PersistenceWorker> logger
) : BackgroundService
{
    private readonly Dictionary<int, int> _entityToPlayer = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var ev in eventReader.ReadAllAsync(stoppingToken))
        {
            switch (ev)
            {
                case MatchStarted started:
                    // Record match start (id, seed, started_at)
                    break;

                case EntityJoined joined:
                    _entityToPlayer[joined.EntityId] = joined.PlayerId;
                    break;

                case EntityRemoved removed:
                    _entityToPlayer.Remove(removed.EntityId);
                    break;

                case EntityDeathEvent death:
                    // Map VictimID / KillerIDs via _entityToPlayer -> increment Redis + buffer kill_events
                    break;

                case MatchEnded ended:
                    // Flush buffered kill_events, finalize match + match_participants in DB
                    break;
            }
        }
    }
}
```
*(When flushing to EF Core, create a scope with `await using var scope = scopeFactory.CreateAsyncScope(); var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();`.)*

#### 5. Clean up `src/Arena.Core/Arena.cs` before enabling DB match persistence
* Initialize `_matchId = 1` (or `0` and increment only in one place—either `StartMatch`/first tick or `ResetBoard`, not both constructor + `tick == 1` + `ResetBoard()`).
* Emit `MatchEnded` (or a match-closed event with nullable winner + participant summary) even if `GetWinner()` is `null`.
* Decide whether `PlayerId` should be embedded directly on `EntityDeathEvent` and `MatchEnded` so `PersistenceWorker` does not have to reconstruct player stats from `EntityJoined`/`EntityRemoved`.

---

## 4. Review Checklist

- [ ] Split `publicationChannel` into `gridChannel` (`Bounded(1), DropOldest`) + keyed unbounded `broadcastEventChannel` and `persistenceEventChannel`.
- [ ] Write events before `gridWriter.TryWrite(res.Grid)` in `ArenaWorker`.
- [ ] Drain all queued broadcast events in `ArenaBroadcaster` per grid wake-up.
- [ ] Fix `_matchId` double/triple increment and empty-match `MatchEnded` handling in `Arena.cs`.
- [ ] Add `MatchEnded` participant stats or `PlayerId` mapping for `PersistenceWorker`.
- [ ] Implement `PersistenceWorker` using `IServiceScopeFactory` for `AppDbContext` + Redis leaderboard updates.
