using System.Reflection;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

namespace Arena.Server.Tests;

public class PersistenceWorkerTests
{
    [Fact]
    public async Task RehydrateRedisAsync_AbortsStaleMatchesDeletesKillsAndIsIdempotent()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(opt => opt.UseSqlite(connection));
        await using var provider = services.BuildServiceProvider();
        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();

        var staleRunId = Guid.NewGuid();
        var completedRunId = Guid.NewGuid();
        int completedMatch1Id;
        int completedMatch2Id;
        int staleMatchId;

        await using (var seedScope = scopeFactory.CreateAsyncScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();

            db.Users.AddRange(
                new AppUser { Id = "u1", UserName = "p1", PlayerId = 1 },
                new AppUser { Id = "u2", UserName = "p2", PlayerId = 2 });

            var completed1 = new MatchRecord
            {
                ServerRunId = completedRunId,
                ArenaMatchId = 1,
                Seed = 101,
                Status = MatchStatus.Completed,
                StartedAt = DateTimeOffset.UtcNow.AddMinutes(-20),
                EndedAt = DateTimeOffset.UtcNow.AddMinutes(-15),
                EndTick = 1000,
                WinnerPlayerId = 1
            };
            var completed2 = new MatchRecord
            {
                ServerRunId = completedRunId,
                ArenaMatchId = 2,
                Seed = 102,
                Status = MatchStatus.Completed,
                StartedAt = DateTimeOffset.UtcNow.AddMinutes(-14),
                EndedAt = DateTimeOffset.UtcNow.AddMinutes(-9),
                EndTick = 900,
                WinnerPlayerId = 1
            };
            var stale = new MatchRecord
            {
                ServerRunId = staleRunId,
                ArenaMatchId = 3,
                Seed = 103,
                Status = MatchStatus.InProgress,
                StartedAt = DateTimeOffset.UtcNow.AddMinutes(-5)
            };

            db.Set<MatchRecord>().AddRange(completed1, completed2, stale);
            await db.SaveChangesAsync();

            completedMatch1Id = completed1.Id;
            completedMatch2Id = completed2.Id;
            staleMatchId = stale.Id;

            db.Set<MatchParticipant>().AddRange(
                new MatchParticipant { MatchId = completedMatch1Id, PlayerId = 1, Kills = 5, Deaths = 2 },
                new MatchParticipant { MatchId = completedMatch1Id, PlayerId = 2, Kills = 3, Deaths = 5 },
                new MatchParticipant { MatchId = completedMatch2Id, PlayerId = 1, Kills = 2, Deaths = 1 });

            db.Set<KillEventRecord>().AddRange(
                new KillEventRecord
                {
                    MatchId = staleMatchId,
                    Tick = 10,
                    KillerPlayerId = 1,
                    VictimPlayerId = 2,
                    KillerEntityId = 11,
                    VictimEntityId = 22,
                    CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-4)
                },
                new KillEventRecord
                {
                    MatchId = staleMatchId,
                    Tick = 20,
                    KillerPlayerId = 2,
                    VictimPlayerId = 1,
                    KillerEntityId = 22,
                    VictimEntityId = 11,
                    CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-3)
                });

            await db.SaveChangesAsync();
        }

        // Pre-populate Redis with stale/phantom kills to confirm full rebuild wipes them.
        var redisState = new FakeRedisState();
        redisState.Seed("leaderboard:global", new Dictionary<string, double>
        {
            ["1"] = 99,
            ["2"] = 88,
            ["999"] = 5
        });

        var channel = Channel.CreateUnbounded<IReadOnlyList<Event>>();
        var worker = new PersistenceWorker(
            channel.Reader,
            scopeFactory,
            FakeRedisProxy.CreateMultiplexer(redisState),
            NullLogger<PersistenceWorker>.Instance);

        await worker.RehydrateRedisAsync(CancellationToken.None);

        DateTimeOffset firstAbortedAt;
        await using (var verifyScope = scopeFactory.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();

            var staleAfter = await db.Set<MatchRecord>().FindAsync(staleMatchId);
            Assert.NotNull(staleAfter);
            Assert.Equal(MatchStatus.Aborted, staleAfter.Status);
            Assert.NotNull(staleAfter.EndedAt);
            firstAbortedAt = staleAfter.EndedAt.Value;

            var completed1After = await db.Set<MatchRecord>().FindAsync(completedMatch1Id);
            var completed2After = await db.Set<MatchRecord>().FindAsync(completedMatch2Id);
            Assert.Equal(MatchStatus.Completed, completed1After!.Status);
            Assert.Equal(MatchStatus.Completed, completed2After!.Status);

            Assert.Empty(await db.Set<KillEventRecord>().ToListAsync());
            Assert.Equal(3, await db.Set<MatchParticipant>().CountAsync());
        }

        var expectedLeaderboard = new Dictionary<string, double>
        {
            ["1"] = 7,
            ["2"] = 3
        };
        Assert.Equal(expectedLeaderboard, redisState.GetSet("leaderboard:global"));

        // Run a second time to verify idempotency (no double-counting or repeated mutations).
        await worker.RehydrateRedisAsync(CancellationToken.None);

        await using (var verifyScope = scopeFactory.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var staleAfterSecond = await db.Set<MatchRecord>().FindAsync(staleMatchId);
            Assert.Equal(MatchStatus.Aborted, staleAfterSecond!.Status);
            Assert.Equal(firstAbortedAt, staleAfterSecond.EndedAt);
            Assert.Empty(await db.Set<KillEventRecord>().ToListAsync());
        }

        Assert.Equal(expectedLeaderboard, redisState.GetSet("leaderboard:global"));
        Assert.Equal(2, redisState.KeyDeleteCount);
    }

    private sealed class FakeRedisState
    {
        private readonly Dictionary<string, Dictionary<string, double>> _sets = new(StringComparer.Ordinal);
        public int KeyDeleteCount { get; private set; }

        public void Seed(string key, Dictionary<string, double> entries)
            => _sets[key] = new Dictionary<string, double>(entries, StringComparer.Ordinal);

        public IReadOnlyDictionary<string, double> GetSet(string key)
            => _sets.TryGetValue(key, out var set) ? set : new Dictionary<string, double>();

        public bool Delete(string key)
        {
            KeyDeleteCount++;
            return _sets.Remove(key);
        }

        public long AddRange(string key, SortedSetEntry[] entries)
        {
            if (!_sets.TryGetValue(key, out var set))
            {
                set = new Dictionary<string, double>(StringComparer.Ordinal);
                _sets[key] = set;
            }

            long added = 0;
            foreach (var entry in entries)
            {
                var member = entry.Element.ToString();
                if (!set.ContainsKey(member))
                    added++;
                set[member] = entry.Score;
            }

            return added;
        }
    }

    private class FakeRedisProxy : DispatchProxy
    {
        private FakeRedisState _state = null!;
        private IDatabase? _database;

        public static IConnectionMultiplexer CreateMultiplexer(FakeRedisState state)
        {
            var db = Create<IDatabase, FakeRedisProxy>();
            ((FakeRedisProxy)(object)db)._state = state;

            var mux = Create<IConnectionMultiplexer, FakeRedisProxy>();
            var muxProxy = (FakeRedisProxy)(object)mux;
            muxProxy._state = state;
            muxProxy._database = db;
            return mux;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);

            if (targetMethod.Name == nameof(IConnectionMultiplexer.GetDatabase))
                return _database;

            if (targetMethod.Name == nameof(IDatabase.KeyDeleteAsync) && args is [RedisKey deleteKey, ..])
                return Task.FromResult(_state.Delete(deleteKey.ToString()));

            if (targetMethod.Name == nameof(IDatabase.SortedSetAddAsync)
                && args is [RedisKey addKey, SortedSetEntry[] entries, ..])
                return Task.FromResult(_state.AddRange(addKey.ToString(), entries));

            throw new NotSupportedException($"Unexpected Redis call: {targetMethod.DeclaringType?.Name}.{targetMethod.Name}");
        }
    }
}
