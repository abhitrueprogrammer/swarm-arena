# Persistence & Leaderboard Setup Guide (`HeadlessArena`)

This guide covers finishing **Phase 4** of `ROADMAP.md` using **SQLite** (permanent match & kill history) and **Redis** (fast live leaderboards that can be rebuilt from SQLite on startup).

---

## Current State in This Repo

Parts of the event pipeline are already wired up:

- **`src/Arena.Server/Program.cs`** creates `persistenceEventChannel` (keyed `"persistence"`) and registers `PersistenceWorker` as a hosted service.
- **`src/Arena.Server/Services/ArenaBroadcaster.cs`** reads from the `"broadcast"` channel.
- **`src/Arena.Server/Services/ArenaWorker.cs`** already writes tick events to both the broadcast and persistence channels.
- **`src/Arena.Server/Services/PersistenceWorker.cs`** exists as a skeleton, calling an unimplemented `PersistEventsAsync(...)`.
- **`src/Arena.Server/db/Data.cs`** already defines `AppUser` (with a unique `PlayerId`) and `AppDbContext` on SQLite (`app.db`).

What is **not** finished yet:

1. **Typo in `src/Arena.Server/Services/ArenaWorker.cs`**: line 14 injects `[FromKeyedServices("persistance")]` instead of `"persistence"`, which will fail at startup.
2. **Database tables & migration**: `AppDbContext` only has Identity tables (`AspNetUsers`, etc.)—no `matches`, `match_participants`, or `kill_events` tables yet.
3. **Redis**: not added to Docker Compose, `appsettings.Development.json`, `Program.cs`, or `Arena.Server.csproj` yet.
4. **`PersistenceWorker` logic**: `PersistEventsAsync` and startup Redis rehydration are not implemented yet.
5. **Leaderboard broadcast**: `IArenaClient` does not have `OnLeaderboard` yet, and there is no 2-second broadcaster service.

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

- **SQLite** stores permanent history. You keep using the same `app.db` file that already holds `AspNetUsers`.
- **Redis** stores `leaderboard:global` and `leaderboard:match:{id}` as sorted sets for fast top-5 reads. If Redis is ever wiped or restarted, `PersistenceWorker` rebuilds it from SQLite on startup.

---

## 1. Fix the Typo in `src/Arena.Server/Services/ArenaWorker.cs`

Change `"persistance"` to `"persistence"` on line 14 so it matches `Program.cs`:

```csharp
[FromKeyedServices("persistence")] ChannelWriter<IReadOnlyList<Event>> persistenceEventWriter,
```

---

## 2. Add Match & Kill History Tables (`src/Arena.Server/db/Data.cs`)

Add three tables to your existing `AppDbContext`—all linked to `AppUser.PlayerId`:

| Table | Purpose |
|---|---|
| `matches` | One row per match (`Id`, `ServerRunId`, `ArenaMatchId`, `Seed`, `WinnerPlayerId`, `Status`, `StartedAt`, `EndedAt`). |
| `match_participants` | Final `Kills` and `Deaths` per `(MatchId, PlayerId)`. Winner is stored only on `matches.WinnerPlayerId`. |
| `kill_events` | Individual kill rows (`MatchId`, `Tick`, `KillerPlayerId`, `VictimPlayerId`) so an in-progress match leaderboard can also be rebuilt after a crash. |

### Key design choices:
- **`(ServerRunId, ArenaMatchId)` unique index:** `ArenaObject` resets its internal `_matchId` counter to `0` on every server restart, so `ArenaMatchId` alone repeats across restarts. Pairing it with a per-run `Guid ServerRunId` prevents duplicate matches within a run without colliding across restarts.
- **Single source of truth for winner:** Only `matches.WinnerPlayerId` stores the winner (`null` when `MatchEnded.WinnerID == 0` so the FK to `AppUser.PlayerId` stays valid). `MatchParticipant` omits `IsWinner` so the two can't disagree.
- **Kills & deaths consistency:** `KillEvents` is the authoritative log of credited kills; `MatchParticipants` is the authoritative per-match summary (including `Deaths`). On `MatchEnded`, remaining kills and `MatchParticipants` are saved in the same `AppDbContext` transaction.
- **No `player_stats` table:** Redis handles global leaderboard queries, and SQLite can sum `match_participants` whenever Redis needs to be rebuilt.

Update `src/Arena.Server/db/Data.cs`:

