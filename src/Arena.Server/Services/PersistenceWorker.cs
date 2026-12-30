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

    internal async Task RehydrateRedisAsync(CancellationToken ct)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var redisDb = redis.GetDatabase();

        var staleMatches = await db.Set<MatchRecord>()
            .Where(m => m.Status == MatchStatus.InProgress && m.ServerRunId != _serverRunId)
            .ToListAsync(ct);

        if (staleMatches.Count > 0)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var staleIds = staleMatches.Select(m => m.Id).ToArray();
            await db.Set<KillEventRecord>()
                .Where(k => staleIds.Contains(k.MatchId))
                .ExecuteDeleteAsync(ct);

            var now = DateTimeOffset.UtcNow;
            foreach (var match in staleMatches)
            {
                match.Status = MatchStatus.Aborted;
                match.EndedAt = now;
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            logger.LogInformation("Aborted {Count} stale in-progress match(es) on startup.", staleMatches.Count);
        }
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

                        _matchStats.Clear();
                        _currentDbMatchId = null;
                        _pendingKills.Clear();
                        try
                        {
                            db.Set<MatchRecord>().Add(match);
                            await db.SaveChangesAsync(ct);
                            _currentDbMatchId = match.Id;
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            logger.LogWarning(ex, "New match failed to insert, {ArenaMatchId} is now an unranked match!!", started.MatchId);
                        }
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
                        var killerEntityIds = death.KillerIds ?? [];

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
                                VictimEntityId = death.VictimId,
                                CreatedAt = DateTimeOffset.UtcNow
                            });
                            try
                            {
                                await redisDb.SortedSetIncrementAsync("leaderboard:global", killerPlayerId.ToString(), 1);
                            }
                            catch (Exception ex)
                            {
                                logger.LogError(ex, "Failed to increment match leaderboard for match {MatchId} and player {PlayerId}", matchId, killerPlayerId);
                            }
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
                        await using var tx = await db.Database.BeginTransactionAsync(ct);
                        if (match is not null && match.Status != MatchStatus.Completed)
                        {
                            match.Status = MatchStatus.Completed;
                            match.EndTick = ended.Tick;
                            match.EndedAt = DateTimeOffset.UtcNow;
                            match.WinnerPlayerId = ended.WinnerId > 0 ? ended.WinnerId : null;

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
                        await tx.CommitAsync(ct);
                        _pendingKills.Clear();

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