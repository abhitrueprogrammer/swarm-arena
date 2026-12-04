using System.Threading.Channels;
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
    // concurrent matches
    private int? _currentDbMatchId;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RehydrateRedisAsync(stoppingToken);

        try
        {
            await foreach (var events in eventReader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    await PersistEventsAsync(events, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Persistence failed");
                }
            }
        }
        // cancellation and shutdown plumbing
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // normal shutdown
        }
        finally
        {
            try
            {
                await FlushKillsAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Final kill flush failed");
            }
        }
    }

    private async Task RehydrateRedisAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var redisDb = redis.GetDatabase();

        var globalTotals = await db.Set<MatchParticipant>()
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

        var activeMatchId = await db.Set<MatchRecord>()
            .Where(m => m.Status == MatchStatus.InProgress)
            .OrderByDescending(m => m.Id)
            .Select(m => (int?)m.Id)
            .FirstOrDefaultAsync(ct);
        // activeMatchId stays an int? inside the block, so every time you need the number you'd have to write activeMatchId.Value. Pass it straight to a method expecting int and the compiler yells.is int matchId just hands you a clean, non-nullable int to use. It's purely a convenience thing: fewer .Values, and the variable name says "this definitely has a value now."
        if (activeMatchId is int matchId)
        {
            var matchTotals = await db.Set<KillEventRecord>()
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
                        db.Set<MatchRecord>().Add(match);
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


                        var match = await db.Set<MatchRecord>().FindAsync([matchId], ct);
                        if (match is not null && match.Status != MatchStatus.Completed)
                        {
                            match.Status = MatchStatus.Completed;
                            match.EndTick = ended.Tick;
                            match.EndedAt = DateTimeOffset.UtcNow;
                            match.WinnerPlayerId = ended.WinnerID > 0 ? ended.WinnerID : null;

                            foreach (var (playerId, stats) in _matchStats)
                            {
                                db.Set<MatchParticipant>().Add(new MatchParticipant
                                {
                                    MatchId = matchId,
                                    PlayerId = playerId,
                                    Kills = stats.Kills,
                                    Deaths = stats.Deaths
                                });
                            }
                        }
                        await db.Set<KillEventRecord>().Where(k => k.MatchId == matchId).ExecuteDeleteAsync(ct);

                        await db.SaveChangesAsync(ct);
                        _pendingKills.Clear();
                        await redisDb.KeyDeleteAsync($"leaderboard:match:{matchId}");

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
        db.Set<KillEventRecord>().AddRange(_pendingKills);
        await db.SaveChangesAsync(ct);
        _pendingKills.Clear();
    }
}