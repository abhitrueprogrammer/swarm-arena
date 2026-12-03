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

What is **not** finished yet:

1. **`AppDbContext` `DbSet` properties**: `src/Arena.Server/db/Data.cs` does not expose `Matches`, `MatchParticipants`, or `KillEvents` `DbSet`s yet.
2. **`PersistenceWorker` logic**: `src/Arena.Server/Services/PersistenceWorker.cs` is still a skeleton (`PersistEventsAsync` and startup Redis rehydration are not implemented).
3. **Leaderboard broadcast**: `src/Arena.Contracts/IArenaClient.cs` does not have `OnLeaderboard` yet, and `LeaderboardBroadcaster` does not exist yet.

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

## 1. Expose `DbSet` Properties on `AppDbContext` (`src/Arena.Server/db/Data.cs`)

Add the three `DbSet` properties to `AppDbContext` so `PersistenceWorker` can query and write the match history tables:

```csharp
public class AppDbContext : IdentityDbContext<AppUser>
{
    public DbSet<MatchRecord> Matches => Set<MatchRecord>();
    public DbSet<MatchParticipant> MatchParticipants => Set<MatchParticipant>();
    public DbSet<KillEventRecord> KillEvents => Set<KillEventRecord>();

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }
    ...
}
```

*(Optional)* In `src/Arena.Server/Program.cs`, you can also include `PRAGMA busy_timeout=5000;` alongside `PRAGMA journal_mode=WAL;` to prevent `SQLITE_BUSY` errors under concurrent reads/writes.

---

## 2. Implement `PersistenceWorker` (`src/Arena.Server/Services/PersistenceWorker.cs`)

### Key points:
1. **No `EntityId` → `PlayerId` map needed:** `EntityDeathEvent` already carries `VictimPlayerId` and `KillerPlayerIds` (paired by index with `KillerIDs`), so you don't need to track entity-to-player ownership in `PersistenceWorker`.
2. **Scoped `AppDbContext` inside a singleton service:** `PersistenceWorker` is a singleton `BackgroundService`, while `AppDbContext` is scoped. Inject `IServiceScopeFactory` and create a fresh scope per DB flush.
3. **Startup Redis rehydration:** Before reading the channel, rebuild `leaderboard:global` from `match_participants` (and any `InProgress` match from `kill_events`) so Redis stays accurate even after a restart or flush.

