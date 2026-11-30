# Persistence & Leaderboard Implementation Guide (`HeadlessArena`)

This guide walks through setting up the **persistence event channel**, **`PersistenceWorker`**, **Redis** (live leaderboards), and **PostgreSQL** (match & kill history) for `ROADMAP.md` Phase 4.

---

## Target Architecture

```text
ArenaWorker (20 Hz single-threaded simulation)
  ├──► gridPublicationChannel  (Bounded(1), DropOldest)         ──► ArenaBroadcaster
  ├──► eventPublicationChannel (Unbounded, keyed "broadcast")    ──► ArenaBroadcaster  ──► SignalR OnTick(grid, events)
  ├──► persistenceEventChannel (Unbounded, keyed "persistence")  ──► PersistenceWorker ──► Redis + PostgreSQL
  └──► ArenaStateStore         (Lock-protected latest copy)      ──► StateController (/api/state)
```

---

## Step 1: Fix `Arena.Core` Match Lifecycle Before Saving to a DB

Check these in `src/Arena.Core/Arena.cs`:

1. **Duplicate / skipped `_matchId` increments:**
   * The `ArenaObject` constructor emits `MatchStarted(_seed, ++_matchId)` (`1`), which gets wiped when `tick == 1` clears `_tickEvents`.
   * `tick == 1` emits `MatchStarted(_seed, ++_matchId)` (`2`).
   * `ResetBoard()` increments `_matchId++` (`3`), so the next `tick == 1` jumps to `4`.
   * **Fix:** Increment `_matchId` in one place only (e.g., initialize `_matchId = 0` and increment only at `tick == 1`, not in the constructor or `ResetBoard()`).
2. **Empty-match `MatchEnded`:**
   * Currently `MatchEnded` is only emitted if `GetWinner()` is non-null. If a match finishes with 0 entities, `ResetBoard()` still resets `tick = 0`, leaving a `matches` row open. Emit a match-ended event (with nullable `WinnerId`) whenever `tick == _matchDurationTicks`.

---

## Step 2: Add the Persistence Event Channel in `src/Arena.Server/Program.cs`

Keep `gridPublicationChannel` as-is, and use **keyed singletons** for the two `Channel<IReadOnlyList<Event>>` queues so DI doesn't overwrite one with the other:

```csharp
var persistenceEventChannel =
    Channel.CreateUnbounded<IReadOnlyList<Event>>(
        new UnboundedChannelOptions
        {
            SingleWriter = true,
            SingleReader = true
        });

builder.Services.AddKeyedSingleton("broadcast", eventPublicationChannel.Writer);
builder.Services.AddKeyedSingleton("broadcast", eventPublicationChannel.Reader);
builder.Services.AddKeyedSingleton("persistence", persistenceEventChannel.Writer);
builder.Services.AddKeyedSingleton("persistence", persistenceEventChannel.Reader);

builder.Services.AddHostedService<PersistenceWorker>();
```

*(Remove the unkeyed `AddSingleton(eventPublicationChannel.Writer/.Reader)` calls once both consumers use `[FromKeyedServices]`.)*

---

## Step 3: Wire Both Channels in `ArenaWorker` & `ArenaBroadcaster`

* **In `src/Arena.Server/Services/ArenaBroadcaster.cs`:**
  Tag the event reader parameter with `[FromKeyedServices("broadcast")]`:
  ```csharp
  public class ArenaBroadcaster(
      ChannelReader<GridSnapshot> gridPublicationReader,
      [FromKeyedServices("broadcast")] ChannelReader<IReadOnlyList<Event>> eventPublicationReader,
      IHubContext<ArenaHub, IArenaClient> hubContext
  ) : BackgroundService
  ```

* **In `src/Arena.Server/Services/ArenaWorker.cs`:**
  Inject both keyed writers (`[FromKeyedServices("broadcast")]` and `[FromKeyedServices("persistence")]`). Write events **before** writing the grid (and skip quiet ticks with no events):
  ```csharp
  if (res.Events.Count > 0)
  {
      broadcastEventWriter.TryWrite(res.Events);
      persistenceEventWriter.TryWrite(res.Events);
  }

  gridPublicationWriter.TryWrite(res.Grid);
  ArenaStore.Set(new ArenaPublication(res.Grid, res.Events));
  ```

---

## Step 4: Create `PersistenceWorker`

Create `src/Arena.Server/Services/PersistenceWorker.cs` (`BackgroundService`) reading `[FromKeyedServices("persistence")] ChannelReader<IReadOnlyList<Event>> eventReader`:

1. **Drain loop:**
   Use `while (await eventReader.WaitToReadAsync(stoppingToken))`, snapshot `var count = eventReader.Count;`, and drain with a bounded `for` loop (`for (int i = 0; i < count && eventReader.TryRead(out var tickEvents); i++)`). Wrap processing in `try/catch` so transient DB/Redis failures don't crash the service.