```csharp
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

public class AppUser : IdentityUser
{
    public int PlayerId { get; set; }
}

public enum MatchStatus
{
    InProgress,
    Completed,
    Aborted
}

public class MatchRecord
{
    public int Id { get; set; }
    public Guid ServerRunId { get; set; }
    public int ArenaMatchId { get; set; }
    public int Seed { get; set; }
    public int? WinnerPlayerId { get; set; }
    public MatchStatus Status { get; set; } = MatchStatus.InProgress;
    public int? EndTick { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
}

public class MatchParticipant
{
    public int MatchId { get; set; }
    public int PlayerId { get; set; }
    public int Kills { get; set; }
    public int Deaths { get; set; }
}

public class KillEventRecord
{
    public int Id { get; set; }
    public int MatchId { get; set; }
    public int Tick { get; set; }
    public int KillerPlayerId { get; set; }
    public int VictimPlayerId { get; set; }
    public int KillerEntityId { get; set; }
    public int VictimEntityId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public class AppDbContext : IdentityDbContext<AppUser>
{
    public DbSet<MatchRecord> Matches => Set<MatchRecord>();
    public DbSet<MatchParticipant> MatchParticipants => Set<MatchParticipant>();
    public DbSet<KillEventRecord> KillEvents => Set<KillEventRecord>();

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>()
            .HasIndex(u => u.PlayerId)
            .IsUnique();

        builder.Entity<MatchRecord>(e =>
        {
            e.ToTable("matches");
            e.Property(m => m.Status).HasConversion<string>();
            e.HasIndex(m => new { m.ServerRunId, m.ArenaMatchId }).IsUnique();
            e.HasIndex(m => new { m.Status, m.StartedAt });
            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(m => m.WinnerPlayerId)
                .HasPrincipalKey(u => u.PlayerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<MatchParticipant>(e =>
        {
            e.ToTable("match_participants");
            e.HasKey(p => new { p.MatchId, p.PlayerId });
            e.HasIndex(p => p.PlayerId);
            e.HasOne<MatchRecord>()
                .WithMany()
                .HasForeignKey(p => p.MatchId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(p => p.PlayerId)
                .HasPrincipalKey(u => u.PlayerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<KillEventRecord>(e =>
        {
            e.ToTable("kill_events");
            e.HasIndex(k => new { k.MatchId, k.Tick });
            e.HasIndex(k => k.KillerPlayerId);
            e.HasIndex(k => k.VictimPlayerId);
            e.HasOne<MatchRecord>()
                .WithMany()
                .HasForeignKey(k => k.MatchId)
                .OnDelete(DeleteBehavior.Cascade);
            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(k => k.KillerPlayerId)
                .HasPrincipalKey(u => u.PlayerId)
                .OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>()
                .WithMany()
                .HasForeignKey(k => k.VictimPlayerId)
                .HasPrincipalKey(u => u.PlayerId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
```

### Enable SQLite WAL Mode
SQLite allows only one writer at a time. Enabling WAL mode (`journal_mode=WAL`) lets HTTP requests read while `PersistenceWorker` writes, avoiding `SQLITE_BUSY` errors.

In `src/Arena.Server/Program.cs` (after `var app = builder.Build();`), run the pragmas once on startup:

```csharp
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;");
}
```

Create and apply the migration:

```powershell
dotnet ef migrations add AddMatchHistory --project src/Arena.Server
dotnet ef database update --project src/Arena.Server
```

---

## 3. Add Local Redis

1. **Create `docker-compose.yml` at the repo root:**

   ```yaml
   services:
     redis:
       image: redis:7-alpine
       ports:
         - "6379:6379"
       volumes:
         - redisdata:/data
       command: ["redis-server", "--appendonly", "yes"]

   volumes:
     redisdata:
   ```

   Start Redis:
   ```powershell
   docker compose up -d
   ```

2. **Add the Redis connection string in `src/Arena.Server/appsettings.Development.json`:**

   ```json
   {
     "ConnectionStrings": {
       "Default": "Data Source=app.db",
       "Redis": "localhost:6379"
     }
   }
   ```

3. **Install `StackExchange.Redis` and register it in `src/Arena.Server/Program.cs`:**

   ```powershell
   dotnet add src/Arena.Server package StackExchange.Redis
   ```

   ```csharp
   using StackExchange.Redis;

   builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
       ConnectionMultiplexer.Connect(builder.Configuration.GetConnectionString("Redis")!));
   ```

---

## 4. Implement `PersistenceWorker` (`src/Arena.Server/Services/PersistenceWorker.cs`)

