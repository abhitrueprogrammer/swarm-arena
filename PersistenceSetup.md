# Persistence & Leaderboard Setup Guide (`HeadlessArena`)

This guide covers finishing **Phase 4** of `ROADMAP.md` using **SQLite** (permanent match & kill history) and **Redis** (fast live leaderboards that can be rebuilt from SQLite on startup).

---

## Current State in This Repo

Already done:

- **`src/Arena.Server/Services/ArenaWorker.cs`** writes tick events to the `"persistence"` and `"broadcast"` channels.
- **`src/Arena.Contracts/Events.cs` & `src/Arena.Core/Arena.cs`** already include `VictimPlayerId` and `KillerPlayerIds` on `EntityDeathEvent`, so `PersistenceWorker` does **not** need an `EntityId` → `PlayerId` lookup map.
- **`src/Arena.Server/db/Entities/` & `src/Arena.Server/db/Data.cs`** define `MatchRecord`, `MatchParticipant`, `KillEventRecord`, `MatchStatus`, and their `OnModelCreating` configuration.
- **`src/Arena.Server/Migrations/20261201113756_AddMatchHistory.cs`** is generated, and `src/Arena.Server/Program.cs` runs `MigrateAsync()` and `PRAGMA journal_mode=WAL;` on startup.
- **`docker-compose.yml`**, **`src/Arena.Server/appsettings.Development.json`**, **`src/Arena.Server/Arena.Server.csproj`**, and **`src/Arena.Server/Program.cs`** already have Redis (`StackExchange.Redis` + `IConnectionMultiplexer`) configured.
- **`src/Arena.Server/Services/PersistenceWorker.cs` & `src/Arena.Server/Program.cs`** already implement and register `PersistenceWorker` (`RehydrateRedisAsync`, `PersistEventsAsync`, `FlushKillsAsync`, using `db.Set<T>()` directly, flushing kills in batches of 50, updating `leaderboard:global` and `leaderboard:match:{id}`, and finalizing `MatchRecord`/`MatchParticipant` while cleaning up finished match `kill_events` and `leaderboard:match:{id}` on `MatchEnded`).

What is **not** finished yet:

1. **Leaderboard broadcast**: `src/Arena.Contracts/IArenaClient.cs` does not have `LeaderboardEntry` / `OnLeaderboard` yet, and `LeaderboardBroadcaster` does not exist yet (nor is it registered in `src/Arena.Server/Program.cs`).
2. *(Optional)* **`AppDbContext` `DbSet` properties & SQLite `busy_timeout`**: `src/Arena.Server/db/Data.cs` does not expose `Matches`, `MatchParticipants`, or `KillEvents` `DbSet`s (not required by `PersistenceWorker` since it uses `db.Set<T>()`, though useful for future queries), and `src/Arena.Server/Program.cs` does not set `PRAGMA busy_timeout=5000;` yet.

---

## How SQLite and Redis Work Together

```text
ArenaWorker (20 Hz)
  └──► persistenceEventChannel ("persistence")
         └──► PersistenceWorker
                ├──► SQLite (AppDbContext) : source of truth (matches, participants, kills)
                └──► Redis                 : live sorted sets (leaderboard:global, leaderboard:match:{id})
                       └──► LeaderboardBroadcaster (every 2s) ──► SignalR OnLeaderboard(top5)
```

- **SQLite** stores permanent history in `app.db` alongside `AspNetUsers`.
- **Redis** stores `leaderboard:global` and `leaderboard:match:{id}` as sorted sets for fast top-5 reads. If Redis is wiped or restarted, `PersistenceWorker` rebuilds it from SQLite on startup.

---

## 1. Broadcast the Top-5 Leaderboard Every 2 Seconds

1. **Add the contract types in `src/Arena.Contracts/IArenaClient.cs`:**

   ```csharp
   using Arena.Contracts;

   public record LeaderboardEntry(int PlayerId, double Kills);

   public interface IArenaClient
   {
       Task OnTick(GridSnapshot grid, IReadOnlyList<Event> events);
       Task ReceiveMessage(string message);
       Task OnLeaderboard(LeaderboardEntry[] top5);
   }
   ```

2. **Create `src/Arena.Server/Services/LeaderboardBroadcaster.cs` and register it in `src/Arena.Server/Program.cs` (`builder.Services.AddHostedService<LeaderboardBroadcaster>();`):**

   ```csharp
   using Microsoft.AspNetCore.SignalR;
   using StackExchange.Redis;

   public sealed class LeaderboardBroadcaster(
       IConnectionMultiplexer redis,
       IHubContext<ArenaHub, IArenaClient> hubContext
   ) : BackgroundService
   {
       protected override async Task ExecuteAsync(CancellationToken stoppingToken)
       {
           using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
           while (await timer.WaitForNextTickAsync(stoppingToken))
           {
               var entries = await redis.GetDatabase()
                   .SortedSetRangeByRankWithScoresAsync("leaderboard:global", 0, 4, Order.Descending);

               var top5 = entries
                   .Select(e => new LeaderboardEntry(int.Parse(e.Element.ToString()), e.Score))
                   .ToArray();

               await hubContext.Clients.All.OnLeaderboard(top5);
           }
       }
   }
   ```

---

## 2. Optional Polish (`Data.cs` & `Program.cs`)

- **`src/Arena.Server/db/Data.cs`**: `PersistenceWorker` uses `db.Set<T>()` directly, so `DbSet` properties are not required, but if you want typed queries later you can expose:

  ```csharp
  public DbSet<MatchRecord> Matches => Set<MatchRecord>();
  public DbSet<MatchParticipant> MatchParticipants => Set<MatchParticipant>();
  public DbSet<KillEventRecord> KillEvents => Set<KillEventRecord>();
  ```

- **`src/Arena.Server/Program.cs`**: Add `await db.Database.ExecuteSqlRawAsync("PRAGMA busy_timeout=5000;");` alongside `PRAGMA journal_mode=WAL;` to reduce `SQLITE_BUSY` errors under concurrent reads/writes.

---

## 3. Run & Verify

```powershell
docker compose up -d
dotnet run --project src/Arena.Server
dotnet run --project src/Arena.Bot.Worker
```

After a match or a few kills, inspect both stores:

```powershell
docker exec -it <redis-container> redis-cli ZREVRANGE leaderboard:global 0 9 WITHSCORES
sqlite3 src/Arena.Server/app.db "SELECT * FROM matches ORDER BY id DESC LIMIT 5;"
```