2. **Track `EntityId -> PlayerId`:**
   `EntityDeathEvent` (`src/Arena.Contracts/Events.cs`) carries entity IDs (`VictimID`, `KillerIDs`), while leaderboards and DB history are keyed by `PlayerId`. Maintain a `Dictionary<int, int> _entityToPlayer` updated on `EntityJoined` and `EntityRemoved`, plus a per-match `Dictionary<int, (int Kills, int Deaths)>` for `match_participants`.
3. **Buffer kills:**
   Append kills into a `List<PendingKill>` and flush in batches (e.g., when `>= 50` or on `MatchEnded`) rather than hitting the database on every single kill.

---

## Step 5: Add Local Redis & PostgreSQL

1. **Create `docker-compose.yml` at the repo root:**
   ```yaml
   services:
     postgres:
       image: postgres:17-alpine
       environment:
         POSTGRES_DB: arena
         POSTGRES_USER: arena
         POSTGRES_PASSWORD: arena_dev_password
       ports:
         - "5432:5432"
       volumes:
         - pgdata:/var/lib/postgresql/data

     redis:
       image: redis:7-alpine
       ports:
         - "6379:6379"

   volumes:
     pgdata:
   ```
   Start them with:
   ```powershell
   docker compose up -d
   ```

2. **Add connection strings in `src/Arena.Server/appsettings.Development.json`:**
   ```json
   "ConnectionStrings": {
     "Default": "Data Source=app.db",
     "Postgres": "Host=localhost;Port=5432;Database=arena;Username=arena;Password=arena_dev_password",
     "Redis": "localhost:6379"
   }
   ```

---

## Step 6: Wire Redis Leaderboard + 2-Second Broadcast

1. **Install package:**
   ```powershell
   dotnet add src/Arena.Server package StackExchange.Redis
   ```
2. **Register in `src/Arena.Server/Program.cs`:**
   ```csharp
   builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
       ConnectionMultiplexer.Connect(builder.Configuration.GetConnectionString("Redis")!));
   ```
3. **Inside `PersistenceWorker`:**
   * On each kill (`EntityDeathEvent` mapped to `killerPlayerId`):
     ```csharp
     var db = redis.GetDatabase();
     await db.SortedSetIncrementAsync("leaderboard:global", killerPlayerId.ToString(), 1);
     await db.SortedSetIncrementAsync($"leaderboard:match:{_currentMatchId}", killerPlayerId.ToString(), 1);
     ```
   * On `MatchEnded`: set a TTL on `leaderboard:match:{matchId}` (`KeyExpireAsync`).
4. **2-second Top-5 broadcast:**
   * Add `Task OnLeaderboard(LeaderboardEntry[] top5);` to `src/Arena.Contracts/IArenaClient.cs` (and define `LeaderboardEntry(int PlayerId, double Kills)` in `Arena.Contracts`).
   * Add a `LeaderboardBroadcaster : BackgroundService` using `PeriodicTimer(TimeSpan.FromSeconds(2))` to query `SortedSetRangeByRankWithScoresAsync("leaderboard:global", 0, 4, Order.Descending)` and push `hubContext.Clients.All.OnLeaderboard(top5)`.

---

## Step 7: Wire PostgreSQL History

1. **Install package:**
   ```powershell
   dotnet add src/Arena.Server package Npgsql.EntityFrameworkCore.PostgreSQL
   ```
2. **Create a `DbContext` (e.g., `ArenaHistoryDbContext`)** with the tables from `ROADMAP.md`:
   * `matches` (`id`, `started_at`, `ended_at`, `seed`)
   * `match_participants` (`match_id`, `player_id`, `kills`, `deaths`, `final_rank`)
   * `kill_events` (`id`, `match_id`, `tick`, `killer_id`, `victim_id`)
3. **Scope rule in `PersistenceWorker`:**
   `PersistenceWorker` is a **singleton**, while `DbContext` is **scoped**. Never inject a `DbContext` directly into `PersistenceWorker`—inject `IServiceScopeFactory` instead:
   ```csharp
   await using var scope = scopeFactory.CreateAsyncScope();
   var db = scope.ServiceProvider.GetRequiredService<ArenaHistoryDbContext>();
   ```
4. **Event handlers:**
   * `MatchStarted`: insert `matches` row.
   * `FlushKillsAsync`: batch-insert buffered `kill_events`, call `SaveChangesAsync`, clear buffer.
   * `MatchEnded`: flush remaining kills, set `matches.ended_at`, rank participants (`Kills` desc, `Deaths` asc), and insert `match_participants`.

---

## Step 8: Verify

```powershell
docker compose up -d
dotnet ef database update --project src/Arena.Server --context ArenaHistoryDbContext
dotnet run --project src/Arena.Server
dotnet run --project src/Arena.Bot.Worker
```

Inspect Redis & Postgres after a match:

```powershell
docker exec -it <redis-container> redis-cli ZREVRANGE leaderboard:global 0 9 WITHSCORES
docker exec -it <postgres-container> psql -U arena -d arena -c "SELECT * FROM matches ORDER BY id DESC LIMIT 5;"
```