### Important rules from `Arena.Core` to handle right:
1. **Mapping `EntityId` → `PlayerId`:**
   `EntityDeathEvent` only carries `VictimID` and `KillerIDs` (entity IDs, not player IDs). Keep a `Dictionary<int, int> _entityToPlayer` updated on `EntityJoined` and `EntityRemoved`.
   - **Do NOT clear `_entityToPlayer` on `MatchEnded`!** `ArenaObject.ResetBoard()` resets ticks and stats between matches, but existing entities stay in the arena without emitting `EntityJoined` again. Only clear your per-match `(Kills, Deaths)` dictionary on `MatchEnded`.
   - *(Alternative: you can add `VictimPlayerId` and `KillerPlayerIds` directly to `EntityDeathEvent` in `src/Arena.Contracts/Events.cs` if you prefer stateless events, at the cost of slightly larger SignalR payloads.)*
2. **Scoped `AppDbContext` inside a singleton service:**
   `PersistenceWorker` is a singleton `BackgroundService`, while `AppDbContext` is scoped. Inject `IServiceScopeFactory` and create a fresh scope per DB flush.
3. **Startup Redis rehydration:**
   Before reading the channel, rebuild `leaderboard:global` from `match_participants` (and any active `in_progress` match from `kill_events`) so Redis stays accurate even if it was restarted or flushed.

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
    private readonly Dictionary<int, int> _entityToPlayer = new();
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
                    foreach (var playerId in _entityToPlayer.Values.Distinct())
                        _matchStats.TryAdd(playerId, (0, 0));
                    break;
                }

                case EntityJoined joined:
                    _entityToPlayer[joined.EntityId] = joined.PlayerId;
                    _matchStats.TryAdd(joined.PlayerId, (0, 0));
                    break;

                case EntityRemoved removed:
                    _entityToPlayer.Remove(removed.EntityId);
                    break;

                case EntityDeathEvent death when _currentDbMatchId is int matchId:
                    if (_entityToPlayer.TryGetValue(death.VictimID, out var victimPlayerId))
                    {
                        var v = _matchStats.GetValueOrDefault(victimPlayerId);
                        _matchStats[victimPlayerId] = (v.Kills, v.Deaths + 1);

                        foreach (var killerEntityId in death.KillerIDs ?? [])
                        {
                            if (!_entityToPlayer.TryGetValue(killerEntityId, out var killerPlayerId))
                                continue;

                            var k = _matchStats.GetValueOrDefault(killerPlayerId);
                            _matchStats[killerPlayerId] = (k.Kills + 1, k.Deaths);

                            _pendingKills.Add(new KillEventRecord
                            {
                                MatchId = matchId,
                                Tick = death.Tick,
                                KillerPlayerId = killerPlayerId,
                                VictimPlayerId = victimPlayerId,
                                KillerEntityId = killerEntityId,
                                VictimEntityId = death.VictimID,
                                CreatedAt = DateTimeOffset.UtcNow
                            });

                            await redisDb.SortedSetIncrementAsync("leaderboard:global", killerPlayerId.ToString(), 1);
                            await redisDb.SortedSetIncrementAsync($"leaderboard:match:{matchId}", killerPlayerId.ToString(), 1);
                        }
                    }

                    if (_pendingKills.Count >= 50)
                        await FlushKillsAsync(ct);
                    break;

                case MatchEnded ended when _currentDbMatchId is int matchId:
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                    if (_pendingKills.Count > 0)
                    {
                        db.KillEvents.AddRange(_pendingKills);
                    }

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

## 5. Broadcast the Top-5 Leaderboard Every 2 Seconds

1. **Add the contract types in `src/Arena.Contracts/IArenaClient.cs`:**

   ```csharp
   public record LeaderboardEntry(int PlayerId, double Kills);

   public interface IArenaClient
   {
       Task OnTick(GridSnapshot grid, IReadOnlyList<Event> events);
       Task ReceiveMessage(string message);
       Task OnLeaderboard(LeaderboardEntry[] top5);
   }
   ```

2. **Create `src/Arena.Server/Services/LeaderboardBroadcaster.cs` and register it in `Program.cs` (`builder.Services.AddHostedService<LeaderboardBroadcaster>();`):**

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

## 6. Run & Verify

```powershell
docker compose up -d
dotnet ef database update --project src/Arena.Server
dotnet run --project src/Arena.Server
dotnet run --project src/Arena.Bot.Worker
```

After a match or a few kills, inspect both stores:

```powershell
docker exec -it <redis-container> redis-cli ZREVRANGE leaderboard:global 0 9 WITHSCORES
sqlite3 src/Arena.Server/app.db "SELECT * FROM matches ORDER BY id DESC LIMIT 5;"
```
