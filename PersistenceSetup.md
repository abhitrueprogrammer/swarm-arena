
---

## 2. Optional Polish (`Data.cs` & `Program.cs`)

- **`src/Arena.Server/db/Data.cs`**: `PersistenceWorker` uses `db.Set<T>()` directly, so `DbSet` properties are not required, but if you want typed queries later you can expose:

  ```csharp
  public DbSet<MatchRecord> Matches => Set<MatchRecord>();
  public DbSet<MatchParticipant> MatchParticipants => Set<MatchParticipant>();
  public DbSet<KillEventRecord> KillEvents => Set<KillEventRecord>();
  ```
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