```csharp
using System.Threading.Channels;
using Arena.Contracts;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;

public sealed class PersistenceWorker(
    [FromKeyedServices("persistence")] ChannelReader<IReadOnlyList<Event>> eventReader,
    IServiceScopeFactory scopeFactory,
    IConnectionMultiplexer redis,
    ILogger<PersistenceWorker> logger
) : BackgroundService
{
    private readonly Guid _serverRunId = Guid.NewGuid();
    private readonly Dictionary<int, (int Kills, int Deaths)> _matchStats = new();
    private readonly List<KillEventRecord> _pendingKills = new();
    private int? _currentDbMatchId;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RehydrateRedisAsync(stoppingToken);

        while (await eventReader.WaitToReadAsync(stoppingToken))
        {
            var count = eventReader.Count;
            for (var i = 0; i < count && eventReader.TryRead(out var events); i++)
            {
                try
                {
                    await PersistEventsAsync(events, stoppingToken);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Failed to persist event batch.");
                }
            }
        }
    }

    private async Task RehydrateRedisAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var redisDb = redis.GetDatabase();

        var globalTotals = await db.MatchParticipants
            .GroupBy(p => p.PlayerId)
            .Select(g => new { PlayerId = g.Key, Kills = g.Sum(p => p.Kills) })
            .ToListAsync(ct);

        await redisDb.KeyDeleteAsync("leaderboard:global");
        if (globalTotals.Count > 0)
        {
            var entries = globalTotals
                .Select(x => new SortedSetEntry(x.PlayerId.ToString(), x.Kills))
                .ToArray();
            await redisDb.SortedSetAddAsync("leaderboard:global", entries);
        }

        var activeMatchId = await db.Matches
            .Where(m => m.Status == MatchStatus.InProgress)
            .OrderByDescending(m => m.Id)
            .Select(m => (int?)m.Id)
            .FirstOrDefaultAsync(ct);

        if (activeMatchId is int matchId)
        {
            var matchTotals = await db.KillEvents
                .Where(k => k.MatchId == matchId)
                .GroupBy(k => k.KillerPlayerId)
                .Select(g => new { PlayerId = g.Key, Kills = g.Count() })
                .ToListAsync(ct);

            var key = $"leaderboard:match:{matchId}";
            await redisDb.KeyDeleteAsync(key);
            if (matchTotals.Count > 0)
            {
                var entries = matchTotals
                    .Select(x => new SortedSetEntry(x.PlayerId.ToString(), x.Kills))
                    .ToArray();
                await redisDb.SortedSetAddAsync(key, entries);
            }
        }
    }

    private async Task PersistEventsAsync(IReadOnlyList<Event> events, CancellationToken ct)
    {
        var redisDb = redis.GetDatabase();

        foreach (var ev in events)
        {
            switch (ev)
            {
                case MatchStarted started:
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                    var match = new MatchRecord
                    {
                        ServerRunId = _serverRunId,
                        ArenaMatchId = started.MatchId,
                        Seed = started.Seed,
                        Status = MatchStatus.InProgress,
                        StartedAt = DateTimeOffset.UtcNow
                    };
                    db.Matches.Add(match);
                    await db.SaveChangesAsync(ct);

                    _currentDbMatchId = match.Id;
                    _matchStats.Clear();
                    break;
                }

                case EntityJoined joined when joined.PlayerId > 0:
                    _matchStats.TryAdd(joined.PlayerId, (0, 0));
                    break;

                case EntityDeathEvent death when _currentDbMatchId is int matchId:
                {
                    if (death.VictimPlayerId > 0)
                    {
                        var v = _matchStats.GetValueOrDefault(death.VictimPlayerId);
                        _matchStats[death.VictimPlayerId] = (v.Kills, v.Deaths + 1);
                    }

                    var killerPlayerIds = death.KillerPlayerIds ?? [];
                    var killerEntityIds = death.KillerIDs ?? [];

                    for (var i = 0; i < killerPlayerIds.Length; i++)
                    {
                        var killerPlayerId = killerPlayerIds[i];
                        if (killerPlayerId <= 0 || death.VictimPlayerId <= 0)
                            continue;

                        var killerEntityId = i < killerEntityIds.Length ? killerEntityIds[i] : 0;

                        var k = _matchStats.GetValueOrDefault(killerPlayerId);
                        _matchStats[killerPlayerId] = (k.Kills + 1, k.Deaths);

                        _pendingKills.Add(new KillEventRecord
                        {
                            MatchId = matchId,
                            Tick = death.Tick,
                            KillerPlayerId = killerPlayerId,
                            VictimPlayerId = death.VictimPlayerId,
                            KillerEntityId = killerEntityId,
                            VictimEntityId = death.VictimID,
                            CreatedAt = DateTimeOffset.UtcNow
                        });

                        await redisDb.SortedSetIncrementAsync("leaderboard:global", killerPlayerId.ToString(), 1);
                        await redisDb.SortedSetIncrementAsync($"leaderboard:match:{matchId}", killerPlayerId.ToString(), 1);
                    }

                    if (_pendingKills.Count >= 50)
                        await FlushKillsAsync(ct);
                    break;
                }

                case MatchEnded ended when _currentDbMatchId is int matchId:
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                    if (_pendingKills.Count > 0)
                        db.KillEvents.AddRange(_pendingKills);

                    var match = await db.Matches.FindAsync([matchId], ct);
                    if (match is not null && match.Status != MatchStatus.Completed)
                    {
                        match.Status = MatchStatus.Completed;
                        match.EndTick = ended.Tick;
                        match.EndedAt = DateTimeOffset.UtcNow;
                        match.WinnerPlayerId = ended.WinnerID > 0 ? ended.WinnerID : null;

                        foreach (var (playerId, stats) in _matchStats)
                        {
                            db.MatchParticipants.Add(new MatchParticipant
                            {
                                MatchId = matchId,
                                PlayerId = playerId,
                                Kills = stats.Kills,
                                Deaths = stats.Deaths
                            });
                        }
                    }

                    await db.SaveChangesAsync(ct);
                    _pendingKills.Clear();
                    await redisDb.KeyExpireAsync($"leaderboard:match:{matchId}", TimeSpan.FromHours(1));

                    _matchStats.Clear();
                    _currentDbMatchId = null;
                    break;
                }
            }
        }
    }

    private async Task FlushKillsAsync(CancellationToken ct)
    {
        if (_pendingKills.Count == 0) return;

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.KillEvents.AddRange(_pendingKills);
        await db.SaveChangesAsync(ct);
        _pendingKills.Clear();
    }
}
```

---

## 3. Broadcast the Top-5 Leaderboard Every 2 Seconds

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

## 4. Run & Verify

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
